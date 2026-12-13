using System.Net;
using System.Text;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class LyricsServiceTests
{
    private static readonly Song Track = new()
    {
        Id = Guid.NewGuid(),
        Title = "Risk",
        Artist = "Deftones",
        Album = "Diamond Eyes",
        DurationSeconds = 210
    };

    [Fact]
    public async Task Returns_synced_lyrics_from_the_exact_match_endpoint()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath == "/api/get"
            ? Json(HttpStatusCode.OK, """
                {"duration":210,"instrumental":false,"plainLyrics":"Risk","syncedLyrics":"[00:12.34] Risk"}
                """)
            : Json(HttpStatusCode.NotFound, "{}"));

        var lyrics = CreateService(handler);

        var result = await lyrics.GetAsync(Track, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("[00:12.34] Risk", result!.SyncedLyrics);
        Assert.Equal("Risk", result.PlainLyrics);
        Assert.False(result.Instrumental);
        Assert.Equal("LRCLIB", result.Source);
        Assert.Contains("artist_name=Deftones", handler.Requests[0]);
        Assert.Contains("duration=210", handler.Requests[0]);
    }

    [Fact]
    public async Task Falls_back_to_search_and_prefers_synced_lyrics_near_the_track_duration()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/get" => Json(HttpStatusCode.NotFound, "{}"),
            _ => Json(HttpStatusCode.OK, """
                [
                  {"duration":300,"syncedLyrics":"[00:01.00] wrong","plainLyrics":"wrong"},
                  {"duration":211,"syncedLyrics":"[00:01.00] right","plainLyrics":"right"}
                ]
                """)
        });

        var lyrics = CreateService(handler);

        var result = await lyrics.GetAsync(Track, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("[00:01.00] right", result!.SyncedLyrics);
        Assert.Contains(handler.Requests, request => request.StartsWith("/api/search?track_name=Risk"));
    }

    [Fact]
    public async Task Returns_plain_lyrics_when_nothing_synced_exists()
    {
        var handler = new StubHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/api/get" => Json(HttpStatusCode.NotFound, "{}"),
            _ => Json(HttpStatusCode.OK, """
                [{"duration":209,"plainLyrics":"Just words","syncedLyrics":null}]
                """)
        });

        var lyrics = CreateService(handler);

        var result = await lyrics.GetAsync(Track, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Null(result!.SyncedLyrics);
        Assert.Equal("Just words", result.PlainLyrics);
    }

    [Fact]
    public async Task Returns_null_when_lrclib_has_no_lyrics()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.NotFound, "{}"));
        var lyrics = CreateService(handler);

        Assert.Null(await lyrics.GetAsync(Track, CancellationToken.None));
    }

    [Fact]
    public async Task Caches_lookups_per_song()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, """
            {"duration":210,"instrumental":false,"plainLyrics":"Risk","syncedLyrics":"[00:12.34] Risk"}
            """));
        var lyrics = CreateService(handler);

        await lyrics.GetAsync(Track, CancellationToken.None);
        await lyrics.GetAsync(Track, CancellationToken.None);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Skips_lookup_when_artist_is_missing()
    {
        var handler = new StubHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var lyrics = CreateService(handler);

        var result = await lyrics.GetAsync(
            new Song { Id = Guid.NewGuid(), Title = "Unknown", Artist = null },
            CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("21 Savage - \"No Debate\" / \"Big Sean\"", "21 Savage", "No Debate")]
    [InlineData("Song (feat. Other Artist)", "Artist", "Song")]
    [InlineData("Artist - Song", "Artist", "Song")]
    [InlineData("Song [Official Audio]", "Artist", "Song")]
    [InlineData("Song ft. Someone", "Artist", "Song")]
    public void TitleCandidatesStripsImportNoise(string title, string artist, string expected)
    {
        var candidates = LyricsService.TitleCandidates(title, artist);

        Assert.Contains(expected, candidates, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void TitleCandidatesKeepsTheRawTitleFirst()
    {
        var candidates = LyricsService.TitleCandidates("Artist - Song", "Artist");

        Assert.Equal("Artist - Song", candidates[0]);
        Assert.Equal("Song", candidates[^1]);
    }

    [Fact]
    public void TitleCandidatesReturnsNothingForAnEmptyTitle()
    {
        Assert.Empty(LyricsService.TitleCandidates(null, "Artist"));
        Assert.Empty(LyricsService.TitleCandidates("  ", "Artist"));
    }

    private static LyricsService CreateService(StubHandler handler)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://lrclib.net")
        };
        return new LyricsService(
            client,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<LyricsService>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            Requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(respond(request));
        }
    }
}
