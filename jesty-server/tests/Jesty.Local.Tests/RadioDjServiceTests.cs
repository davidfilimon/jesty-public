using System.Net;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jesty.Local.Tests;

public sealed class RadioDjServiceTests
{
    [Fact]
    public void StatusReportsConfigurationFlagsAndStationName()
    {
        var unconfigured = CreateService(new Dictionary<string, string?>());
        var statusOff = unconfigured.GetStatus();
        Assert.True(statusOff.Enabled);
        Assert.False(statusOff.TtsConfigured);
        Assert.False(statusOff.LlmConfigured);
        Assert.Equal("Jesty FM", statusOff.StationName);

        var configured = CreateService(new Dictionary<string, string?>
        {
            ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
            ["RadioDj:LlmUrl"] = "http://ollama:11434",
            ["RadioDj:StationName"] = "Pulse FM"
        });
        var statusOn = configured.GetStatus();
        Assert.True(statusOn.TtsConfigured);
        Assert.True(statusOn.LlmConfigured);
        Assert.Equal("Pulse FM", statusOn.StationName);
    }

    [Fact]
    public async Task ReturnsSilentEmptyIntroWhenNoTtsBackendConfigured()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var mjSong = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Billie Jean",
            Artist = "Michael Jackson",
            Album = "Thriller",
            Genre = "Pop",
            Year = 1982,
            FilePath = "/music/Thriller/Billie Jean.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(mjSong);
        await database.SaveChangesAsync();

        var service = CreateService(new Dictionary<string, string?>());
        var response = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(mjSong.Id, null, null, 21),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.False(response.HasAudio);
        Assert.Null(response.ClipId);
    }

    [Fact]
    public async Task CallsLlmAndLocalTtsWithDefaultVoiceAndScopesClipsToOwner()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "SICKO MODE (feat. Drake)",
            Artist = "Travis Scott, Drake",
            Album = "ASTROWORLD",
            Genre = "Hip-Hop",
            Year = 2018,
            FilePath = "/music/ASTROWORLD/SICKO MODE.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        string? capturedTtsVoice = null;
        string? capturedTtsModel = null;
        string? capturedTtsInput = null;
        var wavBytes = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00 };

        var handler = new StubHttpMessageHandler(async request =>
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
            if (request.RequestUri!.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal))
            {
                var llmPayload = JsonSerializer.Serialize(new
                {
                    choices = new[]
                    {
                        new
                        {
                            message = new
                            {
                                content = "<think>draft</think> \"[chuckles] Turn those speakers all the way up — Travis Scott is up next with SICKO MODE!\""
                            }
                        }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(llmPayload, Encoding.UTF8, "application/json")
                };
            }

            if (request.RequestUri.AbsolutePath.EndsWith("/audio/speech", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(body);
                capturedTtsModel = doc.RootElement.GetProperty("model").GetString();
                capturedTtsVoice = doc.RootElement.GetProperty("voice").GetString();
                capturedTtsInput = doc.RootElement.GetProperty("input").GetString();
                var content = new ByteArrayContent(wavBytes);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:LlmUrl"] = "http://ollama:11434",
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:TtsModel"] = "chatterbox-turbo",
                ["RadioDj:TtsVoice"] = "jesty-dj.wav"
            },
            handler);

        var response = await service.GenerateIntroAsync(
            ownerId,
            new RadioDjIntroRequest(song.Id, null, null, 23),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.True(response.UsedLlm);
        Assert.True(response.HasAudio);
        Assert.NotNull(response.ClipId);
        Assert.Equal($"/api/radio-dj/clips/{response.ClipId}", response.AudioUrl);
        Assert.Equal("Turn those speakers all the way up — Travis Scott is up next with SICKO MODE!", response.Script);
        Assert.Equal("chatterbox-turbo", capturedTtsModel);
        Assert.Equal("jesty-dj.wav", capturedTtsVoice);
        Assert.Equal(response.Script, capturedTtsInput);

        Assert.True(service.TryGetClip(ownerId, response.ClipId!.Value, out var fetchedBytes, out var contentType));
        Assert.Equal(wavBytes, fetchedBytes);
        Assert.Equal("audio/wav", contentType);
        Assert.False(service.TryGetClip(otherUserId, response.ClipId.Value, out _, out _));
    }

    [Fact]
    public async Task FallsBackToTemplateWhenLlmFailsAndStillSynthesizesLocalVoice()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var wavBytes = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x00, 0x00 };

        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            }
            var content = new ByteArrayContent(wavBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:LlmUrl"] = "http://ollama:11434",
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004"
            },
            handler);

        var preview = await service.GeneratePreviewAsync(
            userId,
            new RadioDjPreviewRequest(null, 20),
            database,
            CancellationToken.None);

        Assert.False(preview.UsedLlm);
        Assert.True(preview.HasAudio);
        Assert.NotEmpty(preview.Script);
    }

    private static RadioDjService CreateService(
        IDictionary<string, string?> values,
        HttpMessageHandler? handler = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var factory = new StubHttpClientFactory(handler ?? new StubHttpMessageHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));
        return new RadioDjService(config, factory, NullLogger<RadioDjService>.Instance);
    }

    private static MusicDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase($"radio-dj-{Guid.NewGuid()}")
            .Options;
        return new MusicDbContext(options);
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => responder(request);
    }
}
