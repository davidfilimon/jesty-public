using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class ServerSyncServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void KeysAreOnlyAcceptedWhenTheyMatch()
    {
        var key = ServerSyncKeys.Create();
        var wrong = key[..^1] + (key[^1] == 'a' ? "b" : "a");

        Assert.True(ServerSyncKeys.Matches(key, key));
        Assert.False(ServerSyncKeys.Matches(key, wrong));
        Assert.False(ServerSyncKeys.Matches(null, key));
        Assert.False(ServerSyncKeys.Matches(key, null));
    }

    [Fact]
    public async Task SyncCopiesMissingSongsAndKeepsDuplicates()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Local"));
        var localPath = Path.Combine(root, "Local", "Already Here.wav");
        await File.WriteAllBytesAsync(localPath, WavBytes());

        var duplicateId = Guid.NewGuid();
        var newId = Guid.NewGuid();
        var playlistId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            database.Songs.Add(new Song
            {
                Id = duplicateId,
                Title = "Already Here",
                Artist = "Someone",
                Album = "Local",
                FilePath = localPath,
                Format = "wav",
                SizeBytes = new FileInfo(localPath).Length,
                ModifiedAt = DateTimeOffset.UtcNow,
                IndexedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
        }

        var manifest = new SyncManifest(
            "Studio",
            [
                new SyncManifestSong(newId, "Brand New", "Someone", "Some Album", "Rock", 2024, "wav", 44, 1, DateTimeOffset.UtcNow),
                new SyncManifestSong(duplicateId, "Already Here", "Someone", "Some Album", "Rock", 2024, "wav", 44, 1, DateTimeOffset.UtcNow)
            ],
            [new SyncManifestPlaylist(playlistId, "Road trip", DateTimeOffset.UtcNow, [newId, duplicateId], HasCover: true)]);
        var cover = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        using var handler = new PeerHandler(manifest, WavBytes(), "Brand New.wav", cover);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.False(status.Running);
        Assert.Equal(2, status.Total);
        Assert.Equal(1, status.Downloaded);
        Assert.Equal(1, status.Skipped);
        Assert.Equal(1, status.Playlists);

        var target = Path.Combine(root, "Some Album", "Brand New.wav");
        Assert.True(File.Exists(target));
        // The duplicate was matched by title and artist, so its file was never asked for.
        Assert.DoesNotContain(handler.Paths, path => path.EndsWith($"/{duplicateId}/file", StringComparison.Ordinal));

        await using var verify = new MusicDbContext(options);
        var mappings = await verify.PeerSongs.AsNoTracking().ToListAsync();
        Assert.Equal(2, mappings.Count);
        var duplicateMapping = mappings.Single(song => song.RemoteSongId == duplicateId);
        Assert.Equal(duplicateId, duplicateMapping.LocalSongId);
        var newMapping = mappings.Single(song => song.RemoteSongId == newId);
        Assert.NotNull(newMapping.LocalSongId);

        var shared = await verify.SharedPlaylists.AsNoTracking().Include(item => item.Songs).SingleAsync();
        Assert.Equal("Road trip", shared.Name);
        Assert.Equal(2, shared.Songs.Count);
        Assert.Equal(cover, shared.CoverData);
        Assert.Equal("image/png", shared.CoverContentType);
    }

    [Fact]
    public async Task SecondSyncKeepsEverythingAlreadyPulled()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Brand New", "Someone", "Some Album", "Rock", 2024, "wav", 44, 1, DateTimeOffset.UtcNow)],
            []);
        using var handler = new PeerHandler(manifest, WavBytes(), "Brand New.wav");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, new HandlerFactory(handler));
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var first = await WaitForCompletion(sync);
        Assert.Equal(1, first.Downloaded);

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var second = await WaitForCompletion(sync);

        Assert.False(second.Running);
        Assert.Equal(1, second.Total);
        Assert.Equal(0, second.Downloaded);
        Assert.Equal(1, second.Skipped);
        // The file is asked for once, not on every pass.
        Assert.Single(handler.Paths, path => path.EndsWith($"/{remoteId}/file", StringComparison.Ordinal));

        await using var verify = new MusicDbContext(options);
        Assert.Equal(1, await verify.Songs.CountAsync());
        Assert.Equal(1, await verify.PeerSongs.CountAsync());
    }

    [Fact]
    public async Task DeletedSyncedSongIsNotDownloadedAgain()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Brand New", "Someone", "Some Album", "Rock", 2024, "wav", 44, 1, DateTimeOffset.UtcNow)],
            []);
        using var handler = new PeerHandler(manifest, WavBytes(), "Brand New.wav");
        using var provider = BuildProvider(options, root, new HandlerFactory(handler));
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var first = await WaitForCompletion(sync);
        Assert.Equal(1, first.Downloaded);

        // The admin deletes the downloaded song from the library (file and row).
        Directory.Delete(root, recursive: true);
        Directory.CreateDirectory(root);
        await using (var database = new MusicDbContext(options))
        {
            database.Songs.RemoveRange(database.Songs);
            await database.SaveChangesAsync();
        }

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var second = await WaitForCompletion(sync);

        Assert.Equal(0, second.Downloaded);
        Assert.Equal(1, second.Skipped);
        Assert.Single(handler.Paths, path => path.EndsWith($"/{remoteId}/file", StringComparison.Ordinal));
        await using var verify = new MusicDbContext(options);
        Assert.Empty(await verify.Songs.ToArrayAsync());
    }

    [Fact]
    public async Task EditedLocalSongStillMatchesThePeerCopy()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var localPath = Path.Combine(root, "Edited.wav");
        var bytes = WavBytes();
        await File.WriteAllBytesAsync(localPath, bytes);
        var localId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            database.Songs.Add(new Song
            {
                Id = localId,
                Title = "Renamed locally",
                Artist = "Edited Artist",
                Album = "Local Album",
                FilePath = localPath,
                Format = "wav",
                SizeBytes = bytes.Length,
                DurationSeconds = 1,
                ModifiedAt = DateTimeOffset.UtcNow,
                IndexedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Original Name", "Original Artist", "Some Album", "Rock", 2024, "wav", bytes.Length, 1, DateTimeOffset.UtcNow)],
            []);
        using var handler = new PeerHandler(manifest, bytes, "Original Name.wav");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.Equal(0, status.Downloaded);
        Assert.Equal(1, status.Skipped);
        Assert.DoesNotContain(handler.Paths, path => path.EndsWith("/file", StringComparison.Ordinal));
        await using var verify = new MusicDbContext(options);
        Assert.Single(await verify.Songs.ToArrayAsync());
        var mapping = await verify.PeerSongs.SingleAsync();
        Assert.Equal(remoteId, mapping.RemoteSongId);
        Assert.Equal(localId, mapping.LocalSongId);
    }

    [Fact]
    public void PairingCodesCarryTheAddressAndKey()
    {
        var code = ServerPairing.Create("https://music.example.com/", "0123456789abcdef", "Studio");

        Assert.Equal(("https://music.example.com", "0123456789abcdef", "Studio"), ServerPairing.TryParse(code));
        Assert.Null(ServerPairing.TryParse("JST1.not-base64"));
        Assert.Null(ServerPairing.TryParse("hello"));
        Assert.Null(ServerPairing.TryParse(null));
    }

    [Fact]
    public async Task SyncCopiesATrackWhoseDurationDoesNotMatch()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            // Same title and artist, but a much longer recording: a live version
            // rather than a duplicate of the four-minute album track.
            database.Songs.Add(new Song
            {
                Id = Guid.NewGuid(),
                Title = "Ohms",
                Artist = "Deftones",
                Album = "Ohms",
                DurationSeconds = 240,
                FilePath = Path.Combine(root, "Ohms.wav"),
                Format = "wav",
                ModifiedAt = DateTimeOffset.UtcNow,
                IndexedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Ohms", "Deftones", "Live", "Rock", 2024, "wav", 44, 900, DateTimeOffset.UtcNow)],
            []);
        using var handler = new PeerHandler(manifest, WavBytes(), "Ohms live.wav");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.Equal(1, status.Downloaded);
        Assert.Equal(0, status.Skipped);
        Assert.True(File.Exists(Path.Combine(root, "Live", "Ohms live.wav")));
    }

    [Fact]
    public async Task SyncIgnoresANonAudioFileNameFromThePeer()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Ohms", "Deftones", "Live", "Rock", 2024, "wav", 44, 900, DateTimeOffset.UtcNow)],
            []);
        // The peer tries to put a non-audio file in the library by naming it in the
        // Content-Disposition header; only known audio extensions are trusted, so
        // the track lands under its title and manifest format instead.
        using var handler = new PeerHandler(manifest, WavBytes(), "payload.exe");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.Equal(1, status.Downloaded);
        Assert.True(File.Exists(Path.Combine(root, "Live", "Ohms.wav")));
        Assert.False(File.Exists(Path.Combine(root, "Live", "payload.exe")));
        // The temporary .part file is moved into place, never left behind.
        Assert.Empty(Directory.GetFiles(root, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ImportedSharedPlaylistBecomesTheListenersOwn()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        var remoteSongId = Guid.NewGuid();
        var localSongId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var sharedPlaylistId = Guid.NewGuid();
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            database.Songs.Add(new Song
            {
                Id = localSongId,
                Title = "Brand New",
                Artist = "Someone",
                FilePath = Path.Combine(root, "Brand New.wav"),
                Format = "wav",
                ModifiedAt = DateTimeOffset.UtcNow,
                IndexedAt = DateTimeOffset.UtcNow
            });
            database.Users.Add(new UserAccount
            {
                Id = userId,
                Username = "listener",
                PasswordHash = "x",
                Role = UserRoles.User,
                CreatedAt = DateTimeOffset.UtcNow
            });
            var playlist = new SharedPlaylist
            {
                Id = sharedPlaylistId,
                PeerId = peer.Id,
                RemotePlaylistId = Guid.NewGuid(),
                Name = "Road trip",
                RemoteUpdatedAt = DateTimeOffset.UtcNow,
                SyncedAt = DateTimeOffset.UtcNow,
                CoverContentType = "image/png",
                CoverData = [9, 8, 7]
            };
            var mapping = new PeerSong
            {
                Id = Guid.NewGuid(),
                PeerId = peer.Id,
                RemoteSongId = remoteSongId,
                LocalSongId = localSongId,
                Title = "Brand New",
                Artist = "Someone"
            };
            database.SharedPlaylists.Add(playlist);
            database.PeerSongs.Add(mapping);
            database.SharedPlaylistSongs.Add(new SharedPlaylistSong
            {
                Id = Guid.NewGuid(),
                SharedPlaylistId = playlist.Id,
                Position = 1,
                PeerSongId = mapping.Id
            });
            database.SharedPlaylistDismissals.Add(new SharedPlaylistDismissal
            {
                Id = Guid.NewGuid(),
                SharedPlaylistId = playlist.Id,
                UserId = userId,
                DismissedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
        }

        using var http = new HttpClient(new PeerHandler(
            new SyncManifest(null, [], []),
            WavBytes(),
            "unused.wav"));
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        var result = await sync.ImportSharedPlaylistAsync(sharedPlaylistId, userId);

        Assert.NotNull(result);
        Assert.Equal("Road trip", result!.Name);
        Assert.Equal(1, result.SongCount);

        await using var verify = new MusicDbContext(options);
        var copied = await verify.Playlists.AsNoTracking().SingleAsync();
        Assert.Equal(userId, copied.UserId);
        Assert.Equal("Road trip", copied.Name);
        Assert.Equal(new byte[] { 9, 8, 7 }, copied.CoverData);
        Assert.Equal("image/png", copied.CoverContentType);
        var track = await verify.PlaylistSongs.AsNoTracking().SingleAsync();
        Assert.Equal(localSongId, track.SongId);
        Assert.Single(await verify.SharedPlaylistImports.AsNoTracking().ToArrayAsync());
        // Adding a playlist the listener had dismissed clears the dismissal.
        Assert.Empty(await verify.SharedPlaylistDismissals.AsNoTracking().ToArrayAsync());
    }

    [Fact]
    public async Task SyncRejectsAManifestThatIsTooLarge()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        using var handler = new OversizedManifestHandler(32L * 1024 * 1024);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.False(status.Running);
        Assert.NotNull(status.Message);
        Assert.Equal(0, status.Total);
    }

    [Fact]
    public async Task SyncSkipsAFileThePeerSaysIsTooLarge()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Huge", "Someone", "Some Album", "Rock", 2024, "wav", 3L * 1024 * 1024 * 1024, 900, DateTimeOffset.UtcNow)],
            []);
        using var handler = new OversizedFileHandler(manifest, WavBytes());
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.False(status.Running);
        Assert.Equal(0, status.Downloaded);
        Assert.Empty(Directory.GetFiles(root, "*.wav", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PlanEstimatesMissingSongsAndAvailableSpace()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Local"));
        var localPath = Path.Combine(root, "Local", "Already Here.wav");
        await File.WriteAllBytesAsync(localPath, WavBytes());

        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        var duplicateId = Guid.NewGuid();
        var newId = Guid.NewGuid();
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            database.Songs.Add(new Song
            {
                Id = duplicateId,
                Title = "Already Here",
                Artist = "Someone",
                Album = "Local",
                FilePath = localPath,
                Format = "wav",
                SizeBytes = new FileInfo(localPath).Length,
                ModifiedAt = DateTimeOffset.UtcNow,
                IndexedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync();
        }

        var manifest = new SyncManifest(
            "Studio",
            [
                new SyncManifestSong(newId, "Brand New", "Someone", "Some Album", "Rock", 2024, "wav", 100L * 1024 * 1024, 1, DateTimeOffset.UtcNow),
                new SyncManifestSong(duplicateId, "Already Here", "Someone", "Some Album", "Rock", 2024, "wav", 50L * 1024 * 1024, 1, DateTimeOffset.UtcNow)
            ],
            []);
        using var handler = new PeerHandler(manifest, WavBytes(), "Brand New.wav");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http, 1024L * 1024 * 1024);
        var sync = provider.GetRequiredService<ServerSyncService>();

        var plan = await sync.PlanAsync(peer.Id);

        Assert.NotNull(plan);
        Assert.Equal(1, plan!.MissingSongs);
        Assert.Equal(1, plan.SkippedSongs);
        Assert.Equal(100L * 1024 * 1024, plan.RequiredBytes);
        Assert.Equal(plan.RequiredBytes + 512L * 1024 * 1024, plan.RequiredWithHeadroomBytes);
        Assert.Equal(1024L * 1024 * 1024, plan.AvailableBytes);
        Assert.True(plan.CanStart);
        Assert.Null(plan.Reason);
    }

    [Fact]
    public async Task SyncRefusesToStartWhenTheTargetVolumeIsTooSmall()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Brand New", "Someone", "Some Album", "Rock", 2024, "wav", 100L * 1024 * 1024, 1, DateTimeOffset.UtcNow)],
            []);
        using var handler = new PeerHandler(manifest, WavBytes(), "Brand New.wav");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http, 10L * 1024 * 1024);
        var sync = provider.GetRequiredService<ServerSyncService>();

        Assert.True(sync.TryStart(peer.Id, out _, out _));
        var status = await WaitForCompletion(sync);

        Assert.False(status.Running);
        Assert.Equal(0, status.Downloaded);
        Assert.Contains("space", status.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(root, "*.wav", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PlanReportsWhenTheTargetVolumeIsTooSmall()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var peer = new ServerPeer
        {
            Id = Guid.NewGuid(),
            Name = "Studio",
            BaseUrl = "http://peer.local",
            SyncKey = "peer-key",
            CreatedAt = DateTimeOffset.UtcNow
        };
        await using (var database = new MusicDbContext(options))
        {
            database.ServerPeers.Add(peer);
            await database.SaveChangesAsync();
        }

        var remoteId = Guid.NewGuid();
        var manifest = new SyncManifest(
            "Studio",
            [new SyncManifestSong(remoteId, "Brand New", "Someone", "Some Album", "Rock", 2024, "wav", 100L * 1024 * 1024, 1, DateTimeOffset.UtcNow)],
            []);
        using var handler = new PeerHandler(manifest, WavBytes(), "Brand New.wav");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://peer.local") };
        using var provider = BuildProvider(options, root, http, 10L * 1024 * 1024);
        var sync = provider.GetRequiredService<ServerSyncService>();

        var plan = await sync.PlanAsync(peer.Id);

        Assert.NotNull(plan);
        Assert.False(plan!.CanStart);
        Assert.Equal(100L * 1024 * 1024, plan.RequiredBytes);
        Assert.Equal(10L * 1024 * 1024, plan.AvailableBytes);
        Assert.Contains("space", plan.Reason, StringComparison.OrdinalIgnoreCase);
    }

    private static ServiceProvider BuildProvider(
        DbContextOptions<MusicDbContext> options,
        string root,
        HttpClient http,
        long availableBytes = long.MaxValue) =>
        BuildProvider(options, root, new StubFactory(http), availableBytes);

    private static ServiceProvider BuildProvider(
        DbContextOptions<MusicDbContext> options,
        string root,
        IHttpClientFactory httpClientFactory,
        long availableBytes = long.MaxValue)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Music:Root"] = root })
            .Build();
        var environment = new TestHostEnvironment(root);
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddSingleton(httpClientFactory);
        services.AddSingleton<ISyncDiskSpace>(new FakeDiskSpace(availableBytes));
        services.AddScoped(_ => new MusicDbContext(options));
        services.AddScoped(provider => new LocalMusicScanner(
            provider.GetRequiredService<MusicDbContext>(),
            configuration,
            environment,
            NullLogger<LocalMusicScanner>.Instance));
        services.AddSingleton<ILogger<ServerSyncService>>(NullLogger<ServerSyncService>.Instance);
        services.AddSingleton<ServerSyncService>();
        return services.BuildServiceProvider();
    }

    private static async Task<SyncStatus> WaitForCompletion(ServerSyncService service)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var status = service.GetCurrent();
            if (status is { Running: false })
            {
                return status;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The sync did not finish in time.");
    }

    private static byte[] WavBytes()
    {
        const int sampleRate = 8000;
        const int dataSize = sampleRate * 2;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataSize);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataSize);
        writer.Write(new byte[dataSize]);
        return stream.ToArray();
    }

    private sealed class PeerHandler(
        SyncManifest manifest,
        byte[] file,
        string fileName,
        byte[]? cover = null) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (!request.Headers.TryGetValues(ServerSyncService.KeyHeader, out var keys)
                || keys.FirstOrDefault() != "peer-key")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            if (path == "/api/sync/manifest")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(manifest, JsonOptions),
                        Encoding.UTF8,
                        "application/json")
                });
            }

            if (path.StartsWith("/api/sync/songs/", StringComparison.Ordinal)
                && path.EndsWith("/file", StringComparison.Ordinal))
            {
                var content = new ByteArrayContent(file);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = fileName
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }

            if (cover is not null
                && path.StartsWith("/api/sync/playlists/", StringComparison.Ordinal)
                && path.EndsWith("/cover", StringComparison.Ordinal))
            {
                var content = new ByteArrayContent(cover);
                content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class OversizedManifestHandler(long reportedLength) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/sync/manifest")
            {
                var manifest = new SyncManifest("Studio", [], []);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new OversizedContent(
                        JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions),
                        reportedLength)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class OversizedFileHandler(SyncManifest manifest, byte[] file) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/sync/manifest")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(manifest, JsonOptions),
                        Encoding.UTF8,
                        "application/json")
                });
            }

            if (path.StartsWith("/api/sync/songs/", StringComparison.Ordinal)
                && path.EndsWith("/file", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new OversizedContent(file, 3L * 1024 * 1024 * 1024)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    /// <summary>Reports a larger Content-Length than the body it writes.</summary>
    private sealed class OversizedContent(byte[] data, long reportedLength) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(data, 0, data.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = reportedLength;
            return true;
        }
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    /// <summary>
    /// Hands out a new client over one shared handler, like the real factory does
    /// over a pooled handler: the service disposes the client after every run, so
    /// reusing the same instance would break a second pass.
    /// </summary>
    private sealed class HandlerFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://peer.local") };
    }

    private sealed class FakeDiskSpace(long availableBytes) : ISyncDiskSpace
    {
        public long AvailableBytes(string path) => availableBytes;
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Local.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
