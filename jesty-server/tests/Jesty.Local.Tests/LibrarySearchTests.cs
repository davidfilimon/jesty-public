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

        private Harness(
            DbContextOptions<MusicDbContext> options,
            ServiceProvider provider)
        {
            this.options = options;
            this.provider = provider;
        }

        public static Task<Harness> CreateAsync(string? root = null)
        {
            var contentRoot = Path.Combine(Path.GetTempPath(), $"jesty-search-root-{Guid.NewGuid():N}");
            Directory.CreateDirectory(contentRoot);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Music:Root"] = root ?? Path.Combine(contentRoot, "music"),
                })
                .Build();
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
            return Task.FromResult(new Harness(options, provider));
        }

        public async Task<Song> AddSongAsync(
            string title,
            string artist,
            string album,
            string folder,
            int? popularity = null,
            string? filePath = null)
        {
            await using var database = new MusicDbContext(options);
            var song = new Song
            {
                Id = Guid.NewGuid(),
                Title = title,
                Artist = artist,
                Album = album,
                Genre = "Pop",
                Format = "mp3",
                FilePath = filePath ?? $"/music/{folder}/{title}.mp3",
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

        public async Task LikeAsync(Guid userId, Guid songId)
        {
            await using var database = new MusicDbContext(options);
            database.LikedSongs.Add(new LikedSong
            {
                UserId = userId,
                SongId = songId,
                LikedAt = DateTimeOffset.UtcNow,
            });
            await database.SaveChangesAsync();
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

    private sealed class UnusedHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("Search must not call out to Deezer.");
    }
}
