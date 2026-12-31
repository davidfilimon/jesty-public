using System.Net;
using System.Text;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jesty.Local.Tests;

/// <summary>
/// The release notifier: which artists are checked, what reaches the bell, and the
/// one push per new album.
/// </summary>
public sealed class ReleaseNotificationServiceTests
{
    [Fact]
    public async Task ReleasesAreDiscoveredForTheArtistsAListenerPlays()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "No Surprises", "Radiohead");
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = song.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var handler = new DeezerHandler(AlbumResponse("Radiohead"));
        var service = CreateService(database, handler, new RecordingPushSender());

        await service.RefreshAsync();
        var releases = await service.GetForUserAsync(userId);

        var recent = Assert.Single(releases, release => release.Album == "A Moon Shaped Pool");
        Assert.Equal("Radiohead", recent.Artist);
        Assert.Equal("album", recent.RecordType);
        Assert.Equal(ReleaseDate(daysAgo: 3), recent.ReleaseDate);
        Assert.NotNull(recent.CoverUrl);
        // Singles are not albums, and an album from years ago is not news.
        Assert.DoesNotContain(releases, release => release.RecordType == "single");
        Assert.DoesNotContain(releases, release => release.Album == "Pablo Honey");
    }

    [Fact]
    public async Task ArtistsAreTakenFromLikesTooNotOnlyTheLibrary()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "Apocalypse", "Cigarettes After Sex");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = song.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-2)
        });
        await database.SaveChangesAsync();

        var handler = new DeezerHandler(AlbumResponse("Cigarettes After Sex"));
        var service = CreateService(database, handler, new RecordingPushSender());

        await service.RefreshAsync();
        var releases = await service.GetForUserAsync(userId);

        Assert.Contains(releases, release => release.Artist == "Cigarettes After Sex");
    }

    [Fact]
    public async Task TheRefreshCachesEachArtistSoTheNextRunDoesNotAskAgain()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "No Surprises", "Radiohead");
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = song.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var handler = new DeezerHandler(AlbumResponse("Radiohead"));
        var service = CreateService(database, handler, new RecordingPushSender());

        await service.RefreshAsync();
        var first = handler.Requests;
        await service.RefreshAsync();

        Assert.Equal(2, first); // the artist search and its albums
        Assert.Equal(first, handler.Requests);
    }

    [Fact]
    public async Task ANewAlbumIsPushedOnceAndThenTheBadgeStillShowsIt()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "No Surprises", "Radiohead");
        var other = AddSong(database, "Odd One", "Nobody");
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = song.Id,
                PlayedAt = DateTimeOffset.UtcNow.AddDays(-1)
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = Guid.NewGuid(),
                SongId = other.Id,
                PlayedAt = DateTimeOffset.UtcNow.AddDays(-1)
            });
        database.PushDevices.Add(new PushDevice
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Token = "device-token",
            Platform = "ios",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        var handler = new DeezerHandler(AlbumResponse("Radiohead"));
        var push = new RecordingPushSender();
        var service = CreateService(database, handler, push);

        await service.RefreshAsync();

        var sent = Assert.Single(push.Sent);
        Assert.Equal("device-token", sent.Token);
        Assert.Contains("A Moon Shaped Pool", sent.Body);

        // The next daily check has nothing new to say.
        await service.RefreshAsync();
        Assert.Single(push.Sent);

        // It stays in the bell regardless.
        var releases = await service.GetForUserAsync(userId);
        Assert.Contains(releases, release => release.Album == "A Moon Shaped Pool");
    }

    [Fact]
    public async Task ADeadTokenIsRemovedAfterAppleRejectsIt()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "No Surprises", "Radiohead");
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = song.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        database.PushDevices.Add(new PushDevice
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Token = "dead-token",
            Platform = "ios",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        var push = new RecordingPushSender { Result = PushSendResult.InvalidToken };
        var service = CreateService(database, new DeezerHandler(AlbumResponse("Radiohead")), push);

        await service.RefreshAsync();

        Assert.Empty(database.PushDevices);
    }

    [Fact]
    public async Task DisabledReleasesNeverReachTheNetwork()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();

        var handler = new DeezerHandler(AlbumResponse("Radiohead"));
        var service = CreateService(
            database,
            handler,
            new RecordingPushSender(),
            new Dictionary<string, string?> { ["Releases:Enabled"] = "false" });

        await service.RefreshAsync();
        var releases = await service.GetForUserAsync(userId);

        Assert.Empty(releases);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public void CacheDurationOutlivesTheRefreshInterval()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Releases:CacheHours"] = "12",
                ["Releases:RefreshHours"] = "24"
            })
            .Build();

        Assert.Equal(
            TimeSpan.FromHours(26),
            ReleaseNotificationService.CacheDuration(configuration));
    }

    [Fact]
    public async Task PlaceholderArtistsAreNotLookedUp()
    {
        await using var database = CreateDatabase();
        var song = AddSong(database, "Hidden", "Unknown Artist");
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            SongId = song.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var handler = new DeezerHandler(AlbumResponse("Unknown Artist"));
        var service = CreateService(database, handler, new RecordingPushSender());

        await service.RefreshAsync();

        Assert.Equal(0, handler.Requests);
    }

    private static ReleaseNotificationService CreateService(
        MusicDbContext database,
        HttpMessageHandler handler,
        IPushSender push,
        IReadOnlyDictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Releases:Enabled"] = "true",
            ["Releases:RequestDelayMilliseconds"] = "0",
            ["Releases:WindowDays"] = "120",
            ["Releases:MaxArtists"] = "8",
            ["Releases:MaxArtistsTotal"] = "60",
            ["Releases:CacheHours"] = "12"
        };
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                values[key] = value;
            }
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://api.deezer.com") };
        return new ReleaseNotificationService(
            database,
            new StubFactory(client),
            configuration,
            new MemoryCache(new MemoryCacheOptions()),
            push,
            NullLogger<ReleaseNotificationService>.Instance);
    }

    private static string AlbumResponse(string artist)
    {
        var recent = ReleaseDate(daysAgo: 3);
        return $$"""
            {"data":[
              {"title":"A Moon Shaped Pool","release_date":"{{recent:yyyy-MM-dd}}","record_type":"album","cover_big":"https://cdn.example/cover.jpg","link":"https://deezer.com/album/1"},
              {"title":"A Single","release_date":"{{recent:yyyy-MM-dd}}","record_type":"single"},
              {"title":"An EP","release_date":"{{recent:yyyy-MM-dd}}","record_type":"ep"},
              {"title":"Pablo Honey","release_date":"1993-02-22","record_type":"album"},
              {"title":"Broken Date","release_date":"0000-00-00","record_type":"album"}
            ]}
            """;
    }

    private static System.DateOnly ReleaseDate(int daysAgo) =>
        System.DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-daysAgo));

    private static Song AddSong(MusicDbContext database, string title, string artist)
    {
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            FilePath = $"/music/{Guid.NewGuid():N}.mp3",
            Format = "mp3",
            DurationSeconds = 200,
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        database.SaveChanges();
        return song;
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class RecordingPushSender : IPushSender
    {
        public bool IsConfigured { get; set; } = true;
        public PushSendResult Result { get; set; } = PushSendResult.Sent;
        public List<(string Token, string Title, string Body)> Sent { get; } = [];

        public Task<PushSendResult> SendAsync(
            string deviceToken,
            string title,
            string body,
            IReadOnlyDictionary<string, string>? data = null,
            CancellationToken cancellationToken = default)
        {
            Sent.Add((deviceToken, title, body));
            return Task.FromResult(Result);
        }
    }

    private sealed class DeezerHandler(string albumsJson) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests++;
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/search/artist")
            {
                var query = uri.Query.TrimStart('?')
                    .Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => part.Split('=', 2))
                    .FirstOrDefault(parts => parts.Length == 2 && parts[0] == "q");
                var name = Uri.UnescapeDataString(query?[1] ?? string.Empty);
                var body = $$"""{"data":[{"id":42,"name":"{{name}}"}]}""";
                return Task.FromResult(Json(body));
            }

            if (uri.AbsolutePath == "/artist/42/albums")
            {
                return Task.FromResult(Json(albumsJson));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
    }
}
