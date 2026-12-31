using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class GenreLookupServiceTests
{
    [Fact]
    public async Task RunFillsMissingAndPlaceholderGenresButLeavesRealOnes()
    {
        var databaseName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        await using var database = new MusicDbContext(options);
        var missing = AddSong(database, "Orasul Incriminarii", "Solomon", null);
        var placeholder = AddSong(database, "Other Song", "Solomon", "Music");
        var real = AddSong(database, "Third Song", "Solomon", "Rock");
        // A genre stored by an older run, in the server's locale.
        var localized = AddSong(database, "Fourth Song", "Solomon", "Dans");
        localized.GenreFromTags = false;
        // These two already have artwork, so the cover backfill leaves them alone
        // and this test stays about genres.
        database.SongCovers.Add(StoredCover(real.Id));
        database.SongCovers.Add(StoredCover(localized.Id));
        // An older library used the playlist name as the album.
        var drive = AddSong(database, "Drive Song", "Solomon", "Rock");
        drive.Album = "Drive";
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Drive",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        database.Playlists.Add(playlist);
        database.PlaylistSongs.Add(new PlaylistSong
        {
            Id = Guid.NewGuid(),
            PlaylistId = playlist.Id,
            SongId = drive.Id,
            Position = 1,
            AddedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        using var http = new HttpClient(new DeezerHandler())
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        // The service resolves its own scope; share the InMemory store by name so
        // the scope can be disposed without disposing this test's context.
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.False(status.Running);
        Assert.Equal(3, status.Total);
        Assert.Equal(2, status.Tagged);

        database.ChangeTracker.Clear();
        var filled = await database.Songs.SingleAsync(song => song.Id == missing.Id);
        var replaced = await database.Songs.SingleAsync(song => song.Id == placeholder.Id);
        var untouched = await database.Songs.SingleAsync(song => song.Id == real.Id);
        var translated = await database.Songs.SingleAsync(song => song.Id == localized.Id);
        var fixedAlbum = await database.Songs.SingleAsync(song => song.Id == drive.Id);
        Assert.Equal("Rap/Hip Hop", filled.Genre);
        Assert.False(filled.GenreFromTags);
        Assert.NotNull(filled.MetadataUpdatedAt);
        Assert.NotNull(replaced.MetadataUpdatedAt);
        Assert.NotNull(fixedAlbum.MetadataUpdatedAt);
        Assert.Equal("Rap/Hip Hop", replaced.Genre);
        Assert.False(replaced.GenreFromTags);
        Assert.Equal("Rock", untouched.Genre);
        Assert.Equal("Dance", translated.Genre);
        Assert.Equal("Issa Album", fixedAlbum.Album);
        Assert.False(fixedAlbum.AlbumFromTags);
        Assert.NotNull(await database.SongCovers.SingleOrDefaultAsync(cover => cover.SongId == drive.Id));
        // The run reports what it found so the UI can show the matches.
        Assert.Contains(status.Matches, match => match.SongId == drive.Id
            && match.Album == "Issa Album"
            && match.Cover);
    }

    [Fact]
    public async Task RunBackfillsExternalPopularityFromDeezerRank()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var song = AddSong(database, "Ohms", "Solomon", "Rock");
        // A complete row from an older run: only the popularity backfill is due.
        song.PopularityLookupAt = null;
        database.SongCovers.Add(StoredCover(song.Id));
        await database.SaveChangesAsync();

        using var handler = new DeezerHandler { Rank = 912345 };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.Equal(1, status.Total);
        database.ChangeTracker.Clear();
        var stored = await database.Songs.SingleAsync(item => item.Id == song.Id);
        Assert.Equal(912345, stored.ExternalPopularity);
        Assert.NotNull(stored.PopularityLookupAt);

        // The attempted lookup is remembered, so a second run asks nothing.
        Assert.True(service.TryStart(out _, out _));
        var second = await WaitForCompletion(service);
        Assert.Equal(0, second.Total);
    }

    [Fact]
    public async Task RunFetchesACoverForATagCompleteSongWithNoArtwork()
    {
        var databaseName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        await using var database = new MusicDbContext(options);
        // A purchased track: album, genre and title are right, only the artwork is
        // missing from the file. The old job skipped it because nothing was missing
        // in the tags, so the row showed the placeholder forever.
        var song = AddSong(database, "Ohms", "Solomon", "Rock");
        await database.SaveChangesAsync();

        using var http = new HttpClient(new DeezerHandler())
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.False(status.Running);
        Assert.Equal(1, status.Total);
        Assert.Equal(0, status.Tagged);
        database.ChangeTracker.Clear();
        var cover = await database.SongCovers.SingleOrDefaultAsync(item => item.SongId == song.Id);
        Assert.NotNull(cover);
        Assert.Equal("image/jpeg", cover!.ContentType);
        // Filling the cover must not rewrite the tags the file already carried.
        var stored = await database.Songs.SingleAsync(item => item.Id == song.Id);
        Assert.Equal("Rock", stored.Genre);
        Assert.True(stored.GenreFromTags);
        Assert.True(stored.AlbumFromTags);
        Assert.NotNull(stored.MetadataLookupAt);
        Assert.Equal("https://cdn-images.dzcdn.net/cover.jpg", stored.CoverSourceUrl);
    }

    [Fact]
    public async Task ResolveCoverUrlFindsAndStoresTheDeezerCover()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var song = AddSong(database, "Ohms", "Solomon", "Rock");
        await database.SaveChangesAsync();

        using var http = new HttpClient(new DeezerHandler())
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        var url = await service.ResolveCoverUrlAsync(song.Id, CancellationToken.None);

        Assert.Equal("https://cdn-images.dzcdn.net/cover.jpg", url);
        database.ChangeTracker.Clear();
        var stored = await database.Songs.SingleAsync(item => item.Id == song.Id);
        Assert.Equal("https://cdn-images.dzcdn.net/cover.jpg", stored.CoverSourceUrl);
    }

    [Fact]
    public async Task RunSkipsSongsAlreadyAttemptedRecently()
    {
        var databaseName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        await using var database = new MusicDbContext(options);
        var recent = AddSong(database, "Recent Miss", "Solomon", null);
        recent.MetadataLookupAt = DateTimeOffset.UtcNow.AddDays(-1);
        var stale = AddSong(database, "Stale Miss", "Solomon", null);
        stale.MetadataLookupAt = DateTimeOffset.UtcNow.AddDays(-31);
        await database.SaveChangesAsync();

        using var handler = new DeezerHandler();
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0",
                ["Genres:RetryDays"] = "30"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        // Only the song outside the retry window is asked about again.
        Assert.Equal(1, status.Total);
        database.ChangeTracker.Clear();
        var recentAfter = await database.Songs.SingleAsync(song => song.Id == recent.Id);
        var staleAfter = await database.Songs.SingleAsync(song => song.Id == stale.Id);
        Assert.Null(recentAfter.Genre);
        Assert.Equal("Rap/Hip Hop", staleAfter.Genre);
        Assert.NotNull(staleAfter.MetadataLookupAt);
    }

    [Fact]
    public async Task RunCleansImportedTitlesWithoutAskingDeezer()
    {
        var databaseName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        await using var database = new MusicDbContext(options);
        var dirty = AddSong(database, "Metro Boomin & Future - \"Superhero\" (Official Video)", "Metro Boomin Official", "Rock");
        dirty.Album = "Heroes & Villains";
        // It already has artwork, so the title cleanup is the only reason to touch it.
        database.SongCovers.Add(StoredCover(dirty.Id));
        await database.SaveChangesAsync();

        var handler = new DeezerHandler();
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.Equal(1, status.Total);
        Assert.Contains("Cleaned up 1 title.", status.Message);
        Assert.DoesNotContain("/search", handler.Paths);
        var match = Assert.Single(status.Matches);
        Assert.Equal("Superhero", match.Title);
        Assert.Equal("Metro Boomin", match.Artist);
        Assert.Equal("Metro Boomin & Future - \"Superhero\" (Official Video)", match.PreviousTitle);
        Assert.False(match.Cover);

        database.ChangeTracker.Clear();
        var cleaned = await database.Songs.SingleAsync(song => song.Id == dirty.Id);
        Assert.Equal("Superhero", cleaned.Title);
        Assert.Equal("Metro Boomin", cleaned.Artist);
        Assert.Equal("Rock", cleaned.Genre);
        Assert.Equal("Heroes & Villains", cleaned.Album);
    }

    [Fact]
    public async Task RunDoesNotGiveAParodyTheAlbumOfTheOriginalSong()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var parody = AddSong(database, "Neon Zai's", "Lil Zaiu Vert", "Rock");
        // No album, so the lookup asks Deezer about it.
        parody.Album = null;
        await database.SaveChangesAsync();

        var handler = new DeezerHandler
        {
            // Deezer answers a parody search with the original track.
            FixedTrack = ("Neon Guts", "Lil Uzi Vert")
        };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.Empty(status.Matches);
        database.ChangeTracker.Clear();
        var unchanged = await database.Songs.SingleAsync(song => song.Id == parody.Id);
        Assert.Null(unchanged.Album);
        Assert.Equal("Rock", unchanged.Genre);
        Assert.Empty(await database.SongCovers.ToArrayAsync());
    }

    [Fact]
    public async Task RunMovesAlbumsFilledByAnEarlierRunOutOfThePlaylistFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-music-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "Drive"));
        var filePath = Path.Combine(root, "Drive", "song.mp3");
        await File.WriteAllBytesAsync(filePath, new byte[8 * 1024]);

        try
        {
            var options = new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            await using var database = new MusicDbContext(options);
            var song = AddSong(database, "Bank Account", "21 Savage", "Rap/Hip Hop");
            song.Album = "Issa Album";
            // An earlier run filled the album; the file never moved.
            song.AlbumFromTags = false;
            song.FilePath = filePath;
            await database.SaveChangesAsync();

            using var http = new HttpClient(new DeezerHandler())
            {
                BaseAddress = new Uri("https://api.deezer.com")
            };
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Genres:DelayMilliseconds"] = "0",
                    ["Music:Root"] = root
                })
                .Build();
            var services = new ServiceCollection();
            services.AddScoped(_ => new MusicDbContext(options));
            using var provider = services.BuildServiceProvider();
            var service = new GenreLookupService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                new StubFactory(http),
                configuration,
                new SongFileOrganizer(
                    configuration,
                    new TestHostEnvironment(root),
                    NullLogger<SongFileOrganizer>.Instance),
                NullLogger<GenreLookupService>.Instance);

            Assert.True(service.TryStart(out _, out _));
            var status = await WaitForCompletion(service);

            Assert.Contains("Moved 1 song into the album folder.", status.Message);
            database.ChangeTracker.Clear();
            var moved = await database.Songs.SingleAsync(candidate => candidate.Id == song.Id);
            Assert.Equal(Path.Combine(root, "Issa Album", "song.mp3"), moved.FilePath);
            Assert.True(File.Exists(moved.FilePath));
            Assert.False(File.Exists(filePath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RunClearsAPlaylistNameWhenDeezerFindsNoMatch()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var song = AddSong(database, "Everyday", "ASAPROCKYUPTOWN", "Rock");
        song.Album = "Drive";
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Drive",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        database.Playlists.Add(playlist);
        database.PlaylistSongs.Add(new PlaylistSong
        {
            Id = Guid.NewGuid(),
            PlaylistId = playlist.Id,
            SongId = song.Id,
            Position = 1,
            AddedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        var handler = new DeezerHandler
        {
            FixedTrack = ("Something Else", "Another Artist")
        };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.Contains("Cleared 1 wrong album name.", status.Message);
        database.ChangeTracker.Clear();
        var cleared = await database.Songs.SingleAsync(candidate => candidate.Id == song.Id);
        Assert.Null(cleared.Album);
        Assert.False(cleared.AlbumFromTags);
    }

    [Fact]
    public async Task RunMatchesAnUploadWhoseTitleStartsWithTheRealArtist()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var song = AddSong(database, "Chief Keef - Love Sosa", "DGainz", "Rock");
        song.Album = null;
        await database.SaveChangesAsync();

        var handler = new DeezerHandler
        {
            // The uploader channel is the stored artist; the title names the act.
            FixedTrack = ("Love Sosa", "Chief Keef")
        };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.Contains(status.Matches, match => match.SongId == song.Id
            && match.Album == "Issa Album"
            && match.Artist == "Chief Keef"
            && match.Title == "Love Sosa");
        database.ChangeTracker.Clear();
        var fixedSong = await database.Songs.SingleAsync(candidate => candidate.Id == song.Id);
        Assert.Equal("Chief Keef", fixedSong.Artist);
        Assert.Equal("Love Sosa", fixedSong.Title);
        Assert.Equal("Issa Album", fixedSong.Album);
    }

    [Fact]
    public async Task RunDoesNotOverwriteASongEditedWhileTheLookupWasRunning()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var song = AddSong(database, "Orasul Incriminarii", "Solomon", null);
        await database.SaveChangesAsync();

        var handler = new DeezerHandler
        {
            OnSearch = () =>
            {
                using var edit = new MusicDbContext(options);
                var row = edit.Songs.Single(item => item.Id == song.Id);
                row.Title = "My Edited Title";
                row.Album = "My Album";
                row.Genre = "My Genre";
                row.MetadataEdited = true;
                edit.SaveChanges();
            }
        };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        await WaitForCompletion(service);

        database.ChangeTracker.Clear();
        var stored = await database.Songs.SingleAsync(item => item.Id == song.Id);
        Assert.Equal("My Edited Title", stored.Title);
        Assert.Equal("My Album", stored.Album);
        Assert.Equal("My Genre", stored.Genre);
        Assert.True(stored.MetadataEdited);
    }

    [Fact]
    public async Task RunFinishesWhenASongIsDeletedWhileTheLookupWasRunning()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var song = AddSong(database, "Orasul Incriminarii", "Solomon", null);
        await database.SaveChangesAsync();

        var deleted = false;
        var handler = new DeezerHandler
        {
            OnSearch = () =>
            {
                if (deleted) return;
                using var edit = new MusicDbContext(options);
                var row = edit.Songs.Single(item => item.Id == song.Id);
                edit.Songs.Remove(row);
                edit.SaveChanges();
                deleted = true;
            }
        };
        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new StubFactory(http),
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.False(status.Running);
        database.ChangeTracker.Clear();
        Assert.Null(await database.Songs.SingleOrDefaultAsync(item => item.Id == song.Id));
    }

    [Fact]
    public async Task RunDetectsTheArtistsOriginAndStoresItOnEverySong()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var first = AddSong(database, "Song One", "Smiley", "Pop");
        var second = AddSong(database, "Song Two", "Smiley", "Pop");
        database.SongCovers.Add(StoredCover(first.Id));
        database.SongCovers.Add(StoredCover(second.Id));
        await database.SaveChangesAsync();

        using var deezerHttp = new HttpClient(new DeezerHandler())
        {
            BaseAddress = new Uri("https://api.deezer.com")
        };
        using var wikidataHttp = new HttpClient(new WikidataOriginHandler())
        {
            BaseAddress = new Uri("https://www.wikidata.org")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Genres:DelayMilliseconds"] = "0",
                ["Origins:DelayMilliseconds"] = "0"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var factory = new NamedStubFactory(deezerHttp, wikidataHttp);
        var origins = new ArtistOriginLookupService(
            factory,
            configuration,
            NullLogger<ArtistOriginLookupService>.Instance);
        var service = new GenreLookupService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            factory,
            configuration,
            new SongFileOrganizer(
                configuration,
                new TestHostEnvironment(Path.GetTempPath()),
                NullLogger<SongFileOrganizer>.Instance),
            NullLogger<GenreLookupService>.Instance,
            origins);

        Assert.True(service.TryStart(out _, out _));
        var status = await WaitForCompletion(service);

        Assert.Equal(1, status.Total);
        Assert.Contains("Detected the origin for 2 songs.", status.Message);
        database.ChangeTracker.Clear();
        var stored = await database.Songs.ToListAsync();
        Assert.All(stored, song => Assert.Equal("RO", song.Country));
    }

    private static async Task<GenreLookupStatus> WaitForCompletion(GenreLookupService service)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var status = service.GetCurrent();
            if (status is { Running: false })
            {
                return status;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("The genre lookup did not finish in time.");
    }

    private static SongCover StoredCover(Guid songId) => new()
    {
        SongId = songId,
        ContentType = "image/jpeg",
        Data = [0xFF, 0xD8, 0xFF, 0xE0],
        UpdatedAt = DateTimeOffset.UtcNow
    };

    private static Song AddSong(MusicDbContext database, string title, string? artist, string? genre)
    {
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            Album = "City Lights",
            Genre = genre,
            FilePath = $"/music/{Guid.NewGuid():N}.mp3",
            Format = "mp3",
            DurationSeconds = 180,
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow,
            // Existing tests focus on metadata/cover runs; popularity backfill
            // has its own test and should not make every fixture a candidate.
            PopularityLookupAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        return song;
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Local.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class NamedStubFactory(HttpClient deezer, HttpClient wikidata) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            name == "wikidata" ? wikidata : deezer;
    }

    private sealed class WikidataOriginHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var json = "{\"search\":[{\"label\":\"Smiley\",\"description\":\"Romanian musician\"}]}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class DeezerHandler : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        /// <summary>Overrides what every search returns, to simulate a bad match.</summary>
        public (string Title, string Artist)? FixedTrack { get; set; }

        /// <summary>Runs while a lookup request is in flight, to simulate concurrent edits.</summary>
        public Action? OnSearch { get; set; }

        public int? Rank { get; set; } = 850000;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (path == "/search")
            {
                OnSearch?.Invoke();
            }
            if (path == "/genre")
            {
                var english = request.Headers.TryGetValues("Accept-Language", out var values)
                    && values.Any(value => value.StartsWith("en", StringComparison.OrdinalIgnoreCase));
                var body = english
                    ? """
                        {"data":[{"id":113,"name":"Dance"},{"id":116,"name":"Rap/Hip Hop"}]}
                        """
                    : """
                        {"data":[{"id":113,"name":"Dans"},{"id":116,"name":"Rap/Hip Hop"}]}
                        """;
                return Task.FromResult(JsonResponse(body));
            }

            if (path == "/cover.jpg")
            {
                var image = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0]);
                image.Headers.ContentType = new("image/jpeg");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = image });
            }

            var json = path switch
            {
                "/search" => SearchBody(request),
                "/album/333" => """
                    {"title":"Issa Album","genres":{"data":[{"id":116,"name":"Rap/Hip Hop"}]},"genre_id":116,"cover_xl":"https://cdn-images.dzcdn.net/cover.jpg"}
                    """,
                _ => """{"error":{"type":"DataException","message":"not found"}}"""
            };
            return Task.FromResult(JsonResponse(json));
        }

        private string SearchBody(HttpRequestMessage request)
        {
            var query = HttpUtility.ParseQueryString(request.RequestUri!.Query).Get("q") ?? string.Empty;
            var (title, artist) = FixedTrack ?? TrackFor(query);
            var rank = Rank;
            return JsonSerializer.Serialize(new
            {
                data = new[]
                {
                    new
                    {
                        title,
                        artist = new { name = artist },
                        album = new { id = 333 },
                        rank
                    }
                }
            });
        }

        private static (string Title, string Artist) TrackFor(string query)
        {
            // The real service searches "<artist> <title>" first, so the fake
            // catalogue answers with that title by that artist.
            const string prefix = "Solomon ";
            var title = query.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? query[prefix.Length..]
                : query;
            return (title, "Solomon");
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
