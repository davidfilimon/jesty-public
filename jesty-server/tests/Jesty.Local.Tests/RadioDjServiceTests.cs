using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    public async Task StatusReportsConfigurationFlagsAndStationName()
    {
        var unconfigured = CreateService(new Dictionary<string, string?>());
        var statusOff = await unconfigured.GetStatusAsync();
        Assert.True(statusOff.Enabled);
        Assert.False(statusOff.TtsConfigured);
        Assert.False(statusOff.LlmConfigured);
        Assert.False(statusOff.TtsReachable);
        Assert.False(statusOff.LlmReachable);
        Assert.False(statusOff.Ready);
        Assert.Equal("Jesty FM", statusOff.StationName);

        var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/health")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
            if (path == "/api/tags")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"models\":[{\"name\":\"llama3.2:3b\"}]}",
                        Encoding.UTF8,
                        "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var configured = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:LlmUrl"] = "http://ollama:11434",
                ["RadioDj:StationName"] = "Pulse FM"
            },
            handler);
        var statusOn = await configured.GetStatusAsync();
        Assert.True(statusOn.TtsConfigured);
        Assert.True(statusOn.LlmConfigured);
        Assert.True(statusOn.TtsReachable);
        Assert.True(statusOn.LlmReachable);
        Assert.True(statusOn.Ready);
        Assert.Equal("Pulse FM", statusOn.StationName);
    }

    [Fact]
    public async Task StatusProbeRequiresConfiguredLlmModelToBePresent()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/health")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
            if (path == "/api/tags")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"models\":[{\"name\":\"some-other-model:latest\"}]}",
                        Encoding.UTF8,
                        "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:LlmUrl"] = "http://ollama:11434",
                ["RadioDj:LlmModel"] = "llama3.2:3b"
            },
            handler);

        var status = await service.GetStatusAsync();

        Assert.True(status.TtsReachable);
        Assert.True(status.Ready);
        Assert.True(status.LlmConfigured);
        Assert.False(status.LlmReachable);
    }

    [Fact]
    public async Task StatusProbeFallsBackToDevnenModelInfoWithGetOnly()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var path = request.RequestUri!.AbsolutePath;
            var ok = path == "/api/model-info";
            return Task.FromResult(new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.NotFound));
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://homeserver:8004/v1",
            },
            handler);

        var status = await service.GetStatusAsync();

        Assert.True(status.TtsConfigured);
        Assert.True(status.TtsReachable);
        Assert.False(status.LlmConfigured);
        Assert.False(status.LlmReachable);
        Assert.True(status.Ready);
    }

    [Fact]
    public async Task StatusProbeCachesResultAndRefreshBypassesCache()
    {
        var calls = 0;
        var handler = new StubHttpMessageHandler(request =>
        {
            calls += 1;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
            },
            handler);

        var first = await service.GetStatusAsync();
        Assert.True(first.TtsConfigured);
        Assert.False(first.TtsReachable);
        Assert.False(first.Ready);
        var callsAfterFirst = calls;
        Assert.Equal(3, callsAfterFirst);

        var cached = await service.GetStatusAsync();
        Assert.False(cached.TtsReachable);
        Assert.Equal(callsAfterFirst, calls);

        await service.GetStatusAsync(forceRefresh: true);
        Assert.True(calls > callsAfterFirst);
    }

    [Fact]
    public async Task DisabledRadioDjIsNotReadyEvenWhenVoiceIsReachable()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"jesty-radio-dj-{Guid.NewGuid():N}");
        var setupPath = Path.Combine(directory, "setup.json");
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Setup:FilePath"] = setupPath,
                    ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                })
                .Build();
            var setup = new SetupService(config, NullLogger<SetupService>.Instance);
            var service = new RadioDjService(
                config,
                new StubHttpClientFactory(new StubHttpMessageHandler(request =>
                {
                    var path = request.RequestUri!.AbsolutePath;
                    return Task.FromResult(new HttpResponseMessage(
                        path == "/health" ? HttpStatusCode.OK : HttpStatusCode.NotFound));
                })),
                NullLogger<RadioDjService>.Instance,
                setup);
            service.UpdateAdminSettings(new AdminRadioDjSettingsUpdate(false, null, null, null));

            var status = await service.GetStatusAsync();

            Assert.False(status.Enabled);
            Assert.True(status.TtsReachable);
            Assert.False(status.Ready);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void TtsInputKeepsLowercaseAmAndHandlesDollarNames()
    {
        Assert.Equal("I am loving this track", RadioDjService.PrepareTtsInput("I am loving this track"));
        Assert.Equal("ay emm radio", RadioDjService.PrepareTtsInput("AM radio"));
        Assert.Equal(
            "Ay sap Rocky and Kesha spent 100 dollars on Sign albums",
            RadioDjService.PrepareTtsInput("A$AP Rocky and Ke$ha spent $100 on $ign albums"));
    }

    [Fact]
    public void TtsInputPronouncesStylisedArtistsAndKeepsSpeechTags()
    {
        Assert.Equal(
            "Bee You Gee Mafia, Jay peg Mafia and Ay sap Rocky",
            RadioDjService.PrepareTtsInput("B.U.G. Mafia, JPEGMAFIA and A$AP Rocky"));
        Assert.Equal(
            "[chuckle] Turn those speakers up",
            RadioDjService.PrepareTtsInput("[chuckle] Turn those speakers up"));
    }

    [Fact]
    public void SanitizeScriptKeepsAtMostOneNativeSpeechTag()
    {
        Assert.Equal(
            "Oh wait, this is wild!",
            RadioDjService.SanitizeScript("[chuckles] Oh wait, this is wild!"));
        Assert.Equal(
            "[chuckle] Oh wait, this is wild!",
            RadioDjService.SanitizeScript("[chuckles] [chuckle] Oh wait, this is wild!"));
        Assert.Equal(
            "[gasp] One two three",
            RadioDjService.SanitizeScript("[gasp] One two [laugh] three"));
    }

    [Fact]
    public void TtsInputReadsSlangTitlesAndStylisedNames()
    {
        Assert.Equal(
            "In duh Club by Juice World",
            RadioDjService.PrepareTtsInput("In Da Club by Juice WRLD"));
        Assert.Equal(
            "The Weekend, Sizza, Pink and Playboy",
            RadioDjService.PrepareTtsInput("The Weeknd, SZA, P!nk and Playboi"));
        Assert.Equal(
            "in sync and in sync, not unsync or insync",
            RadioDjService.PrepareTtsInput("*NSYNC and NSYNC, not unsync or insync"));
        // Similar-looking names must not be rewritten.
        Assert.Equal(
            "Da Vinci and DaBaby",
            RadioDjService.PrepareTtsInput("Da Vinci and DaBaby"));
    }

    [Fact]
    public void TtsInputExpandsCommonAbbreviations()
    {
        Assert.Equal(
            "Juice World, also known as The Weekend, et cetera on em tee vee in the you ess ay",
            RadioDjService.PrepareTtsInput("Juice WRLD, AKA The Weeknd, etc. on MTV in the USA"));
        Assert.Equal(
            "rest in peace tee el see and bee tee ess at 9 pee emm",
            RadioDjService.PrepareTtsInput("RIP TLC and BTS at 9PM"));
        Assert.Equal(
            "ee dee emm with bee pee emm",
            RadioDjService.PrepareTtsInput("EDM w/ BPM"));
        Assert.Equal(
            "el ay at 9 pee emm with Dee Jays",
            RadioDjService.PrepareTtsInput("L.A. at 9 p.m. with DJs"));
        // Lowercase English words that look like initialisms stay intact.
        Assert.Equal(
            "tell us a story",
            RadioDjService.PrepareTtsInput("tell us a story"));
    }

    [Fact]
    public void PronunciationReplacementTreatsDollarAsLiteralText()
    {
        var pronunciations = new[] { new KeyValuePair<string, string>("Daft Punk", "$$") };
        var prepared = RadioDjService.PrepareTtsInput("Daft Punk tonight", pronunciations);
        Assert.Equal("dollars dollars tonight", prepared);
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

    [Fact]
    public async Task SendsConfiguredStyleParamsAndSpokenTextToTts()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "SICKO MODE (feat. Drake)",
            Artist = "Travis Scott, Drake",
            Album = "ASTROWORLD",
            Genre = "Hip-Hop",
            Year = 1985,
            FilePath = "/music/ASTROWORLD/SICKO MODE.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        var ttsPayload = new Dictionary<string, JsonElement>();
        var handler = new StubHttpMessageHandler(async request =>
        {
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
                                content = "Back in 1985 on Jesty FM & ready for SICKO MODE!"
                            }
                        }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(llmPayload, Encoding.UTF8, "application/json")
                };
            }

            var body = await request.Content!.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                ttsPayload[property.Name] = property.Value.Clone();
            }
            var content = new ByteArrayContent([0x52, 0x49, 0x46, 0x46, 0x24, 0x00]);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:LlmUrl"] = "http://ollama:11434",
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:TtsTemperature"] = "0.9",
                ["RadioDj:TtsExaggeration"] = "0.8",
                ["RadioDj:TtsCfgWeight"] = "0.4",
                ["RadioDj:TtsSpeed"] = "1.05",
                ["RadioDj:Pronunciations"] = "Jesty=Jestee",
            },
            handler);

        var preview = await service.GeneratePreviewAsync(
            userId,
            new RadioDjPreviewRequest(null, 21),
            database,
            CancellationToken.None);

        Assert.True(preview.HasAudio);
        Assert.Equal(0.9, ttsPayload["temperature"].GetDouble());
        Assert.Equal(0.8, ttsPayload["exaggeration"].GetDouble());
        Assert.Equal(0.4, ttsPayload["cfg_weight"].GetDouble());
        Assert.Equal(1.05, ttsPayload["speed"].GetDouble());
        var spoken = ttsPayload["input"].GetString() ?? string.Empty;
        Assert.Contains("nineteen eighty five", spoken);
        Assert.Contains("Jestee eff emm", spoken);
        Assert.Contains("and ready", spoken);
        Assert.DoesNotContain("1985", spoken);
    }

    [Fact]
    public async Task RotatesConfiguredVoicesBetweenIntroRequests()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Morning",
            Artist = "Artist A",
            Genre = "Pop",
            Year = 2020,
            FilePath = "/music/Morning.mp3",
            Format = "mp3",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        var voices = new List<string>();
        var handler = new StubHttpMessageHandler(async request =>
        {
            var body = await request.Content!.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            voices.Add(doc.RootElement.GetProperty("voice").GetString() ?? string.Empty);
            var content = new ByteArrayContent([0x52, 0x49, 0x46, 0x46, 0x24, 0x00]);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:TtsVoice"] = "jesty-dj.wav, jesty-night.wav",
            },
            handler);

        var first = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, null, 20),
            database,
            CancellationToken.None);
        var second = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, null, 20),
            database,
            CancellationToken.None);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(2, voices.Count);
        Assert.Contains("jesty-dj.wav", voices);
        Assert.Contains("jesty-night.wav", voices);
        Assert.NotEqual(first!.Voice, second!.Voice);
    }

    [Fact]
    public void AdminSettingsNormalizeVoiceRotationAndStyle()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"jesty-radio-dj-{Guid.NewGuid():N}");
        var setupPath = Path.Combine(directory, "setup.json");
        try
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Setup:FilePath"] = setupPath,
                    ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                })
                .Build();
            var setup = new SetupService(config, NullLogger<SetupService>.Instance);
            var service = new RadioDjService(
                config,
                new StubHttpClientFactory(new StubHttpMessageHandler(_ =>
                    Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)))),
                NullLogger<RadioDjService>.Instance,
                setup);

            var updated = service.UpdateAdminSettings(new AdminRadioDjSettingsUpdate(
                Enabled: true,
                StationName: "Pulse FM",
                Voice: "jesty-dj.wav, jesty-night.wav",
                Style: "energetic"));

            Assert.Equal("jesty-dj.wav, jesty-night.wav", updated.Voice);
            Assert.Equal("energetic", updated.Style);
            Assert.Equal("Pulse FM", updated.StationName);
            Assert.Throws<ArgumentException>(() => service.UpdateAdminSettings(
                new AdminRadioDjSettingsUpdate(null, null, "bad/voice", null)));
            Assert.Throws<ArgumentException>(() => service.UpdateAdminSettings(
                new AdminRadioDjSettingsUpdate(null, null, null, "shouty")));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task UsesListenerCustomVoiceAsOneShotMultipartClone()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Quiet Orbit",
            Artist = "City Lights",
            Album = "Weekend Synth",
            Genre = "Electronic",
            Year = 2026,
            FilePath = "/music/Quiet Orbit.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        database.UserRadioVoices.Add(new UserRadioVoice
        {
            UserId = userId,
            RefText = "Hello from my custom voice",
            AudioData = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00],
            DurationSeconds = 5,
            UseCustom = true,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        string? contentType = null;
        string? body = null;
        var wavBytes = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00 };
        var handler = new StubHttpMessageHandler(async request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/audio/speech", StringComparison.Ordinal))
            {
                contentType = request.Content?.Headers.ContentType?.MediaType;
                var raw = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync();
                body = Encoding.UTF8.GetString(raw);
                var content = new ByteArrayContent(wavBytes);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:TtsVoice"] = "jesty-dj.wav"
            },
            handler);

        var response = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, null, 20),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.True(response.HasAudio);
        Assert.Equal("custom", response.Voice);
        Assert.Equal("multipart/form-data", contentType);
        Assert.Contains("ref_text", body);
        Assert.Contains("Hello from my custom voice", body);
        Assert.Contains("reference.wav", body);
    }

    [Fact]
    public async Task FallsBackToServerVoiceWhenCustomVoiceFails()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Quiet Orbit",
            Artist = "City Lights",
            FilePath = "/music/Quiet Orbit.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        database.UserRadioVoices.Add(new UserRadioVoice
        {
            UserId = userId,
            RefText = "Hello from my custom voice",
            AudioData = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00],
            DurationSeconds = 5,
            UseCustom = true,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        var voices = new List<string>();
        var wavBytes = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00 };
        var handler = new StubHttpMessageHandler(async request =>
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("/audio/speech", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (request.Content?.Headers.ContentType?.MediaType == "multipart/form-data")
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(body);
            voices.Add(document.RootElement.GetProperty("voice").GetString() ?? string.Empty);
            var content = new ByteArrayContent(wavBytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:TtsVoice"] = "jesty-dj.wav"
            },
            handler);

        var response = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, null, 20),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.True(response.HasAudio);
        Assert.Equal("jesty-dj.wav", response.Voice);
        Assert.Equal(["jesty-dj.wav"], voices);
    }

    [Fact]
    public async Task FallsBackToReferenceUploadCloneForDevnenStyleServer()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Quiet Orbit",
            Artist = "City Lights",
            FilePath = "/music/Quiet Orbit.m4a",
            Format = "m4a",
            IndexedAt = DateTimeOffset.UtcNow,
            ModifiedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        database.UserRadioVoices.Add(new UserRadioVoice
        {
            UserId = userId,
            RefText = "Hello from my custom voice",
            AudioData = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00],
            DurationSeconds = 5,
            UseCustom = true,
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();

        string? uploadContentType = null;
        string? referenceName = null;
        string? ttsVoiceMode = null;
        string? ttsReferenceName = null;
        string? ttsInput = null;
        var wavBytes = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x24, 0x00 };
        var handler = new StubHttpMessageHandler(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/audio/speech", StringComparison.Ordinal))
            {
                // devnen's OpenAI route is JSON-only and rejects multipart.
                return new HttpResponseMessage(HttpStatusCode.UnprocessableEntity);
            }

            if (path == "/upload_reference")
            {
                uploadContentType = request.Content?.Headers.ContentType?.MediaType;
                var raw = Encoding.UTF8.GetString(await request.Content!.ReadAsByteArrayAsync());
                var match = Regex.Match(raw, @"filename=""?([^""\r\n;]+)");
                referenceName = match.Success ? match.Groups[1].Value.Trim() : null;
                var json = JsonSerializer.Serialize(new
                {
                    message = "Processed 1 file(s).",
                    uploaded_files = referenceName is null ? Array.Empty<string>() : new[] { referenceName }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }

            if (path == "/tts")
            {
                var body = await request.Content!.ReadAsStringAsync();
                using var document = JsonDocument.Parse(body);
                ttsVoiceMode = document.RootElement.GetProperty("voice_mode").GetString();
                ttsReferenceName = document.RootElement.GetProperty("reference_audio_filename").GetString();
                ttsInput = document.RootElement.GetProperty("text").GetString();
                var content = new ByteArrayContent(wavBytes);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                // A trailing /v1 must still resolve devnen's root routes.
                ["RadioDj:TtsUrl"] = "http://homeserver:8004/v1",
                ["RadioDj:TtsVoice"] = "jesty-dj.wav"
            },
            handler);

        var response = await service.GenerateIntroAsync(
            userId,
            new RadioDjIntroRequest(song.Id, null, null, 20),
            database,
            CancellationToken.None);

        Assert.NotNull(response);
        Assert.True(response.HasAudio);
        Assert.Equal("custom", response.Voice);
        Assert.Equal("multipart/form-data", uploadContentType);
        Assert.NotNull(referenceName);
        Assert.StartsWith("jesty-voice-", referenceName);
        Assert.EndsWith(".wav", referenceName);
        Assert.Equal("clone", ttsVoiceMode);
        Assert.Equal(referenceName, ttsReferenceName);
        Assert.False(string.IsNullOrWhiteSpace(ttsInput));
    }

    [Fact]
    public async Task MastersWavThroughFfmpegWhenAvailable()
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
        {
            return;
        }

        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var inputWav = BuildWav(24000, 1, 0.4);
        var handler = new StubHttpMessageHandler(_ =>
        {
            var content = new ByteArrayContent(inputWav);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        var service = CreateService(
            new Dictionary<string, string?>
            {
                ["RadioDj:TtsUrl"] = "http://chatterbox:8004",
                ["RadioDj:FfmpegPath"] = ffmpeg,
            },
            handler);

        var preview = await service.GeneratePreviewAsync(
            userId,
            new RadioDjPreviewRequest(null, 20),
            database,
            CancellationToken.None);

        Assert.True(preview.HasAudio);
        Assert.NotNull(preview.ClipId);
        Assert.True(service.TryGetClip(
            userId,
            preview.ClipId!.Value,
            out var mastered,
            out var contentType));
        Assert.Equal("audio/wav", contentType);
        Assert.Equal(48000, BitConverter.ToInt32(mastered, 24));
    }

    private static string? FindFfmpeg()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static byte[] BuildWav(int sampleRate, short channels, double seconds)
    {
        var sampleCount = (int)(sampleRate * seconds);
        var dataSize = sampleCount * channels * 2;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVE"));
        writer.Write(Encoding.ASCII.GetBytes("fmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);
        for (var index = 0; index < sampleCount; index++)
        {
            var sample = (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 8000);
            for (var channel = 0; channel < channels; channel++)
            {
                writer.Write(sample);
            }
        }

        writer.Flush();
        return stream.ToArray();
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
