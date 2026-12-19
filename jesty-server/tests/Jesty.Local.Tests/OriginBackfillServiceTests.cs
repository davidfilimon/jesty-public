using System.Net;
using System.Text;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class OriginBackfillServiceTests
{
    [Fact]
    public async Task FillsMissingCountriesByArtistAndGenreWithoutTouchingExistingOnes()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new MusicDbContext(options);
        var smileyOne = AddSong(database, "Smiley One", "Smiley", "Pop");
        var smileyTwo = AddSong(database, "Smiley Two", "Smiley", "Dance");
        var manele = AddSong(database, "Manele Hit", "Artist Manele", "Manele");
        var existing = AddSong(database, "Known", "US Artist", "Rock", country: "US");
        var noArtist = AddSong(database, "No Artist", null, "Pop");
        await database.SaveChangesAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Origins:DelayMilliseconds"] = "0"
            })
            .Build();
        using var http = new HttpClient(new SmileyHandler())
        {
            BaseAddress = new Uri("https://www.wikidata.org")
        };
        var services = new ServiceCollection();
        services.AddScoped(_ => new MusicDbContext(options));
        using var provider = services.BuildServiceProvider();
        var origins = new ArtistOriginLookupService(
            new SingleClientFactory(http),
            configuration,
            NullLogger<ArtistOriginLookupService>.Instance);
        var service = new OriginBackfillService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            origins,
            configuration,
            NullLogger<OriginBackfillService>.Instance);

        var tagged = await service.RunAsync();

        Assert.Equal(3, tagged);
        database.ChangeTracker.Clear();
        Assert.Equal("RO", (await database.Songs.SingleAsync(song => song.Id == smileyOne.Id)).Country);
        Assert.Equal("RO", (await database.Songs.SingleAsync(song => song.Id == smileyTwo.Id)).Country);
        Assert.Equal("RO", (await database.Songs.SingleAsync(song => song.Id == manele.Id)).Country);
        Assert.Equal("US", (await database.Songs.SingleAsync(song => song.Id == existing.Id)).Country);
        Assert.Null((await database.Songs.SingleAsync(song => song.Id == noArtist.Id)).Country);
    }

    private static Song AddSong(
        MusicDbContext database,
        string title,
        string? artist,
        string genre,
        string? country = null)
    {
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            Genre = genre,
            Country = country,
            FilePath = $"/music/{Guid.NewGuid():N}.mp3",
            Format = "mp3",
            DurationSeconds = 180,
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        return song;
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class SmileyHandler : HttpMessageHandler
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
}
