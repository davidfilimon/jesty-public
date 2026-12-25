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
    public void StatusReportsFourVoicesAndConfigurationFlags()
    {
        var unconfigured = CreateService(new Dictionary<string, string?>());
        var statusOff = unconfigured.GetStatus();
        Assert.False(statusOff.TtsConfigured);
        Assert.False(statusOff.LlmConfigured);
        Assert.Equal("Jesty FM", statusOff.StationName);
        Assert.Equal(4, statusOff.Voices.Count);
        Assert.Equal(["classic", "street", "midnight", "chaotic"], statusOff.Voices.Select(v => v.Id));

        var configured = CreateService(new Dictionary<string, string?>
        {
            ["RadioDj:TtsUrl"] = "http://kokoro:8880",
            ["RadioDj:LlmUrl"] = "http://ollama:11434",
            ["RadioDj:StationName"] = "Vice FM"
        });
        var statusOn = configured.GetStatus();
        Assert.True(statusOn.TtsConfigured);
        Assert.True(statusOn.LlmConfigured);
        Assert.Equal("Vice FM", statusOn.StationName);
    }

    [Fact]
    public async Task GeneratesEraAwareTemplateIntroWithoutExternalBackends()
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
            new RadioDjIntroRequest(mjSong.Id, null, "classic", 21),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.False(response.UsedLlm);
        Assert.False(response.HasAudio);
        Assert.Null(response.ClipId);
        Assert.Equal("classic", response.Voice);
        Assert.Contains("Michael Jackson", response.Script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CallsLlmAndTtsSanitizesOutputAndScopesClipsToOwner()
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
        string? capturedTtsInput = null;
        var mp3Bytes = new byte[] { 0x49, 0x44, 0x33, 0x03, 0x00, 0x00 };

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
                                content = "<think>draft</think> \"[chuckles] Keep the windows down — Travis Scott is up next with SICKO MODE!\""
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
                capturedTtsVoice = doc.RootElement.GetProperty("voice").GetString();
                capturedTtsInput = doc.RootElement.GetProperty("input").GetString();
                var content = new ByteArrayContent(mp3Bytes);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/mpeg");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:LlmUrl"] = "http://ollama:11434",
                ["RadioDj:TtsUrl"] = "http://kokoro:8880"
            },
            handler);

        var response = await service.GenerateIntroAsync(
            ownerId,
            new RadioDjIntroRequest(song.Id, null, "street", 23),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.True(response.UsedLlm);
        Assert.True(response.HasAudio);
        Assert.NotNull(response.ClipId);
        Assert.Equal($"/api/radio-dj/clips/{response.ClipId}", response.AudioUrl);
        Assert.Equal("Keep the windows down — Travis Scott is up next with SICKO MODE!", response.Script);
        Assert.Equal("af_heart", capturedTtsVoice);
        Assert.Equal(response.Script, capturedTtsInput);

        // Owner can fetch the clip; another user cannot.
        Assert.True(service.TryGetClip(ownerId, response.ClipId!.Value, out var fetchedBytes, out var contentType));
        Assert.Equal(mp3Bytes, fetchedBytes);
        Assert.Equal("audio/mpeg", contentType);
        Assert.False(service.TryGetClip(otherUserId, response.ClipId.Value, out _, out _));
    }

    [Fact]
    public async Task FallsBackToTemplateWhenLlmFailsAndSupportsEmptyLibraryPreview()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();

        var handler = new StubHttpMessageHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:LlmUrl"] = "http://ollama:11434"
            },
            handler);

        var preview = await service.GeneratePreviewAsync(
            userId,
            new RadioDjPreviewRequest("chaotic", 2),
            database,
            CancellationToken.None);

        Assert.False(preview.UsedLlm);
        Assert.False(preview.HasAudio);
        Assert.Equal("chaotic", preview.Voice);
        Assert.NotEmpty(preview.Script);
    }

    [Fact]
    public async Task SynthesizesGeminiPcmToWavAndSilentlyPausesOnQuotaLimit()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Billie Jean",
            Artist = "Michael Jackson",
            Album = "Thriller",
            Year = 1982,
            FilePath = "/music/Thriller/Billie Jean.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        var callCount = 0;
        string? capturedApiKey = null;
        string? capturedVoice = null;
        var pcmBytes = new byte[480];

        var handler = new StubHttpMessageHandler(async request =>
        {
            callCount++;
            if (request.Headers.TryGetValues("x-goog-api-key", out var keys))
            {
                capturedApiKey = keys.FirstOrDefault();
            }

            if (callCount == 1)
            {
                var body = await request.Content!.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                capturedVoice = doc.RootElement
                    .GetProperty("generationConfig")
                    .GetProperty("speechConfig")
                    .GetProperty("voiceConfig")
                    .GetProperty("prebuiltVoiceConfig")
                    .GetProperty("voiceName")
                    .GetString();

                var payload = JsonSerializer.Serialize(new
                {
                    candidates = new[]
                    {
                        new
                        {
                            content = new
                            {
                                parts = new[]
                                {
                                    new
                                    {
                                        inlineData = new
                                        {
                                            mimeType = "audio/L16;codec=pcm;rate=24000",
                                            data = Convert.ToBase64String(pcmBytes)
                                        }
                                    }
                                }
                            }
                        }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = new StringContent("{\"error\":{\"status\":\"RESOURCE_EXHAUSTED\",\"message\":\"PerDay quota exceeded\"}}", Encoding.UTF8, "application/json")
            };
        });

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:GeminiApiKey"] = "test-gemini-key"
            },
            handler);

        var status = service.GetStatus();
        Assert.Equal("gemini", status.Provider);
        Assert.True(status.TtsConfigured);

        var first = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, "classic", 20),
            database,
            CancellationToken.None);

        Assert.NotNull(first);
        Assert.True(first.HasAudio);
        Assert.Equal("test-gemini-key", capturedApiKey);
        Assert.Equal("Aoede", capturedVoice);
        Assert.True(service.TryGetClip(userId, first.ClipId!.Value, out var wavBytes, out var contentType));
        Assert.Equal("audio/wav", contentType);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wavBytes, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wavBytes, 8, 4));
        Assert.Equal(44 + pcmBytes.Length, wavBytes.Length);

        // Second call hits 429 and returns HasAudio = false silently.
        var second = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, "classic", 20),
            database,
            CancellationToken.None);
        Assert.NotNull(second);
        Assert.False(second.HasAudio);
        Assert.Equal(2, callCount);

        // Third call during cooldown skips hitting Gemini altogether.
        var third = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, "classic", 20),
            database,
            CancellationToken.None);
        Assert.NotNull(third);
        Assert.False(third.HasAudio);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task PersonalKeyOverridesServerKeyAndIsolatesQuotaPerUser()
    {
        await using var database = CreateDatabase();
        var userA = new UserAccount { Id = Guid.NewGuid(), Username = "alice", PasswordHash = "x", CreatedAt = DateTimeOffset.UtcNow };
        var userB = new UserAccount { Id = Guid.NewGuid(), Username = "bob", PasswordHash = "x", CreatedAt = DateTimeOffset.UtcNow };
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Blinding Lights",
            Artist = "The Weeknd",
            Album = "After Hours",
            Year = 2020,
            FilePath = "/music/After Hours/Blinding Lights.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Users.AddRange(userA, userB);
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        var pcmBytes = new byte[240];
        var okPayload = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[]
                        {
                            new { inlineData = new { mimeType = "audio/L16;codec=pcm;rate=24000", data = Convert.ToBase64String(pcmBytes) } }
                        }
                    }
                }
            }
        });

        var handler = new StubHttpMessageHandler(request =>
        {
            var key = request.Headers.TryGetValues("x-goog-api-key", out var values) ? values.FirstOrDefault() : null;
            if (key == "alice-exhausted-key")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"PerDay quota exceeded\"}}", Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(okPayload, Encoding.UTF8, "application/json")
            });
        });

        var service = CreateService(new Dictionary<string, string?>(), handler);

        var statusBefore = await service.GetStatusForUserAsync(userA.Id, database, CancellationToken.None);
        Assert.False(statusBefore.TtsConfigured);
        Assert.False(statusBefore.PersonalKeyConfigured);

        var statusAlice = await service.UpdatePersonalKeyAsync(userA.Id, "alice-exhausted-key", database, CancellationToken.None);
        var statusBob = await service.UpdatePersonalKeyAsync(userB.Id, "bob-good-key", database, CancellationToken.None);
        Assert.True(statusAlice!.PersonalKeyConfigured);
        Assert.True(statusBob!.PersonalKeyConfigured);

        // Alice hits 429 and pauses silently; Bob keeps working with his own key.
        var aliceIntro = await service.GenerateIntroAsync(userA.Id, new RadioDjIntroRequest(song.Id, null, "classic", 18), database, CancellationToken.None);
        var bobIntro = await service.GenerateIntroAsync(userB.Id, new RadioDjIntroRequest(song.Id, null, "classic", 18), database, CancellationToken.None);
        Assert.False(aliceIntro!.HasAudio);
        Assert.True(bobIntro!.HasAudio);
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
