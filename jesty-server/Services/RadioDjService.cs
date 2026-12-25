using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Generates lively FM radio host transitions between queued tracks using
/// library metadata, listening history, an optional local LLM (e.g. Ollama),
/// and a local OpenAI-compatible TTS backend (e.g. Chatterbox Turbo using a
/// custom reference voice file).
/// </summary>
public sealed partial class RadioDjService
{
    public const string TtsHttpClientName = "radio-dj-tts";
    public const string LlmHttpClientName = "radio-dj-llm";
    public const string DefaultTtsModel = "chatterbox-turbo";
    public const string DefaultTtsVoice = "jesty-dj.wav";
    public const string DefaultTtsStyle = "balanced";
    public static readonly string[] TtsStyles = ["balanced", "energetic", "smooth"];
    private const int MaxCachedClips = 96;
    private const int MaxClipsPerUser = 16;
    private const int MaxTtsAudioBytes = 4 * 1024 * 1024;
    private const int MaxScriptLength = 460;
    private static readonly TimeSpan ClipTtl = TimeSpan.FromMinutes(5);

    private const string HostSystemPrompt =
        "You are an electric, bubbly, witty British female pop FM radio presenter live on air. " +
        "Sound genuinely thrilled, playful, spontaneous, and fun — like a real London hit-radio DJ riffing with a friend, never scripted or corporate.";

    private const string SamplePreviewLine =
        "Oh, stop everything right now! You're locked in to Jesty FM, zero commercials and pure bangers coming straight up next!";

    private readonly IConfiguration configuration;
    private readonly IHttpClientFactory httpClientFactory;
    private readonly ILogger<RadioDjService> logger;
    private readonly SetupService? setupService;
    private readonly ConcurrentDictionary<Guid, CachedClip> clips = new();
    private readonly ConcurrentDictionary<Guid, Queue<int>> recentTemplatesByUser = new();
    private readonly ConcurrentDictionary<Guid, Queue<string>> recentScriptsByUser = new();
    private int voiceSelection;

    public RadioDjService(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<RadioDjService> logger,
        SetupService? setupService = null)
    {
        this.configuration = configuration;
        this.httpClientFactory = httpClientFactory;
        this.logger = logger;
        this.setupService = setupService;
    }

    public RadioDjStatusResponse GetStatus()
    {
        var settings = ReadConfig();
        return new RadioDjStatusResponse(
            Enabled: settings.Enabled,
            TtsConfigured: settings.TtsBaseUri is not null,
            LlmConfigured: settings.LlmBaseUri is not null,
            StationName: settings.StationName);
    }

    public AdminRadioDjSettingsResponse GetAdminSettings()
    {
        var settings = ReadConfig();
        return new AdminRadioDjSettingsResponse(
            Enabled: settings.Enabled,
            StationName: settings.StationName,
            Voice: string.Join(", ", settings.TtsVoices),
            Style: settings.Style,
            TtsConfigured: settings.TtsBaseUri is not null,
            LlmConfigured: settings.LlmBaseUri is not null);
    }

    public AdminRadioDjSettingsResponse UpdateAdminSettings(AdminRadioDjSettingsUpdate request)
    {
        if (setupService is null)
        {
            throw new InvalidOperationException("Setup storage is not available.");
        }

        var document = setupService.Read();
        if (request.Enabled is bool enabled)
        {
            document.RadioDjEnabled = enabled;
        }

        if (request.StationName is not null)
        {
            var trimmedStation = request.StationName.Trim();
            document.RadioDjStationName = trimmedStation.Length == 0
                ? null
                : trimmedStation[..Math.Min(48, trimmedStation.Length)];
        }

        if (request.Voice is not null)
        {
            var voices = ParseVoiceList(request.Voice);
            document.RadioDjVoice = voices.Length == 0 ? null : string.Join(", ", voices);
        }

        if (request.Style is not null)
        {
            var style = request.Style.Trim().ToLowerInvariant();
            if (style.Length == 0)
            {
                style = DefaultTtsStyle;
            }
            if (!TtsStyles.Contains(style, StringComparer.Ordinal))
            {
                throw new ArgumentException("Voice style must be balanced, energetic, or smooth.");
            }
            document.RadioDjStyle = style;
        }

        setupService.Save(document);
        return GetAdminSettings();
    }

    public bool TryGetClip(Guid userId, Guid clipId, out byte[] audioBytes, out string contentType)
    {
        PruneExpiredClips();
        if (clips.TryGetValue(clipId, out var clip)
            && clip.UserId == userId
            && clip.ExpiresAt > DateTimeOffset.UtcNow)
        {
            audioBytes = clip.AudioBytes;
            contentType = clip.ContentType;
            return true;
        }

        audioBytes = [];
        contentType = "audio/wav";
        return false;
    }

    public async Task<RadioDjIntroResponse?> GenerateIntroAsync(
        Guid userId,
        RadioDjIntroRequest request,
        MusicDbContext database,
        CancellationToken cancellationToken)
    {
        var nextSong = await database.Songs
            .AsNoTracking()
            .FirstOrDefaultAsync(song => song.Id == request.NextSongId, cancellationToken);
        if (nextSong is null)
        {
            return null;
        }

        var settings = ReadConfig();
        if (!settings.Enabled || settings.TtsBaseUri is null)
        {
            return new RadioDjIntroResponse(
                Script: string.Empty,
                Voice: DefaultVoice(settings),
                VoiceLabel: settings.StationName,
                UsedLlm: false,
                HasAudio: false,
                ClipId: null,
                AudioUrl: null);
        }

        Song? previousSong = null;
        if (request.PreviousSongId is Guid previousId && previousId != request.NextSongId)
        {
            previousSong = await database.Songs
                .AsNoTracking()
                .FirstOrDefaultAsync(song => song.Id == previousId, cancellationToken);
        }

        var songIds = previousSong is null
            ? new[] { nextSong.Id }
            : new[] { nextSong.Id, previousSong.Id };

        var featuresBySong = await database.SongFeatures
            .AsNoTracking()
            .Where(feature => songIds.Contains(feature.SongId))
            .ToDictionaryAsync(feature => feature.SongId, cancellationToken);

        var playStats = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.SongId == nextSong.Id)
            .GroupBy(play => play.SongId)
            .Select(group => new
            {
                Count = group.Count(),
                LastPlayedAt = group.Max(play => play.PlayedAt)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var isLiked = await database.LikedSongs
            .AsNoTracking()
            .AnyAsync(like => like.UserId == userId && like.SongId == nextSong.Id, cancellationToken);

        var context = BuildContext(
            nextSong,
            featuresBySong.GetValueOrDefault(nextSong.Id),
            previousSong,
            previousSong is null ? null : featuresBySong.GetValueOrDefault(previousSong.Id),
            playStats?.Count ?? 0,
            playStats?.LastPlayedAt,
            isLiked,
            request.LocalHour,
            settings.StationName);

        var (script, usedLlm) = await CreateScriptAsync(userId, context, settings, cancellationToken);
        RememberScript(userId, script);
        var customVoice = await LoadCustomVoiceAsync(userId, request.Voice, database, cancellationToken);
        return await SynthesizeAndRespondAsync(
            userId,
            script,
            usedLlm,
            settings,
            customVoice is null ? SelectVoice(settings) : "custom",
            customVoice,
            cancellationToken);
    }

    public async Task<RadioDjIntroResponse> GeneratePreviewAsync(
        Guid userId,
        RadioDjPreviewRequest request,
        MusicDbContext database,
        CancellationToken cancellationToken)
    {
        var settings = ReadConfig();
        if (!settings.Enabled || settings.TtsBaseUri is null)
        {
            return new RadioDjIntroResponse(
                Script: string.Empty,
                Voice: DefaultVoice(settings),
                VoiceLabel: settings.StationName,
                UsedLlm: false,
                HasAudio: false,
                ClipId: null,
                AudioUrl: null);
        }

        var sampleSong = await database.Songs
            .AsNoTracking()
            .Where(song => song.Artist != null && song.Artist != "")
            .OrderByDescending(song => song.Year != null && song.Year <= 1999)
            .ThenByDescending(song => song.IndexedAt)
            .FirstOrDefaultAsync(cancellationToken);

        string script;
        var usedLlm = false;
        if (sampleSong is not null)
        {
            var context = BuildContext(
                sampleSong,
                nextFeatures: null,
                previousSong: null,
                previousFeatures: null,
                playCount: 0,
                lastPlayedAt: null,
                isLiked: true,
                localHour: request.LocalHour,
                stationName: settings.StationName);
            (script, usedLlm) = await CreateScriptAsync(userId, context, settings, cancellationToken);
        }
        else
        {
            script = SamplePreviewLine.Replace("Jesty FM", settings.StationName, StringComparison.Ordinal);
        }

        var customVoice = await LoadCustomVoiceAsync(userId, request.Voice, database, cancellationToken);
        var previewVoice = customVoice is null ? SelectVoice(settings, request.Voice) : "custom";
        return await SynthesizeAndRespondAsync(
            userId,
            script,
            usedLlm,
            settings,
            previewVoice,
            customVoice,
            cancellationToken);
    }

    private static async Task<CustomVoiceReference?> LoadCustomVoiceAsync(
        Guid userId,
        string? requestedVoice,
        MusicDbContext database,
        CancellationToken cancellationToken)
    {
        // An explicit voice (for example the admin preview picker) always wins.
        if (!string.IsNullOrWhiteSpace(requestedVoice))
        {
            return null;
        }

        var row = await database.UserRadioVoices
            .AsNoTracking()
            .Where(voice => voice.UserId == userId && voice.UseCustom)
            .Select(voice => new { voice.AudioData, voice.RefText })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null || row.AudioData.Length == 0 || string.IsNullOrWhiteSpace(row.RefText)
            ? null
            : new CustomVoiceReference(row.AudioData, row.RefText.Trim());
    }

    private async Task<RadioDjIntroResponse> SynthesizeAndRespondAsync(
        Guid userId,
        string script,
        bool usedLlm,
        RadioDjConfig settings,
        string voice,
        CustomVoiceReference? customVoice,
        CancellationToken cancellationToken)
    {
        var effectiveVoice = voice;
        var synthesized = await TrySynthesizeAudioAsync(script, settings, voice, customVoice, cancellationToken);
        if (synthesized is null && customVoice is not null)
        {
            // A broken/unsupported clone reference must not silence the host;
            // fall back to the server's configured default voice.
            logger.LogWarning("Custom Radio DJ voice failed; falling back to the server voice.");
            effectiveVoice = SelectVoice(settings);
            synthesized = await TrySynthesizeAudioAsync(script, settings, effectiveVoice, null, cancellationToken);
        }

        if (synthesized is not null)
        {
            var clipId = StoreClip(userId, synthesized.Value.Bytes, synthesized.Value.ContentType);
            return new RadioDjIntroResponse(
                Script: script,
                Voice: effectiveVoice,
                VoiceLabel: settings.StationName,
                UsedLlm: usedLlm,
                HasAudio: true,
                ClipId: clipId,
                AudioUrl: $"/api/radio-dj/clips/{clipId}");
        }

        return new RadioDjIntroResponse(
            Script: script,
            Voice: effectiveVoice,
            VoiceLabel: settings.StationName,
            UsedLlm: usedLlm,
            HasAudio: false,
            ClipId: null,
            AudioUrl: null);
    }

    private async Task<(string Script, bool UsedLlm)> CreateScriptAsync(
        Guid userId,
        TransitionContext context,
        RadioDjConfig settings,
        CancellationToken cancellationToken)
    {
        if (settings.LlmBaseUri is not null)
        {
            var llmLine = await TryGenerateLlmScriptAsync(userId, context, settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(llmLine))
            {
                return (llmLine, true);
            }
        }

        return (BuildTemplateScript(userId, context), false);
    }

    private async Task<string?> TryGenerateLlmScriptAsync(
        Guid userId,
        TransitionContext context,
        RadioDjConfig settings,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient(LlmHttpClientName);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(settings.Timeout);

            var endpoint = BuildEndpoint(settings.LlmBaseUri!, "v1/chat/completions");
            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
            if (!string.IsNullOrWhiteSpace(settings.LlmApiKey))
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.LlmApiKey);
            }

            var userPrompt = BuildLlmUserPrompt(context);
            var recentOpenings = RecentScriptOpenings(userId);
            var recentCue = recentOpenings.Count == 0
                ? string.Empty
                : " Never reuse these recent openings or catchphrases: " +
                  string.Join(" | ", recentOpenings.Select(line => $"\"{line}\"")) + ".";
            var payload = new
            {
                model = settings.LlmModel,
                temperature = 0.9,
                max_tokens = 140,
                messages = new object[]
                {
                    new
                    {
                        role = "system",
                        content =
                            $"{HostSystemPrompt} {StyleCue(settings.Style)} " +
                            $"Station name: {context.StationName}. " +
                            "Write an electric, playful, spontaneous live FM radio break (2 to 3 lively sentences, around 30 to 46 words) bridging from the last track into the next song. " +
                            "Start with a fun natural reaction (like 'Oh wait!', 'Yes!', 'Hold everything!', or 'Okay, hear me out!'), tease the mood, era, or listening habit, and hype up the next artist and track with huge energy. " +
                            "Avoid generic corporate filler like 'hope you are having a great day'. Use exclamation marks, dashes, and short punchy phrases so it sounds super alive when spoken. " +
                            recentCue +
                            " Output ONLY the spoken words: no quotation marks, no stage directions, no brackets, no emojis, no hashtags."
                    },
                    new
                    {
                        role = "user",
                        content = userPrompt
                    }
                }
            };

            message.Content = JsonContent.Create(payload);
            using var response = await client.SendAsync(message, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Radio DJ LLM returned HTTP {StatusCode}. Falling back to template.", (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            if (body.Length > 64 * 1024)
            {
                return null;
            }

            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                return null;
            }

            var content = choices[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();
            return SanitizeScript(content);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Radio DJ LLM request failed; falling back to template script.");
            return null;
        }
    }

    private async Task<(byte[] Bytes, string ContentType)?> TrySynthesizeAudioAsync(
        string script,
        RadioDjConfig settings,
        string voice,
        CustomVoiceReference? customVoice,
        CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient(TtsHttpClientName);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(settings.Timeout);

            var endpoint = BuildEndpoint(settings.TtsBaseUri!, "v1/audio/speech");
            using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
            if (!string.IsNullOrWhiteSpace(settings.TtsApiKey))
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.TtsApiKey);
            }

            var input = PrepareTtsInput(script, settings.Pronunciations);
            if (customVoice is not null)
            {
                // Chatterbox's one-shot clone endpoint takes the reference WAV
                // and its transcript as multipart fields; nothing is written to
                // the shared voices.json or served from disk.
                var form = new MultipartFormDataContent
                {
                    { new StringContent(settings.TtsModel), "model" },
                    { new StringContent(input), "input" },
                    { new StringContent("clone"), "voice" },
                    { new StringContent("wav"), "response_format" },
                    { new StringContent(customVoice.RefText), "ref_text" },
                };
                var audioContent = new ByteArrayContent(customVoice.AudioData);
                audioContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                form.Add(audioContent, "ref_audio", "reference.wav");
                message.Content = form;
            }
            else
            {
                var payload = new Dictionary<string, object?>
                {
                    ["model"] = settings.TtsModel,
                    ["input"] = input,
                    ["voice"] = voice,
                    ["response_format"] = "wav",
                };
                if (settings.TtsTemperature is { } temperature)
                {
                    payload["temperature"] = temperature;
                }
                if (settings.TtsExaggeration is { } exaggeration)
                {
                    payload["exaggeration"] = exaggeration;
                }
                if (settings.TtsCfgWeight is { } cfgWeight)
                {
                    payload["cfg_weight"] = cfgWeight;
                }
                if (settings.TtsSpeed is { } speed)
                {
                    payload["speed"] = speed;
                }
                message.Content = JsonContent.Create(payload);
            }

            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Radio DJ TTS returned HTTP {StatusCode}.", (int)response.StatusCode);
                return null;
            }

            var contentLength = response.Content.Headers.ContentLength;
            if (contentLength is > MaxTtsAudioBytes)
            {
                logger.LogWarning("Radio DJ TTS response exceeded {Limit} bytes.", MaxTtsAudioBytes);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeoutCts.Token)) > 0)
            {
                if (buffer.Length + read > MaxTtsAudioBytes)
                {
                    logger.LogWarning("Radio DJ TTS audio stream exceeded {Limit} bytes.", MaxTtsAudioBytes);
                    return null;
                }
                buffer.Write(chunk, 0, read);
            }

            if (buffer.Length == 0)
            {
                return null;
            }

            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (string.IsNullOrWhiteSpace(contentType) || !contentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            {
                contentType = "audio/wav";
            }

            var audioBytes = buffer.ToArray();
            if (settings.MasterAudio)
            {
                var mastered = await RadioDjAudioMaster.TryMasterAsync(
                    audioBytes,
                    settings.FfmpegPath,
                    logger,
                    cancellationToken);
                if (mastered is not null)
                {
                    audioBytes = mastered;
                    contentType = "audio/wav";
                }
            }

            return (audioBytes, contentType);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Radio DJ TTS synthesis failed.");
            return null;
        }
    }

    internal static string? SanitizeScript(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = ThinkBlockPattern().Replace(raw, " ");
        cleaned = StageDirectionPattern().Replace(cleaned, " ");
        cleaned = cleaned.Replace("\"", string.Empty, StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal)
            .Replace("#", string.Empty, StringComparison.Ordinal);
        cleaned = WhitespacePattern().Replace(cleaned, " ").Trim();

        if (cleaned.Length < 6)
        {
            return null;
        }

        if (cleaned.Length > MaxScriptLength)
        {
            var cut = cleaned.LastIndexOfAny(['.', '!', '?'], MaxScriptLength - 1);
            cleaned = cut >= 40 ? cleaned[..(cut + 1)] : cleaned[..MaxScriptLength].TrimEnd();
        }

        return cleaned;
    }

    private static string StyleCue(string style) => style switch
    {
        "energetic" => "Use extra-high, punchy FM energy with short bursts, playful riffs and bold hype.",
        "smooth" => "Use a warm, relaxed, late-night FM delivery with smooth phrasing and less shouting.",
        _ => "Keep the energy lively, bright and natural, like a real hit-radio host.",
    };

    private void RememberScript(Guid userId, string script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return;
        }

        var opening = script.Trim();
        if (opening.Length > 72)
        {
            opening = opening[..72].TrimEnd() + "…";
        }

        var recent = recentScriptsByUser.GetOrAdd(userId, _ => new Queue<string>());
        lock (recent)
        {
            recent.Enqueue(opening);
            while (recent.Count > 5)
            {
                recent.Dequeue();
            }
        }
    }

    private IReadOnlyList<string> RecentScriptOpenings(Guid userId)
    {
        if (!recentScriptsByUser.TryGetValue(userId, out var recent))
        {
            return [];
        }

        lock (recent)
        {
            return recent.ToArray();
        }
    }

    private static string DefaultVoice(RadioDjConfig settings) =>
        settings.TtsVoices.Length > 0 ? settings.TtsVoices[0] : DefaultTtsVoice;

    private string SelectVoice(RadioDjConfig settings, string? overrideVoice = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideVoice))
        {
            var preferred = overrideVoice.Trim();
            if (preferred.Equals("classic", StringComparison.OrdinalIgnoreCase))
            {
                return DefaultVoice(settings);
            }

            var first = preferred.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault();
            if (first is not null && SafeVoiceNamePattern().IsMatch(first))
            {
                return first;
            }
        }

        if (settings.TtsVoices.Length <= 1)
        {
            return DefaultVoice(settings);
        }

        var slot = Interlocked.Increment(ref voiceSelection);
        var index = (int)((uint)slot % (uint)settings.TtsVoices.Length);
        return settings.TtsVoices[index];
    }

    internal static string[] ParseVoiceList(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var voices = new List<string>();
        foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!SafeVoiceNamePattern().IsMatch(part))
            {
                throw new ArgumentException(
                    "Voice names may only contain letters, digits, dots, underscores, and hyphens (separate multiple voices with commas).");
            }
            if (!voices.Contains(part, StringComparer.Ordinal))
            {
                voices.Add(part);
            }
        }

        if (voices.Count > 8)
        {
            throw new ArgumentException("At most 8 Radio DJ voices can be configured.");
        }

        return voices.ToArray();
    }

    internal static string PrepareTtsInput(
        string script,
        IReadOnlyList<KeyValuePair<string, string>>? pronunciations = null)
    {
        var text = script;
        if (pronunciations is { Count: > 0 })
        {
            foreach (var (from, to) in pronunciations)
            {
                text = Regex.Replace(
                    text,
                    Regex.Escape(from),
                    _ => to,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
        }

        text = text.Replace("&", " and ", StringComparison.Ordinal);
        text = FeatWordPattern().Replace(text, " featuring ");
        text = VersusPattern().Replace(text, " versus ");
        text = text.Replace("%", " percent", StringComparison.Ordinal);
        text = ReplaceDollarSigns(text);
        text = text.Replace("#", " number ", StringComparison.Ordinal);
        text = DjAcronymPattern().Replace(text, "Dee Jay");
        text = FmAcronymPattern().Replace(text, "eff emm");
        text = TvAcronymPattern().Replace(text, "tee vee");
        text = AmAcronymPattern().Replace(text, "ay emm");
        text = TwentyFourSevenPattern().Replace(text, "twenty four seven");
        text = YearPattern().Replace(text, match =>
            int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                ? YearToWords(year)
                : match.Value);
        return WhitespacePattern().Replace(text, " ").Trim();
    }

    private static string ReplaceDollarSigns(string text)
    {
        var withAmounts = DollarAmountPattern().Replace(
            text,
            match => $"{match.Groups["amount"].Value} dollars");
        return DollarSignPattern().Replace(withAmounts, match =>
        {
            var index = match.Index;
            var before = index > 0 ? withAmounts[index - 1] : '\0';
            var after = index + 1 < withAmounts.Length ? withAmounts[index + 1] : '\0';
            // Stylised names such as A$AP or Ke$ha keep the dollar inside the
            // word; a standalone currency symbol is read out as a word.
            if (char.IsLetter(before))
            {
                return char.IsUpper(before) ? "S" : "s";
            }

            if (char.IsLetter(after))
            {
                return "S";
            }

            return " dollars ";
        });
    }

    private static string YearToWords(int year)
    {
        if (year is >= 2000 and <= 2009)
        {
            return year == 2000
                ? "two thousand"
                : $"two thousand {NumberToWords(year % 100)}";
        }

        if (year is >= 1900 and <= 1999)
        {
            var rest = year % 100;
            return rest switch
            {
                0 => "nineteen hundred",
                < 10 => $"nineteen oh {NumberToWords(rest)}",
                _ => $"nineteen {NumberToWords(rest)}",
            };
        }

        if (year is >= 2010 and <= 2099)
        {
            return $"twenty {NumberToWords(year % 100)}";
        }

        return year.ToString(CultureInfo.InvariantCulture);
    }

    private static string NumberToWords(int value)
    {
        string[] ones =
        [
            "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
            "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen",
            "seventeen", "eighteen", "nineteen",
        ];
        string[] tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];
        if (value < 20)
        {
            return ones[value];
        }

        var ten = value / 10;
        var one = value % 10;
        return one == 0 ? tens[ten] : $"{tens[ten]} {ones[one]}";
    }

    private static IReadOnlyList<KeyValuePair<string, string>> ParsePronunciations(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var entry in value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = entry.IndexOf('=');
            if (separator <= 0 || separator == entry.Length - 1)
            {
                continue;
            }

            var from = entry[..separator].Trim();
            var to = entry[(separator + 1)..].Trim();
            if (from.Length > 0 && to.Length > 0)
            {
                pairs.Add(new(from, to));
            }
            if (pairs.Count >= 64)
            {
                break;
            }
        }

        return pairs;
    }

    private static string NormalizeStyle(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        return normalized is not null && TtsStyles.Contains(normalized, StringComparer.Ordinal)
            ? normalized
            : DefaultTtsStyle;
    }

    private static string[] ParseConfiguredVoices(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [DefaultTtsVoice];
        }

        try
        {
            var voices = ParseVoiceList(value);
            return voices.Length > 0 ? voices : [DefaultTtsVoice];
        }
        catch (ArgumentException)
        {
            return [DefaultTtsVoice];
        }
    }

    private static double? ParseOptionalDouble(string? value, double min, double max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, min, max)
            : null;
    }

    private static string BuildLlmUserPrompt(TransitionContext context)
    {
        var sb = new StringBuilder();
        sb.Append("Next song: \"").Append(context.NextTitle).Append("\" by ").Append(context.NextArtist);
        if (context.NextYear is int year)
        {
            sb.Append(" (").Append(year).Append(')');
        }
        if (!string.IsNullOrWhiteSpace(context.NextGenre))
        {
            sb.Append(", genre: ").Append(context.NextGenre);
        }
        if (!string.IsNullOrWhiteSpace(context.NextAlbum))
        {
            sb.Append(", album: ").Append(context.NextAlbum);
        }
        sb.AppendLine(".");

        if (!string.IsNullOrWhiteSpace(context.PreviousArtist))
        {
            sb.Append("Just finished: \"").Append(context.PreviousTitle).Append("\" by ").Append(context.PreviousArtist);
            if (context.PreviousYear is int prevYear)
            {
                sb.Append(" (").Append(prevYear).Append(')');
            }
            sb.AppendLine(".");
        }

        sb.Append("Vibe cue: ").Append(context.Bucket).Append('.');
        if (context.LocalHour is int hour)
        {
            sb.Append(" Local hour: ").Append(hour).Append(":00.");
        }
        if (context.DaysSinceLastPlayed is int days and >= 45)
        {
            sb.Append(" Listener has not played this track in ").Append(days).Append(" days.");
        }
        else if (context.PlayCount >= 8)
        {
            sb.Append(" Heavy rotation favorite (").Append(context.PlayCount).Append(" plays).");
        }
        else if (context.IsLiked)
        {
            sb.Append(" One of the listener's liked tracks.");
        }

        return sb.ToString();
    }

    private string BuildTemplateScript(Guid userId, TransitionContext context)
    {
        var templates = TemplatesFor(context.Bucket);
        var index = PickNonRepeatingIndex(userId, templates.Length);
        return ApplyTokens(templates[index], context);
    }

    private int PickNonRepeatingIndex(Guid userId, int count)
    {
        if (count <= 1)
        {
            return 0;
        }

        var recent = recentTemplatesByUser.GetOrAdd(userId, _ => new Queue<int>());
        lock (recent)
        {
            var candidates = Enumerable.Range(0, count).Where(idx => !recent.Contains(idx)).ToArray();
            var pool = candidates.Length > 0 ? candidates : Enumerable.Range(0, count).ToArray();
            var picked = pool[Random.Shared.Next(pool.Length)];
            recent.Enqueue(picked);
            while (recent.Count > Math.Min(3, count - 1))
            {
                recent.Dequeue();
            }
            return picked;
        }
    }

    private static string ApplyTokens(string template, TransitionContext context)
    {
        var yearText = context.NextYear?.ToString() ?? "back in the day";
        var decadeText = context.NextYear is int y ? $"{(y / 10) * 10}s" : "classic";
        var genreText = string.IsNullOrWhiteSpace(context.NextGenre) ? "music" : context.NextGenre;
        var prevArtist = string.IsNullOrWhiteSpace(context.PreviousArtist) ? "that last track" : context.PreviousArtist;
        return template
            .Replace("{artist}", context.NextArtist, StringComparison.Ordinal)
            .Replace("{title}", context.NextTitle, StringComparison.Ordinal)
            .Replace("{year}", yearText, StringComparison.Ordinal)
            .Replace("{decade}", decadeText, StringComparison.Ordinal)
            .Replace("{genre}", genreText, StringComparison.Ordinal)
            .Replace("{prevArtist}", prevArtist, StringComparison.Ordinal)
            .Replace("{station}", context.StationName, StringComparison.Ordinal);
    }

    private static string[] TemplatesFor(string bucket) => bucket switch
    {
        "oldie" =>
        [
            "Oh, stop everything right now! We're spinning the dial all the way back to {year} on {station}! Honestly, this record hasn't aged a single second — turn those speakers all the way up for {artist} with {title}!",
            "Wait a second — YES! Leaving {prevArtist} behind and throwing it straight back to the {decade}! You already know every single word to this one, don't even pretend you don't — here's {artist} with {title}!",
            "Okay, tell me you don't immediately smile when this one comes on! Straight out of {year}, zero skips on {station} — let's turn it up loud for {artist} and {title}!"
        ],
        "era-jump" =>
        [
            "Whoa, talk about a plot twist! We literally just jumped off {prevArtist} and launched straight back into {year} on {station}! Love the chaos — crank it up for {artist} with {title}!",
            "Hold everything! Only on {station} do we fly straight from {prevArtist} into a {decade} anthem without even blinking! Hands up — here comes {artist} and {title}!"
        ],
        "throwback" =>
        [
            "Oh yes!! Take me straight back to {year} right this second! After {prevArtist}, we're unlocking a massive {decade} throwback on {station} — sing it loud, it's {artist} with {title}!",
            "No way — this one! Pure {decade} gold coming right up on {station}! Remember how hard this hit in {year}? Turn it up for {title} by {artist}!"
        ],
        "artist-streak" =>
        [
            "Haha, okay, clearly we are NOT done with {artist} yet — and honestly, why would we be?! You're locked in to {station}, keeping the streak red hot with {title}!",
            "Back to back {artist} on {station}! One track was never going to be enough, so don't touch a thing — we're diving straight into {title}!"
        ],
        "rediscovery" =>
        [
            "Oh!! Where on earth has this tune been hiding?! It's been ages since you last spun this gem, so we're bringing it straight back to life on {station} — welcome back {artist} with {title}!",
            "Wait, remember this one?! We just raided the back of your library and pulled out an absolute banger you haven't heard in forever — here's {artist} with {title}!"
        ],
        "favorite" =>
        [
            "Aha! We both know there is zero chance you're skipping this next one! One of your absolute all-time favorites just jumped back onto {station} — volume all the way up for {artist} with {title}!",
            "Oh, here comes the anthem! Right after {prevArtist}, we're dropping a certified heavy hitter you clearly love — let's go! It's {title} by {artist}!"
        ],
        "energy-up" =>
        [
            "Alright, wake up everybody! Leaving {prevArtist} in the rearview and slamming the gas pedal right down on {station} — turn it up loud for {artist} with {title}!",
            "Yes! Time to crank the energy straight through the roof! No slowing down on {station} — here comes {artist} with {title}!"
        ],
        "energy-down" =>
        [
            "Okay, catch your breath for two seconds! After {prevArtist}, we're switching gears and gliding into something super smooth on {station} — vibe out to {title} by {artist}.",
            "Ooh, nice little breather right here! Dropping the tempo just a touch on {station} — let {artist} take it from here with {title}."
        ],
        "late-night" =>
        [
            "Still awake out there?! Love that for us — {station} is wide awake with you! Sliding right out of {prevArtist} and keeping the night alive with {artist} and {title}!",
            "Midnight club, hands up! City lights, zero commercials, and pure bangers right here on {station} — coming up next, it's {title} by {artist}!"
        ],
        _ =>
        [
            "Oh, I love this next pick! That was {prevArtist}, and your queue is honestly showing off right now on {station} — turn it right up for {artist} with {title}!",
            "Yes! Don't touch that dial — zero ads, nonstop tunes right here on {station}, and dropping in hot right now it's {title} by {artist}!",
            "Okay, hear me out — this transition is immaculate! Straight after {prevArtist}, we're rolling straight into {artist} with {title}!"
        ]
    };

    private static TransitionContext BuildContext(
        Song nextSong,
        SongFeatures? nextFeatures,
        Song? previousSong,
        SongFeatures? previousFeatures,
        int playCount,
        DateTimeOffset? lastPlayedAt,
        bool isLiked,
        int? localHour,
        string stationName)
    {
        var nextArtist = LibraryQueryService.PrimaryArtist(nextSong.Artist);
        if (string.IsNullOrWhiteSpace(nextArtist))
        {
            nextArtist = "an unknown artist";
        }

        var prevArtist = previousSong is null ? null : LibraryQueryService.PrimaryArtist(previousSong.Artist);
        if (string.IsNullOrWhiteSpace(prevArtist))
        {
            prevArtist = null;
        }

        var daysSinceLastPlayed = lastPlayedAt is DateTimeOffset last
            ? (int)Math.Max(0, (DateTimeOffset.UtcNow - last).TotalDays)
            : (int?)null;

        var clampedHour = localHour is int hour and >= 0 and <= 23 ? hour : (int?)null;
        var bucket = ChooseBucket(
            nextSong,
            nextFeatures,
            previousSong,
            previousFeatures,
            nextArtist,
            prevArtist,
            playCount,
            daysSinceLastPlayed,
            isLiked,
            clampedHour);

        return new TransitionContext(
            NextTitle: CleanTrackTitle(nextSong.Title),
            NextArtist: nextArtist,
            NextAlbum: string.IsNullOrWhiteSpace(nextSong.Album) ? null : nextSong.Album.Trim(),
            NextGenre: string.IsNullOrWhiteSpace(nextSong.Genre) ? null : nextSong.Genre.Trim(),
            NextYear: nextSong.Year is >= 1940 and <= 2100 ? nextSong.Year : null,
            PreviousTitle: previousSong is null ? null : CleanTrackTitle(previousSong.Title),
            PreviousArtist: prevArtist,
            PreviousYear: previousSong?.Year is >= 1940 and <= 2100 ? previousSong.Year : null,
            PlayCount: playCount,
            DaysSinceLastPlayed: daysSinceLastPlayed,
            IsLiked: isLiked,
            LocalHour: clampedHour,
            StationName: stationName,
            Bucket: bucket);
    }

    private static string ChooseBucket(
        Song nextSong,
        SongFeatures? nextFeatures,
        Song? previousSong,
        SongFeatures? previousFeatures,
        string nextArtist,
        string? prevArtist,
        int playCount,
        int? daysSinceLastPlayed,
        bool isLiked,
        int? localHour)
    {
        if (prevArtist is not null
            && string.Equals(prevArtist, nextArtist, StringComparison.OrdinalIgnoreCase))
        {
            return "artist-streak";
        }

        if (previousSong?.Year is int prevYear
            && nextSong.Year is int nextYear
            && Math.Abs(prevYear - nextYear) >= 18
            && nextYear <= 2005)
        {
            return "era-jump";
        }

        if (nextSong.Year is int year && year <= 1995)
        {
            return "oldie";
        }

        if (daysSinceLastPlayed is >= 60)
        {
            return "rediscovery";
        }

        if (nextSong.Year is int throwbackYear && throwbackYear is >= 1996 and <= 2012)
        {
            return "throwback";
        }

        if (nextFeatures is not null && previousFeatures is not null)
        {
            var delta = nextFeatures.Energy - previousFeatures.Energy;
            if (delta >= 0.28)
            {
                return "energy-up";
            }
            if (delta <= -0.28)
            {
                return "energy-down";
            }
        }

        if (playCount >= 8 || (isLiked && playCount >= 4))
        {
            return "favorite";
        }

        if (localHour is >= 22 or <= 4)
        {
            return "late-night";
        }

        return "general";
    }

    private static string CleanTrackTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "this next track";
        }

        var cleaned = FeatParenPattern().Replace(title, string.Empty).Trim();
        if (cleaned.Length == 0)
        {
            cleaned = title.Trim();
        }

        if (cleaned.Length >= 5
            && cleaned.Any(char.IsWhiteSpace)
            && cleaned.Any(char.IsLetter)
            && !cleaned.Any(char.IsLower))
        {
            cleaned = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned.ToLowerInvariant());
        }

        return cleaned;
    }

    private RadioDjConfig ReadConfig()
    {
        var setup = setupService?.Read();
        var enabled = setup?.RadioDjEnabled ?? true;

        var ttsUrl = ParseConfiguredUri(configuration["RadioDj:TtsUrl"]);
        var llmUrl = ParseConfiguredUri(configuration["RadioDj:LlmUrl"]);

        var ttsModel = configuration["RadioDj:TtsModel"]?.Trim();
        if (string.IsNullOrWhiteSpace(ttsModel))
        {
            ttsModel = DefaultTtsModel;
        }

        var voicesRaw = !string.IsNullOrWhiteSpace(setup?.RadioDjVoice)
            ? setup.RadioDjVoice.Trim()
            : configuration["RadioDj:TtsVoice"]?.Trim();
        var ttsVoices = ParseConfiguredVoices(voicesRaw);
        var style = NormalizeStyle(setup?.RadioDjStyle ?? configuration["RadioDj:Style"]);

        var llmModel = configuration["RadioDj:LlmModel"]?.Trim();
        if (string.IsNullOrWhiteSpace(llmModel))
        {
            llmModel = "llama3.2:3b";
        }

        var stationName = !string.IsNullOrWhiteSpace(setup?.RadioDjStationName)
            ? setup.RadioDjStationName.Trim()
            : configuration["RadioDj:StationName"]?.Trim();
        if (string.IsNullOrWhiteSpace(stationName))
        {
            stationName = "Jesty FM";
        }

        var timeoutSeconds = configuration.GetValue<int?>("RadioDj:TimeoutSeconds") ?? 30;
        timeoutSeconds = Math.Clamp(timeoutSeconds, 5, 90);
        var ffmpegPath = configuration["RadioDj:FfmpegPath"]?.Trim();
        var masterAudio = configuration.GetValue<bool?>("RadioDj:MasterAudio") ?? true;

        return new RadioDjConfig(
            Enabled: enabled,
            TtsBaseUri: ttsUrl,
            TtsApiKey: configuration["RadioDj:TtsApiKey"]?.Trim(),
            TtsModel: ttsModel,
            TtsVoices: ttsVoices,
            TtsTemperature: ParseOptionalDouble(configuration["RadioDj:TtsTemperature"], 0.05, 5),
            TtsExaggeration: ParseOptionalDouble(configuration["RadioDj:TtsExaggeration"], 0.25, 2),
            TtsCfgWeight: ParseOptionalDouble(configuration["RadioDj:TtsCfgWeight"], 0, 1),
            TtsSpeed: ParseOptionalDouble(configuration["RadioDj:TtsSpeed"], 0.5, 2),
            LlmBaseUri: llmUrl,
            LlmApiKey: configuration["RadioDj:LlmApiKey"]?.Trim(),
            LlmModel: llmModel,
            StationName: stationName,
            Style: style,
            Timeout: TimeSpan.FromSeconds(timeoutSeconds),
            FfmpegPath: string.IsNullOrWhiteSpace(ffmpegPath) ? "ffmpeg" : ffmpegPath,
            MasterAudio: masterAudio,
            Pronunciations: ParsePronunciations(configuration["RadioDj:Pronunciations"]));
    }

    private static Uri? ParseConfiguredUri(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        return uri;
    }

    private static Uri BuildEndpoint(Uri baseUri, string relativePath)
    {
        var normalized = baseUri.AbsoluteUri.TrimEnd('/');
        if (normalized.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            && relativePath.StartsWith("v1/", StringComparison.OrdinalIgnoreCase))
        {
            relativePath = relativePath[3..];
        }
        return new Uri($"{normalized}/{relativePath.TrimStart('/')}");
    }

    private Guid StoreClip(Guid userId, byte[] bytes, string contentType)
    {
        PruneExpiredClips();
        var userClips = clips
            .Where(pair => pair.Value.UserId == userId)
            .OrderBy(pair => pair.Value.CreatedAt)
            .ToArray();
        foreach (var old in userClips.Take(Math.Max(0, userClips.Length - MaxClipsPerUser + 1)))
        {
            clips.TryRemove(old.Key, out _);
        }

        while (clips.Count >= MaxCachedClips)
        {
            var oldest = clips.OrderBy(pair => pair.Value.CreatedAt).FirstOrDefault();
            if (oldest.Key == Guid.Empty)
            {
                break;
            }
            clips.TryRemove(oldest.Key, out _);
        }

        var clipId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        clips[clipId] = new CachedClip(userId, bytes, contentType, now, now.Add(ClipTtl));
        return clipId;
    }

    private void PruneExpiredClips()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in clips)
        {
            if (pair.Value.ExpiresAt <= now)
            {
                clips.TryRemove(pair.Key, out _);
            }
        }
    }

    private sealed record RadioDjConfig(
        bool Enabled,
        Uri? TtsBaseUri,
        string? TtsApiKey,
        string TtsModel,
        string[] TtsVoices,
        double? TtsTemperature,
        double? TtsExaggeration,
        double? TtsCfgWeight,
        double? TtsSpeed,
        Uri? LlmBaseUri,
        string? LlmApiKey,
        string LlmModel,
        string StationName,
        string Style,
        TimeSpan Timeout,
        string FfmpegPath,
        bool MasterAudio,
        IReadOnlyList<KeyValuePair<string, string>> Pronunciations);

    private sealed record TransitionContext(
        string NextTitle,
        string NextArtist,
        string? NextAlbum,
        string? NextGenre,
        int? NextYear,
        string? PreviousTitle,
        string? PreviousArtist,
        int? PreviousYear,
        int PlayCount,
        int? DaysSinceLastPlayed,
        bool IsLiked,
        int? LocalHour,
        string StationName,
        string Bucket);

    private sealed record CachedClip(
        Guid UserId,
        byte[] AudioBytes,
        string ContentType,
        DateTimeOffset CreatedAt,
        DateTimeOffset ExpiresAt);

    private sealed record CustomVoiceReference(byte[] AudioData, string RefText);

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ThinkBlockPattern();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\b(laughs|chuckles|music|jingle|beat|sfx)\b[^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex StageDirectionPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    [GeneratedRegex(@"\s*[\(\[]\s*(feat\.?|ft\.?|featuring|with)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex FeatParenPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,80}$")]
    private static partial Regex SafeVoiceNamePattern();

    [GeneratedRegex(@"\b(feat\.?|ft\.?|featuring)\b", RegexOptions.IgnoreCase)]
    private static partial Regex FeatWordPattern();

    [GeneratedRegex(@"\bvs\.?\b", RegexOptions.IgnoreCase)]
    private static partial Regex VersusPattern();

    [GeneratedRegex(@"\bDJ\b", RegexOptions.IgnoreCase)]
    private static partial Regex DjAcronymPattern();

    [GeneratedRegex(@"\bFM\b", RegexOptions.IgnoreCase)]
    private static partial Regex FmAcronymPattern();

    [GeneratedRegex(@"\bTV\b", RegexOptions.IgnoreCase)]
    private static partial Regex TvAcronymPattern();

    // Case-sensitive on purpose: lowercase "am" is a common English verb and
    // must not turn into "ay emm" in normal DJ sentences.
    [GeneratedRegex(@"\bAM\b")]
    private static partial Regex AmAcronymPattern();

    [GeneratedRegex(@"\$(?<amount>\d[\d,]*(?:\.\d+)?)")]
    private static partial Regex DollarAmountPattern();

    [GeneratedRegex(@"\$")]
    private static partial Regex DollarSignPattern();

    [GeneratedRegex(@"\b24/7\b", RegexOptions.IgnoreCase)]
    private static partial Regex TwentyFourSevenPattern();

    [GeneratedRegex(@"\b(19\d{2}|20\d{2})\b")]
    private static partial Regex YearPattern();
}
