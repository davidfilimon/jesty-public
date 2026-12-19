using System.Net;
using System.Text.Json;
using System.Web;
using Jesty.Music.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class ArtistOriginLookupServiceTests
{
    [Fact]
    public async Task ResolvesRomanianArtistsFromWikidata()
    {
        var handler = new WikidataHandler();
        var service = CreateService(handler);

        Assert.Equal("RO", await service.LookupCountryAsync("Smiley"));
        Assert.Equal("RO", await service.LookupCountryAsync("Inna"));
        Assert.Equal("RO", await service.LookupCountryAsync("Puya, Kapushon"));
    }

    [Fact]
    public async Task ResolvesANonRomanianArtistSoTheStationCanStayInScene()
    {
        var handler = new WikidataHandler();
        var service = CreateService(handler);

        Assert.Equal("US", await service.LookupCountryAsync("Alice in Chains"));
        Assert.Equal("GB", await service.LookupCountryAsync("Calvin Harris"));
    }

    [Fact]
    public async Task CachesAnswersAndDoesNotAskTwiceForTheSameArtist()
    {
        var handler = new WikidataHandler();
        var service = CreateService(handler);

        Assert.Equal("RO", await service.LookupCountryAsync("Smiley"));
        Assert.Equal("RO", await service.LookupCountryAsync("Smiley"));

        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task UnknownArtistsReturnNull()
    {
        var handler = new WikidataHandler();
        var service = CreateService(handler);

        Assert.Null(await service.LookupCountryAsync("No Such Band Anywhere"));
    }

    private static ArtistOriginLookupService CreateService(HttpMessageHandler handler)
    {
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://www.wikidata.org")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Origins:DelayMilliseconds"] = "0"
            })
            .Build();
        return new ArtistOriginLookupService(
            new StubFactory(http),
            configuration,
            NullLogger<ArtistOriginLookupService>.Instance);
    }

    private sealed class StubFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class WikidataHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests++;
            var search = HttpUtility.ParseQueryString(request.RequestUri!.Query)
                .Get("search") ?? string.Empty;
            object[] items = search switch
            {
                "Smiley" =>
                [
                    new { label = "Smiley", description = "Romanian musician" }
                ],
                "Inna" =>
                [
                    new { label = "Inna", description = "Romanian singer and songwriter" }
                ],
                "Puya" =>
                [
                    new { label = "Puya", description = "Romanian rapper" }
                ],
                "Alice in Chains" =>
                [
                    new { label = "Alice in Chains", description = "American rock band" }
                ],
                "Calvin Harris" =>
                [
                    new { label = "Calvin Harris", description = "Scottish DJ and record producer" }
                ],
                _ => []
            };
            var json = JsonSerializer.Serialize(new { search = items });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }
}
