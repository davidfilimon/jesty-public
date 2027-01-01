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
using Microsoft.Extensions.Primitives;

namespace Jesty.Local.Tests;

public sealed class LibrarySearchTests
{
    [Fact]
    public void OneEditDistanceAcceptsTypoTranspositionAndLengthChanges()
    {
        Assert.True(LibrarySearchSnapshot.IsWithinOneEdit("kendrik", "kendrick"));
        Assert.True(LibrarySearchSnapshot.IsWithinOneEdit("traivs", "travis"));
        Assert.True(LibrarySearchSnapshot.IsWithinOneEdit("lamr", "lamar"));
        Assert.True(LibrarySearchSnapshot.IsWithinOneEdit("humbl", "humble"));
        Assert.True(LibrarySearchSnapshot.IsWithinOneEdit("same", "same"));
        Assert.False(LibrarySearchSnapshot.IsWithinOneEdit("dreek", "drake"));
        Assert.False(LibrarySearchSnapshot.IsWithinOneEdit("kendrick", "lamar"));
    }

    [Fact]
    public async Task SongsRankTitleBeforeArtistBeforeAlbum()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Kendrick Lamar Tribute", "Someone", "Mixtape", "Vol 1");
        await harness.AddSongAsync("Humble", "Kendrick Lamar", "DAMN.", "Vol 1");
        await harness.AddSongAsync("Random", "Other", "Kendrick Covers", "Vol 2");

        var results = await harness.SearchAsync("kendrick");

        Assert.Equal(
            ["Kendrick Lamar Tribute", "Humble", "Random"],
            results.Songs.Select(song => song.Title).ToArray());
        Assert.Equal("artist", results.TopResult?.Kind);
        Assert.Equal("Kendrick Lamar", results.TopResult?.Title);
        Assert.NotEmpty(results.Artists);
        Assert.Equal("Kendrick Lamar", results.Artists[0].Name);
        Assert.Equal(1, results.Artists[0].SongCount);
        Assert.Contains(results.Albums, album => album.Name == "Kendrick Covers" && album.SongCount == 1);
    }

    [Fact]
    public async Task PopularityBreaksTiesAndPrefixBeatsContains()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Ohms (BBC Radio)", "Deftones", "Live", "Vol 1", popularity: 900_000);
        await harness.AddSongAsync("Ohms (Live)", "Deftones", "Live", "Vol 1", popularity: 1_000);
        await harness.AddSongAsync("Ohms", "Deftones", "Ohms", "Vol 2", popularity: 10);

        var results = await harness.SearchAsync("ohms");

        // Exact title first, then the two prefix matches ordered by popularity.
        Assert.Equal(
            ["Ohms", "Ohms (BBC Radio)", "Ohms (Live)"],
            results.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task FuzzyPassFindsATypoInAnArtistName()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Humble", "Kendrick Lamar", "DAMN.", "Vol 1");
        await harness.AddSongAsync("Sicko Mode", "Travis Scott", "Astroworld", "Vol 2");

        var kendrick = await harness.SearchAsync("kendrik lamar");
        Assert.Equal(["Humble"], kendrick.Songs.Select(song => song.Title).ToArray());

        var travis = await harness.SearchAsync("traivs");
        Assert.Equal(["Sicko Mode"], travis.Songs.Select(song => song.Title).ToArray());
        // The typo still finds the artist suggestion.
        Assert.Contains(travis.Artists, artist => artist.Name == "Travis Scott");
    }

    [Fact]
    public async Task LibraryRootAndFilePathOnlyMatchesStayOutOfTheWay()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-search-{Guid.NewGuid():N}");
        await using var harness = await Harness.CreateAsync(root);
        await harness.AddSongAsync(
            "Alpha", "Artist A", "Album One", "Vol 1",
            filePath: Path.Combine(root, "Rock", "Alpha.mp3"));
        await harness.AddSongAsync(
            "Beta", "Artist B", "Album Two", "Vol 2",
            filePath: Path.Combine(root, "Rock", "Beta.mp3"));
        await harness.AddSongAsync(
            "Gamma", "Artist B", "Album Two", "Vol 2",
            filePath: Path.Combine(root, "Other", "Gamma.mp3"));

        // The library folder name itself never matches every song.
        var byRoot = await harness.SearchAsync("jesty-search");
        Assert.Empty(byRoot.Songs);

        // A path-only match is still found, but ranks below real field matches.
        var results = await harness.SearchAsync("rock");
        Assert.Equal(["Alpha", "Beta"], results.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task LikedOnlyFiltersToTheListenersLikesAndAffinityLiftsFavouriteArtists()
    {
        await using var harness = await Harness.CreateAsync();
        var listener = await harness.AddUserAsync("listener");
        var first = await harness.AddSongAsync("Buna Dimineata", "B.U.G. Mafia", "Romania", "Vol 1", popularity: 100);
        await harness.AddSongAsync("Buna Seara", "Bugbear", "Night", "Vol 2", popularity: 500_000);

        var anonymous = await harness.SearchAsync("bu");
        Assert.Equal(["Buna Seara", "Buna Dimineata"], anonymous.Songs.Select(song => song.Title).ToArray());

        await harness.LikeAsync(listener, first.Id);

        var personalized = await harness.SearchAsync("bu", userId: listener);
        Assert.Equal(["Buna Dimineata", "Buna Seara"], personalized.Songs.Select(song => song.Title).ToArray());

        var likedOnly = await harness.SearchAsync("bu", userId: listener, likedOnly: true);
        Assert.Equal(["Buna Dimineata"], likedOnly.Songs.Select(song => song.Title).ToArray());
        Assert.False(likedOnly.HasMoreSongs);

        var noUserLikes = await harness.SearchAsync("bu", likedOnly: true);
        Assert.Empty(noUserLikes.Songs);
    }

    [Fact]
    public async Task SingleLetterReturnsSongsWithoutSuggestions()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Alpha", "Artist A", "Album One", "Vol 1");
        await harness.AddUserAsync("alphauser");

        var results = await harness.SearchAsync("a", limit: 5);

        Assert.Equal(["Alpha"], results.Songs.Select(song => song.Title).ToArray());
        Assert.Empty(results.Artists);
        Assert.Empty(results.Albums);
        Assert.Empty(results.Accounts);
    }

    [Fact]
    public async Task HasMoreIsReportedWithoutCountQuery()
    {
        await using var harness = await Harness.CreateAsync();
        for (var index = 0; index < 4; index++)
        {
            await harness.AddSongAsync($"Track {index}", "Artist", "Album", $"Vol {index}");
        }

        var page = await harness.SearchAsync("track", limit: 2);

        Assert.Equal(2, page.Songs.Length);
        Assert.True(page.HasMoreSongs);

        var all = await harness.SearchAsync("track", limit: 4);
        Assert.Equal(4, all.Songs.Length);
        Assert.False(all.HasMoreSongs);
    }

    [Fact]
    public async Task AccountsAreReturnedAndAnExactUsernameIsTheTopResult()
    {
        await using var harness = await Harness.CreateAsync();
        var user = await harness.AddUserAsync("ana");
        await harness.AddSongAsync("Anaconda", "Musician", "Album", "Vol 1");

        var results = await harness.SearchAsync("ana");

        Assert.Contains(results.Accounts, account => account.UserId == user);
        Assert.Equal("account", results.TopResult?.Kind);
        Assert.Equal(user, results.TopResult?.UserId);
    }

    [Fact]
    public async Task SnapshotPicksUpNewSongsOnTheNextSearch()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Existing", "Artist", "Album", "Vol 1");
        var before = await harness.SearchAsync("newcomer");
        Assert.Empty(before.Songs);

        await harness.AddSongAsync("Newcomer", "Artist", "Album", "Vol 2");
        var after = await harness.SearchAsync("newcomer");
        Assert.Equal(["Newcomer"], after.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task ExactArtistWinsTopResultEvenWithSeveralQueryWords()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Humble", "Kendrick Lamar", "DAMN.", "Vol 1", popularity: 900_000);
        await harness.AddSongAsync("Money Trees", "Kendrick Lamar", "good kid, m.A.A.d city", "Vol 1", popularity: 800_000);

        var results = await harness.SearchAsync("kendrick lamar");

        Assert.Equal("artist", results.TopResult?.Kind);
        Assert.Equal("Kendrick Lamar", results.TopResult?.Title);
        Assert.Equal(2, results.Songs.Length);

        var prefix = await harness.SearchAsync("kendrick l");
        Assert.Equal("artist", prefix.TopResult?.Kind);
        Assert.Equal("Kendrick Lamar", prefix.TopResult?.Title);
    }

    [Fact]
    public async Task FuzzyMatchesNeverOutrankExactMatches()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Humle", "Unknown", "Album", "Vol 1", popularity: 1_000_000);
        await harness.AddSongAsync("Humble", "Kendrick Lamar", "DAMN.", "Vol 2", popularity: 0);

        var results = await harness.SearchAsync("humble");

        Assert.Equal(["Humble", "Humle"], results.Songs.Select(song => song.Title).ToArray());
        Assert.Equal("song", results.TopResult?.Kind);
        Assert.Equal("Humble", results.TopResult?.Title);
    }

    [Fact]
    public async Task FuzzyPassDoesNotRunWhenEnoughExactMatchesExist()
    {
        await using var harness = await Harness.CreateAsync();
        // Exact matches for "drake" plus a typo that only a fuzzy pass would
        // pull in. With a two-song limit the exact matches fill the window and
        // the fuzzy pass is skipped; with twenty the typo follows the exact
        // matches, never ahead of them.
        await harness.AddSongAsync("Drake Song", "Artist", "Album", "Vol 1");
        await harness.AddSongAsync("Drake Song", "Second", "Album", "Vol 2");
        await harness.AddSongAsync("Darke", "Typo Artist", "Album", "Vol 3");

        var limited = await harness.SearchAsync("drake", limit: 2);
        Assert.Equal(["Drake Song", "Drake Song"], limited.Songs.Select(song => song.Title).ToArray());

        var full = await harness.SearchAsync("drake", limit: 20);
        Assert.Contains(full.Songs, song => song.Title == "Darke");
        Assert.Equal("Drake Song", full.Songs[0].Title);
    }

    [Fact]
    public async Task LikedOnlyFindsOldLikesBeyondTheAffinityWindowAndFollowsLikeChanges()
    {
        await using var harness = await Harness.CreateAsync();
        var listener = await harness.AddUserAsync("collector");
        var oldest = await harness.AddSongAsync("Rare Gem", "Rare Act", "Album", "Vol 1");
        await harness.LikeManyAsync(listener, [oldest.Id], DateTimeOffset.UtcNow.AddDays(-30));
        for (var index = 0; index < 505; index++)
        {
            var filler = await harness.AddSongAsync(
                $"Filler {index}",
                "Filler Artist",
                "Album",
                $"Vol {index % 4}");
            await harness.LikeAsync(listener, filler.Id);
        }

        // The oldest like is past the 500-like affinity window, yet liked=true
        // still has to find it.
        var found = await harness.SearchAsync("rare act", userId: listener, likedOnly: true);
        Assert.Equal(["Rare Gem"], found.Songs.Select(song => song.Title).ToArray());

        // A like or unlike is visible on the next search, with no cache wait.
        var fresh = await harness.AddSongAsync("Fresh Like", "New Act", "Album", "Vol 9");
        await harness.LikeManyAsync(listener, [fresh.Id]);
        var afterLike = await harness.SearchAsync("fresh like", userId: listener, likedOnly: true);
        Assert.Equal(["Fresh Like"], afterLike.Songs.Select(song => song.Title).ToArray());

        await harness.UnlikeAsync(listener, fresh.Id);
        var afterUnlike = await harness.SearchAsync("fresh like", userId: listener, likedOnly: true);
        Assert.Empty(afterUnlike.Songs);
    }

    [Fact]
    public async Task ExactUsernameIsTheTopResultEvenWhenAnotherNameSortsFirst()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddUserAsync("a_ana");
        var exact = await harness.AddUserAsync("ana");
        await harness.AddSongAsync("Anaconda", "Musician", "Album", "Vol 1");

        var results = await harness.SearchAsync("ana");

        Assert.Equal("ana", results.Accounts[0].Username);
        Assert.Equal("account", results.TopResult?.Kind);
        Assert.Equal(exact, results.TopResult?.UserId);
    }

    [Fact]
    public async Task FileExtensionAndOldLibraryRootDoNotMatch()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Alpha", "Artist", "Album", "Vol 1", format: "ogg");

        // "mp3" must not match the .mp3 extension of the file path; only the
        // real format field matches a format word.
        var byExtension = await harness.SearchAsync("mp3");
        Assert.Empty(byExtension.Songs);
        var byFormat = await harness.SearchAsync("ogg");
        Assert.Equal(["Alpha"], byFormat.Songs.Select(song => song.Title).ToArray());

        // A path outside the library root contributes nothing, not its absolute
        // path, so a folder name elsewhere on disk cannot match the song.
        await harness.AddSongAsync(
            "Outside",
            "Artist",
            "Album",
            "Vol 4",
            filePath: Path.Combine(Path.GetTempPath(), "elsewhere-outside", "Outsider.mp3"));
        var byOutsidePath = await harness.SearchAsync("elsewhere");
        Assert.Empty(byOutsidePath.Songs);

        // Moving the library folder at runtime must rebuild the snapshot so the
        // new root folder name is stripped from the relative paths.
        var firstRoot = harness.Root;
        await harness.AddSongAsync(
            "Beta",
            "Artist",
            "Album",
            "Vol 2",
            filePath: Path.Combine(firstRoot, "Vol 2", "Beta.mp3"));
        await harness.SearchAsync("beta");
        var movedRoot = Path.Combine(Path.GetTempPath(), $"zqxjv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(movedRoot);
        harness.SetRoot(movedRoot);
        await harness.AddSongAsync(
            "Gamma",
            "Artist",
            "Album",
            "Vol 3",
            filePath: Path.Combine(movedRoot, "Vol 3", "Gamma.mp3"));

        var byMovedRootName = await harness.SearchAsync("zqxjv");
        Assert.Empty(byMovedRootName.Songs);
        var byFolder = await harness.SearchAsync("gamma");
        Assert.Equal(["Gamma"], byFolder.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task EmptyQueryReturnsNothing()
    {
        await using var harness = await Harness.CreateAsync();
        await harness.AddSongAsync("Alpha", "Artist", "Album", "Vol 1");

        var results = await harness.SearchAsync("   ");

        Assert.Empty(results.Songs);
        Assert.Null(results.TopResult);
        Assert.False(results.HasMoreSongs);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly DbContextOptions<MusicDbContext> options;
        private readonly ServiceProvider provider;
        private readonly MutableConfiguration configuration;

        private Harness(
            DbContextOptions<MusicDbContext> options,
            ServiceProvider provider,
            MutableConfiguration configuration,
            string root)
        {
            this.options = options;
            this.provider = provider;
            this.configuration = configuration;
            Root = root;
        }

        public string Root { get; private set; }

        public void SetRoot(string root)
        {
            Root = root;
            configuration["Music:Root"] = root;
        }

        public static Task<Harness> CreateAsync(string? root = null)
        {
            var contentRoot = Path.Combine(Path.GetTempPath(), $"jesty-search-root-{Guid.NewGuid():N}");
            Directory.CreateDirectory(contentRoot);
            var resolvedRoot = root ?? Path.Combine(contentRoot, "music");
            var configuration = new MutableConfiguration(new Dictionary<string, string?>
            {
                ["Music:Root"] = resolvedRoot,
            });
            var environment = new TestHostEnvironment(contentRoot);
            var options = new DbContextOptionsBuilder<MusicDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddSingleton<IConfiguration>(configuration);
            services.AddSingleton<IHostEnvironment>(environment);
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton(new PresenceTracker(TimeProvider.System));
            services.AddSingleton<IHttpClientFactory, UnusedHttpClientFactory>();
            // Every request sees the same InMemory store by name.
            services.AddScoped(_ => new MusicDbContext(options));
            services.AddSingleton<ArtistService>();
            services.AddSingleton(serviceProvider => new LibrarySearchIndex(
                serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                configuration,
                environment,
                TimeProvider.System,
                TimeSpan.Zero));
            services.AddScoped<UserProfileService>();
            services.AddScoped<LibrarySearchService>();
            var provider = services.BuildServiceProvider();
            return Task.FromResult(new Harness(options, provider, configuration, resolvedRoot));
        }

        public async Task<Song> AddSongAsync(
            string title,
            string artist,
            string album,
            string folder,
            int? popularity = null,
            string? filePath = null,
            string format = "mp3")
        {
            await using var database = new MusicDbContext(options);
            var song = new Song
            {
                Id = Guid.NewGuid(),
                Title = title,
                Artist = artist,
                Album = album,
                Genre = "Pop",
                Format = format,
                FilePath = filePath ?? $"/music/{folder}/{title}.{format}",
                ExternalPopularity = popularity is { } rank ? rank : 0,
                IndexedAt = DateTimeOffset.UtcNow,
                ModifiedAt = DateTimeOffset.UtcNow,
            };
            database.Songs.Add(song);
            await database.SaveChangesAsync();
            return song;
        }

        public async Task<Guid> AddUserAsync(string username)
        {
            await using var database = new MusicDbContext(options);
            var user = new UserAccount
            {
                Id = Guid.NewGuid(),
                Username = username,
                PasswordHash = "x",
                Role = UserRoles.User,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            database.Users.Add(user);
            await database.SaveChangesAsync();
            return user.Id;
        }

        public async Task LikeAsync(Guid userId, Guid songId) =>
            await LikeManyAsync(userId, [songId]);

        public async Task LikeManyAsync(
            Guid userId,
            IEnumerable<Guid> songIds,
            DateTimeOffset? likedAt = null)
        {
            await using var database = new MusicDbContext(options);
            var now = likedAt ?? DateTimeOffset.UtcNow;
            foreach (var songId in songIds)
            {
                database.LikedSongs.Add(new LikedSong
                {
                    UserId = userId,
                    SongId = songId,
                    LikedAt = now,
                });
            }

            await database.SaveChangesAsync();
        }

        public async Task UnlikeAsync(Guid userId, Guid songId)
        {
            await using var database = new MusicDbContext(options);
            var like = await database.LikedSongs.SingleOrDefaultAsync(row =>
                row.UserId == userId && row.SongId == songId);
            if (like is not null)
            {
                database.LikedSongs.Remove(like);
                await database.SaveChangesAsync();
            }
        }

        public async Task<UnifiedSearchResponse> SearchAsync(
            string query,
            int limit = 20,
            Guid? userId = null,
            bool likedOnly = false)
        {
            using var scope = provider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<LibrarySearchService>();
            return await service.SearchAsync(query, limit, userId, likedOnly, CancellationToken.None);
        }

        public ValueTask DisposeAsync()
        {
            provider.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Jesty.Local.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>Configuration whose values can be changed between searches, the
    /// way the admin moves the library folder at runtime.</summary>
    private sealed class MutableConfiguration(Dictionary<string, string?> values) : IConfiguration
    {
        public string? this[string key]
        {
            get => values.GetValueOrDefault(key);
            set => values[key] = value;
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => NullChangeToken.Singleton;

        public IConfigurationSection GetSection(string key) => new EmptySection(key, this[key]);

        private sealed class EmptySection(string key, string? value) : IConfigurationSection
        {
            public string? this[string name]
            {
                get => null;
                set { }
            }

            public string Key { get; } = key;
            public string Path { get; } = key;
            public string? Value { get; set; } = value;
            public IEnumerable<IConfigurationSection> GetChildren() => [];
            public IChangeToken GetReloadToken() => NullChangeToken.Singleton;
            public IConfigurationSection GetSection(string child) => new EmptySection(child, null);
        }
    }

    private sealed class UnusedHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("Search must not call out to Deezer.");
    }
}
