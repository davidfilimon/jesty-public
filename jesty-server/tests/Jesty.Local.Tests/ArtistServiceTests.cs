using System.Net;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class ArtistServiceTests
{
    [Fact]
    public async Task ReturnsThePhotoAndTheDiscographyThenCachesIt()
    {
        using var handler = new DeezerHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.deezer.com") };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Artists:RequestDelayMilliseconds"] = "0"
            })
            .Build();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new ArtistService(
            new StubFactory(http),
            configuration,
            cache,
            NullLogger<ArtistService>.Instance);

        var profile = await service.GetAsync("Deftones");

        Assert.NotNull(profile);
        Assert.Equal("Deftones", profile!.Name);
        Assert.Equal("https://cdn-images.dzcdn.net/artist.jpg", profile.PictureUrl);
        Assert.Equal(1234, profile.Fans);
        Assert.Equal(2, profile.Albums.Count);
        // Newest first, and the duplicate of the same release is dropped.
        Assert.Equal("B-Sides", profile.Albums[0].Title);
        Assert.Equal("single", profile.Albums[0].RecordType);
        Assert.Equal("Ohms", profile.Albums[1].Title);
        // The earlier of the two Deezer dates is kept for the single tile.
        Assert.Equal(new DateOnly(2020, 9, 24), profile.Albums[1].ReleaseDate);

        var calls = handler.Paths.Count;
        var again = await service.GetAsync("Deftones");
        Assert.Equal(profile.Name, again!.Name);
        Assert.Equal(calls, handler.Paths.Count);
    }

    [Fact]
    public async Task ReturnsJustThePhotoForSearchSuggestionsAndCachesIt()
    {
        using var handler = new DeezerHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.deezer.com") };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Artists:RequestDelayMilliseconds"] = "0"
            })
            .Build();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new ArtistService(
            new StubFactory(http),
            configuration,
            cache,
            NullLogger<ArtistService>.Instance);

        var picture = await service.GetPictureAsync("Deftones");

        Assert.Equal("https://cdn-images.dzcdn.net/artist.jpg", picture);
        var calls = handler.Paths.Count;
        Assert.Equal(picture, await service.GetPictureAsync("Deftones"));
        Assert.Equal(calls, handler.Paths.Count);
    }

    [Fact]
    public async Task CancelledPhotoLookupIsNotCachedAsMissing()
    {
        using var handler = new DeezerHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.deezer.com") };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Artists:RequestDelayMilliseconds"] = "50"
            })
            .Build();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new ArtistService(
            new StubFactory(http),
            configuration,
            cache,
            NullLogger<ArtistService>.Instance);

        using var expired = new CancellationTokenSource();
        expired.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetPictureAsync("Deftones", expired.Token));

        Assert.Equal(
            "https://cdn-images.dzcdn.net/artist.jpg",
            await service.GetPictureAsync("Deftones"));
    }

    [Fact]
    public async Task ReturnsNullWhenDeezerKnowsNoSuchArtist()
    {
        using var handler = new DeezerHandler { ArtistFound = false };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.deezer.com") };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Artists:RequestDelayMilliseconds"] = "0"
            })
            .Build();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new ArtistService(
            new StubFactory(http),
            configuration,
            cache,
            NullLogger<ArtistService>.Instance);

        Assert.Null(await service.GetAsync("Nobody At All"));
        // A name Deezer could not resolve is remembered, so it is not asked again
        // until the failure window passes.
        var calls = handler.Paths.Count;
        Assert.Null(await service.GetAsync("Nobody At All"));
        Assert.Equal(calls, handler.Paths.Count);
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class DeezerHandler : HttpMessageHandler
    {
        public bool ArtistFound { get; init; } = true;

        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (path == "/search/artist")
            {
                var body = ArtistFound
                    ? """
                        {"data":[{"id":42,"name":"Deftones","picture_xl":"https://cdn-images.dzcdn.net/artist.jpg"}]}
                        """
                    : """{"data":[]}""";
                return Task.FromResult(Json(body));
            }

            if (path == "/artist/42")
            {
                return Task.FromResult(Json(
                    """
                    {"id":42,"name":"Deftones","link":"https://www.deezer.com/artist/42","nb_fan":1234,"picture_xl":"https://cdn-images.dzcdn.net/artist.jpg"}
                    """));
            }

            if (path == "/artist/42/albums")
            {
                return Task.FromResult(Json(
                    """
                    {"data":[
                      {"title":"Ohms","release_date":"2020-09-25","record_type":"album","cover_big":"https://cdn-images.dzcdn.net/ohms.jpg","link":"https://deezer.com/album/1"},
                      {"title":"Ohms","release_date":"2020-09-24","record_type":"album","cover_big":"https://cdn-images.dzcdn.net/ohms.jpg","link":"https://deezer.com/album/2"},
                      {"title":"B-Sides","release_date":"2021-01-01","record_type":"single","cover_medium":"https://cdn-images.dzcdn.net/bsides.jpg"}
                    ]}
                    """));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
    }
}
