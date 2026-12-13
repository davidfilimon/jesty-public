using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class LocalMusicScannerTests
{
    [Fact]
    public async Task ScanIndexesLocalPathAndRescanUpdatesExistingSong()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        var albumDirectory = Path.Combine(root, "Sample Album");
        Directory.CreateDirectory(albumDirectory);
        var filePath = Path.Combine(albumDirectory, "Test Artist - Test Song.wav");
        await File.WriteAllBytesAsync(filePath, CreateWaveFile(1));

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var environment = new TestHostEnvironment(root);
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            environment,
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            var firstScan = await scanner.ScanAsync();
            var secondScan = await scanner.ScanAsync();
            var song = await database.Songs.SingleAsync();

            Assert.Equal(new ScanResult(1, 1, 0, 0), firstScan);
            Assert.Equal(new ScanResult(1, 0, 1, 0), secondScan);
            Assert.Equal("Test Artist", song.Artist);
            Assert.Equal("Test Song", song.Title);
            Assert.Equal("Sample Album", song.Album);
            Assert.Equal(Path.GetFullPath(filePath), song.FilePath);
            Assert.Equal("wav", song.Format);
            Assert.Equal(1, song.DurationSeconds);
            Assert.Equal(new FileInfo(filePath).Length, song.SizeBytes);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanIfCountChangedSkipsUnchangedLibraryAndIndexesNewFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var firstFile = Path.Combine(root, "First Artist - First Song.wav");
        await File.WriteAllBytesAsync(firstFile, CreateWaveFile(1));

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            await scanner.ScanAsync();
            var unchangedScan = await scanner.ScanIfCountChangedAsync();
            Assert.Equal(new ScanResult(1, 0, 0, 0), unchangedScan);

            var secondFile = Path.Combine(root, "Second Artist - Second Song.wav");
            await File.WriteAllBytesAsync(secondFile, CreateWaveFile(1));
            var changedScan = await scanner.ScanIfCountChangedAsync();

            Assert.Equal(new ScanResult(2, 1, 1, 0), changedScan);
            Assert.Equal(2, await database.Songs.CountAsync());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanIfCountChangedRemovesUnreferencedEntryForRenamedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var oldPath = Path.Combine(root, "Artist - Old Name.wav");
        var newPath = Path.Combine(root, "Artist - New Name.wav");
        await File.WriteAllBytesAsync(oldPath, CreateWaveFile(1));

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            await scanner.ScanAsync();
            File.Move(oldPath, newPath);

            var result = await scanner.ScanIfCountChangedAsync();
            var remainingSong = await database.Songs.SingleAsync();

            Assert.Equal(new ScanResult(1, 1, 0, 1), result);
            Assert.Equal(Path.GetFullPath(newPath), remainingSong.FilePath);
            Assert.Equal("New Name", remainingSong.Title);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanIfCountChangedCleansStaleEntryWhenRenamedPathIsAlreadyIndexed()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var oldPath = Path.Combine(root, "Artist - Old Name.wav");
        var newPath = Path.Combine(root, "Artist - New Name.wav");
        await File.WriteAllBytesAsync(newPath, CreateWaveFile(1));

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        database.Songs.AddRange(
            new Song { Id = Guid.NewGuid(), Title = "Old Name", FilePath = oldPath, Format = "wav" },
            new Song { Id = Guid.NewGuid(), Title = "New Name", FilePath = newPath, Format = "wav" });
        await database.SaveChangesAsync();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            var result = await scanner.ScanIfCountChangedAsync();
            var remainingSong = await database.Songs.SingleAsync();

            Assert.Equal(new ScanResult(1, 0, 0, 1), result);
            Assert.Equal(Path.GetFullPath(newPath), remainingSong.FilePath);
            Assert.Null(remainingSong.DurationSeconds);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanIfCountChangedRemovesMissingSongsAndTheirPlaylistAndLikeReferences()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        // One real file keeps the folder non-empty, so the scan is allowed to
        // remove the missing row without tripping the unmounted-disk guard.
        var remainingPath = Path.Combine(root, "REMAINING.wav");
        File.WriteAllBytes(remainingPath, new byte[128]);
        var songId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var playlistId = Guid.NewGuid();
        var timestamp = DateTimeOffset.UtcNow;
        var song = new Song
        {
            Id = songId,
            Title = "Missing track",
            FilePath = Path.Combine(root, "MELTDOWN.wav"),
            Format = "wav"
        };
        var user = new UserAccount
        {
            Id = userId,
            Username = "test-user",
            PasswordHash = "test-hash",
            CreatedAt = timestamp
        };
        var playlist = new Playlist
        {
            Id = playlistId,
            UserId = userId,
            User = user,
            Name = "Test playlist",
            CreatedAt = timestamp,
            UpdatedAt = timestamp
        };
        var playlistSong = new PlaylistSong
        {
            Id = Guid.NewGuid(),
            PlaylistId = playlistId,
            Playlist = playlist,
            SongId = songId,
            Song = song,
            Position = 0,
            AddedAt = timestamp
        };
        var likedSong = new LikedSong
        {
            UserId = userId,
            User = user,
            SongId = songId,
            Song = song,
            LikedAt = timestamp
        };
        playlist.Songs.Add(playlistSong);
        song.Playlists.Add(playlistSong);
        song.Likes.Add(likedSong);
        user.Playlists.Add(playlist);
        user.LikedSongs.Add(likedSong);

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        database.AddRange(user, song);
        await database.SaveChangesAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Music:Root"] = root })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            var result = await scanner.ScanIfCountChangedAsync();

            Assert.Equal(new ScanResult(1, 1, 0, 1), result);
            var remaining = await database.Songs.SingleAsync();
            Assert.Equal(remainingPath, remaining.FilePath);
            Assert.Empty(await database.PlaylistSongs.ToArrayAsync());
            Assert.Empty(await database.LikedSongs.ToArrayAsync());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanIgnoresUnsupportedFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "not audio");

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            var result = await scanner.ScanAsync();

            Assert.Equal(new ScanResult(0, 0, 0, 0), result);
            Assert.Empty(await database.Songs.ToArrayAsync());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanPrefersEmbeddedTagsOverTheFileNameAndFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        var albumDirectory = Path.Combine(root, "Folder Album");
        Directory.CreateDirectory(albumDirectory);
        var filePath = Path.Combine(albumDirectory, "Folder Artist - Folder Song.wav");
        await File.WriteAllBytesAsync(filePath, CreateWaveFile(1));
        using (var audioFile = TagLib.File.Create(filePath))
        {
            audioFile.Tag.Title = "Tagged Song";
            audioFile.Tag.Performers = ["Tagged Artist"];
            audioFile.Tag.Album = "Tagged Album";
            audioFile.Save();
        }

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            await scanner.ScanAsync();
            var song = await database.Songs.SingleAsync();

            Assert.Equal("Tagged Song", song.Title);
            Assert.Equal("Tagged Artist", song.Artist);
            Assert.Equal("Tagged Album", song.Album);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanKeepsMalformedAudioAndLeavesItsDurationUnavailable()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await File.WriteAllBytesAsync(Path.Combine(root, "broken.wav"), [1, 2, 3, 4]);
        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            var result = await scanner.ScanAsync();
            var song = await database.Songs.SingleAsync();

            Assert.Equal(new ScanResult(1, 1, 0, 0), result);
            Assert.Null(song.DurationSeconds);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanLeavesTheAlbumEmptyForTheUnknownAlbumFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        var unknownDirectory = Path.Combine(root, "Unknown Album");
        Directory.CreateDirectory(unknownDirectory);
        await File.WriteAllBytesAsync(
            Path.Combine(unknownDirectory, "No Album Artist - No Album Song.wav"),
            CreateWaveFile(1));
        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            await scanner.ScanAsync();
            var song = await database.Songs.SingleAsync();

            Assert.Null(song.Album);
            Assert.Equal("No Album Song", song.Title);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RescanKeepsALookedUpGenreButClearsAStaleTagGenre()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        await File.WriteAllBytesAsync(
            Path.Combine(root, "First Artist - First Song.wav"),
            CreateWaveFile(1));
        await File.WriteAllBytesAsync(
            Path.Combine(root, "Second Artist - Second Song.wav"),
            CreateWaveFile(1));
        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            await scanner.ScanAsync();
            var songs = await database.Songs.OrderBy(song => song.Title).ToArrayAsync();
            // The first song's genre and album came from Deezer, not from the file.
            songs[0].Genre = "Rap/Hip Hop";
            songs[0].GenreFromTags = false;
            songs[0].Album = "Issa Album";
            songs[0].AlbumFromTags = false;
            // The second one still points at tags that the file no longer has.
            songs[1].Genre = "Rock";
            songs[1].GenreFromTags = true;
            songs[1].Album = "Drive";
            songs[1].AlbumFromTags = true;
            await database.SaveChangesAsync();

            await scanner.ScanAsync();
            var rescanned = await database.Songs.OrderBy(song => song.Title).ToArrayAsync();

            Assert.Equal("Rap/Hip Hop", rescanned[0].Genre);
            Assert.Equal("Issa Album", rescanned[0].Album);
            Assert.Null(rescanned[1].Genre);
            Assert.Null(rescanned[1].Album);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static byte[] CreateWaveFile(int durationSeconds)
    {
        const int sampleRate = 8_000;
        const short channels = 1;
        const short bitsPerSample = 8;
        var dataLength = sampleRate * durationSeconds * channels * bitsPerSample / 8;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataLength);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * bitsPerSample / 8);
        writer.Write((short)(channels * bitsPerSample / 8));
        writer.Write(bitsPerSample);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
        return stream.ToArray();
    }

    [Fact]
    public async Task ScanStripsTheArtistPrefixAndUploadMarkersFromImportedTitles()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        var albumDirectory = Path.Combine(root, "Unknown Album");
        Directory.CreateDirectory(albumDirectory);
        var filePath = Path.Combine(albumDirectory, "Metro Boomin - Song.wav");
        await File.WriteAllBytesAsync(filePath, CreateWaveFile(1));
        using (var audioFile = TagLib.File.Create(filePath))
        {
            audioFile.Tag.Title = "Metro Boomin & Future - \"Superhero\" (Official Music Video)";
            audioFile.Tag.Performers = ["Metro Boomin Official"];
            audioFile.Save();
        }

        await using var database = new MusicDbContext(
            new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Music:Root"] = root
            })
            .Build();
        var scanner = new LocalMusicScanner(
            database,
            configuration,
            new TestHostEnvironment(root),
            NullLogger<LocalMusicScanner>.Instance);

        try
        {
            await scanner.ScanAsync();
            var song = await database.Songs.SingleAsync();

            Assert.Equal("Superhero", song.Title);
            Assert.Equal("Metro Boomin", song.Artist);
            Assert.Null(song.Album);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Music.Api.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
