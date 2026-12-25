using System.Collections.Concurrent;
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
/// Generates short FM radio host transitions between queued tracks using
/// library metadata, listening history, an optional OpenAI-compatible LLM, and
/// an optional OpenAI-compatible TTS backend (such as Kokoro-FastAPI).
/// </summary>
public sealed partial class RadioDjService
{
    public const string TtsHttpClientName = "radio-dj-tts";
    public const string LlmHttpClientName = "radio-dj-llm";
    private const int MaxCachedClips = 48;
    private const int MaxTtsAudioBytes = 2 * 1024 * 1024;
    private const int MaxScriptLength = 260;
    private static readonly TimeSpan ClipTtl = TimeSpan.FromMinutes(5);

    private static readonly IReadOnlyList<VoiceDefinition> VoiceDefinitions =
    [
        new(
            Id: "classic",
            Label: "Voice 1 · Pop FM",
            StationTag: "Pop FM",
            Description: "Lively, upbeat British radio host with playful energy and pop flair.",
            SampleLine: "Oh, turn this one right up! You're listening to Jesty FM, and we've got a huge tune coming up next!",
            DefaultKokoroVoice: "bf_emma",
            DefaultOpenAiVoice: "shimmer",
            Speed: 1.07,
            SystemPrompt:
                "You are a lively, bubbly, witty British female pop radio presenter on a hit FM station. " +
                "Sound genuinely excited, playful, warm, and natural — like a real London FM DJ chatting between tracks."),
        new(
            Id: "street",
            Label: "Voice 2 · Hit Radio",
            StationTag: "Hit Radio",
            Description: "Bright, expressive host with high energy and natural flow.",
            SampleLine: "Don't touch that dial — we are keeping the energy high right here on Jesty FM!",
            DefaultKokoroVoice: "af_heart",
            DefaultOpenAiVoice: "nova",
            Speed: 1.06,
            SystemPrompt:
                "You are a bright, super expressive, charismatic female FM radio host. " +
                "Sound upbeat, natural, conversational, and energetic — never stiff or robotic."),
        new(
            Id: "midnight",
            Label: "Voice 3 · Night Drive",
            StationTag: "Night Drive",
            Description: "Warm, charismatic evening host for smooth vibes and late drives.",
            SampleLine: "City lights flying by — settle in, this next track is pure gold on Jesty FM.",
            DefaultKokoroVoice: "af_bella",
            DefaultOpenAiVoice: "alloy",
            Speed: 1.03,
            SystemPrompt:
                "You are a warm, charming, stylish evening FM radio host with effortless charm and gentle energy. " +
                "Keep it intimate, lively, and human."),
        new(
            Id: "chaotic",
            Label: "Voice 4 · Drive Time",
            StationTag: "Drive Time",
            Description: "Upbeat, quick-witted host with cheeky banter and fast pacing.",
            SampleLine: "Alright, hands on the wheel — your queue just threw a curveball and honestly, I'm here for it!",
            DefaultKokoroVoice: "am_puck",
            DefaultOpenAiVoice: "echo",
            Speed: 1.08,
            SystemPrompt:
                "You are an upbeat, cheeky, quick-witted male drive-time FM radio DJ with playful humor and lively pacing. " +
                "Tease the listener's queue warmly and keep the energy moving, never mean or profane.")
    ];

    private static readonly IReadOnlyDictionary<string, VoiceDefinition> VoiceById =
        VoiceDefinitions.ToDictionary(voice => voice.Id, StringComparer.OrdinalIgnoreCase);

    private readonly IConfiguration configuration;
    private readonly IHttpClientFactory httpClientFactory;
    private readonly ILogger<RadioDjService> logger;
    private readonly ConcurrentDictionary<Guid, CachedClip> clips = new();
    private readonly ConcurrentDictionary<Guid, Queue<int>> recentTemplatesByUser = new();

    public RadioDjService(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<RadioDjService> logger)
    {
        this.configuration = configuration;
        this.httpClientFactory = httpClientFactory;
        this.logger = logger;
    }

    public RadioDjStatusResponse GetStatus()
    {
        var settings = ReadConfig();
        return new RadioDjStatusResponse(
            TtsConfigured: settings.TtsBaseUri is not null,
            LlmConfigured: settings.LlmBaseUri is not null,
            StationName: settings.StationName,
            Voices: VoiceDefinitions
                .Select(voice => new RadioDjVoiceProfile(
                    voice.Id,
                    voice.Label,
                    voice.StationTag,
                    voice.Description,
                    voice.SampleLine.Replace("Jesty FM", settings.StationName, StringComparison.Ordinal)))
                .ToArray());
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
        contentType = "audio/mpeg";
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

        var settings = ReadConfig();
        var voice = ResolveVoice(request.Voice);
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

        var (script, usedLlm) = await CreateScriptAsync(userId, voice, context, settings, cancellationToken);
        return await SynthesizeAndRespondAsync(userId, voice, script, usedLlm, settings, cancellationToken);
    }

    public async Task<RadioDjIntroResponse> GeneratePreviewAsync(
        Guid userId,
        RadioDjPreviewRequest request,
        MusicDbContext database,
        CancellationToken cancellationToken)
    {
        var settings = ReadConfig();
        var voice = ResolveVoice(request.Voice);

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
            (script, usedLlm) = await CreateScriptAsync(userId, voice, context, settings, cancellationToken);
        }
        else
        {
            script = voice.SampleLine.Replace("Jesty FM", settings.StationName, StringComparison.Ordinal);
        }

        return await SynthesizeAndRespondAsync(userId, voice, script, usedLlm, settings, cancellationToken);
    }

    private async Task<RadioDjIntroResponse> SynthesizeAndRespondAsync(
        Guid userId,
        VoiceDefinition voice,
        string script,
        bool usedLlm,
        RadioDjConfig settings,
        CancellationToken cancellationToken)
    {
        if (settings.TtsBaseUri is not null)
        {
            var synthesized = await TrySynthesizeAudioAsync(script, voice, settings, cancellationToken);
            if (synthesized is not null)
            {
                var clipId = StoreClip(userId, synthesized.Value.Bytes, synthesized.Value.ContentType);
                return new RadioDjIntroResponse(
                    Script: script,
                    Voice: voice.Id,
                    VoiceLabel: voice.Label,
                    UsedLlm: usedLlm,
                    HasAudio: true,
                    ClipId: clipId,
                    AudioUrl: $"/api/radio-dj/clips/{clipId}");
            }
        }

        return new RadioDjIntroResponse(
            Script: script,
            Voice: voice.Id,
            VoiceLabel: voice.Label,
            UsedLlm: usedLlm,
            HasAudio: false,
            ClipId: null,
            AudioUrl: null);
    }

    private async Task<(string Script, bool UsedLlm)> CreateScriptAsync(
        Guid userId,
        VoiceDefinition voice,
        TransitionContext context,
        RadioDjConfig settings,
        CancellationToken cancellationToken)
    {
        if (settings.LlmBaseUri is not null)
        {
            var llmLine = await TryGenerateLlmScriptAsync(voice, context, settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(llmLine))
            {
                return (llmLine, true);
            }
        }

        return (BuildTemplateScript(userId, voice, context), false);
    }

    private async Task<string?> TryGenerateLlmScriptAsync(
        VoiceDefinition voice,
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
            var payload = new
            {
                model = settings.LlmModel,
                temperature = 0.9,
                max_tokens = 80,
                messages = new object[]
                {
                    new
                    {
                        role = "system",
                        content =
                            $"{voice.SystemPrompt} " +
                            $"Station name: {context.StationName}. " +
                            "Write ONE short, lively spoken radio intro (1 to 2 punchy sentences, maximum 26 words) introducing the next song. " +
                            "Speak directly to the listener with natural energy and rhythm as if talking over the opening bars of the song. " +
                            "Use natural punctuation like exclamation marks or commas for lively delivery. " +
                            "Output ONLY the spoken words: no quotation marks, no stage directions, no brackets, no emojis, no hashtags."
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
        VoiceDefinition voice,
        RadioDjConfig settings,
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

            var ttsVoice = ResolveExternalVoiceName(voice, settings);
            var payload = new
            {
                model = settings.TtsModel,
                input = script,
                voice = ttsVoice,
                response_format = "mp3",
                speed = voice.Speed
            };
            message.Content = JsonContent.Create(payload);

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
                contentType = "audio/mpeg";
            }

            return (buffer.ToArray(), contentType);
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

        // Remove reasoning tags (e.g. <think>...</think>), stage directions (*laughs*, [music]), and quotes.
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

    private string BuildTemplateScript(Guid userId, VoiceDefinition voice, TransitionContext context)
    {
        var templates = TemplatesFor(voice.Id, context.Bucket);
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

    private static string[] TemplatesFor(string voiceId, string bucket) => (voiceId, bucket) switch
    {
        // --- Voice 1: Pop FM (lively British pop host) ---
        ("classic", "oldie") =>
        [
            "Oh, here's an absolute classic from {year}! Turn it right up for {artist} with {title}!",
            "Wait a second, we're taking it all the way back to {year} on {station}! You know every word to this one — {artist}, {title}!",
            "Here's an oldie that still owns the dance floor! Straight from the {decade}, it's {artist} with {title}!",
            "You can't beat a proper {decade} banger! Let's hear it for {artist} and {title}!"
        ],
        ("classic", "era-jump") =>
        [
            "Ooh, what a switch-up! Leaving {prevArtist} behind and jumping straight back to {year} with {artist}!",
            "Love a good time jump on {station}! From {prevArtist} right into {artist} with {title}!",
            "Hold on, we're switching decades right now — goodbye {prevArtist}, hello {artist}!"
        ],
        ("classic", "throwback") =>
        [
            "Yes! A proper {decade} throwback coming right up — {artist} with {title}!",
            "Take me straight back to {year}! Here's {artist} bringing back {title} on {station}!",
            "Pure {decade} magic right here — turn it up for {title} by {artist}!"
        ],
        ("classic", "artist-streak") =>
        [
            "Not done with {artist} yet, and honestly why would we be? Here comes {title}!",
            "Back to back {artist} on {station}! Let's keep it going with {title}!",
            "Double {artist} energy right now — rolling straight into {title}!"
        ],
        ("classic", "rediscovery") =>
        [
            "Oh! Where has this one been hiding? Welcome back {artist} with {title}!",
            "Dusting off a total gem from your library — it's {title} by {artist}!",
            "Long time no hear! So good to have {artist} back on {station}!"
        ],
        ("classic", "favorite") =>
        [
            "Oh, we both know this one's your favorite! Volume up for {artist} with {title}!",
            "Zero chance you're skipping this — here comes {artist}, {title}!",
            "Certified favorite in the mix! Let's sing along to {title} by {artist}!"
        ],
        ("classic", "energy-up") =>
        [
            "Alright, time to wake everybody up! Stepping up the tempo with {artist} and {title}!",
            "Let's turn this party all the way up — here comes {artist} with {title}!"
        ],
        ("classic", "energy-down") =>
        [
            "Catch your breath for a second — we're gliding right into {title} by {artist}.",
            "Taking it nice and breezy on {station} with {artist}!"
        ],
        ("classic", "late-night") =>
        [
            "Still awake? Good, because {station} isn't slowing down — here's {artist} with {title}!",
            "Late-night vibes and great tunes — spinning {title} from {artist}!"
        ],
        ("classic", _) =>
        [
            "You're locked in to {station}, and oh, I love this next one — {artist} with {title}!",
            "Keep the good times rolling! Up next, it's {title} by {artist}!",
            "No ads, just nonstop bangers on {station} — here's {artist}, {title}!",
            "Don't go anywhere! Coming right up, {artist} with {title}!"
        ],

        // --- Voice 2: Radio Street ---
        ("street", "oldie") =>
        [
            "Hold up, gotta pay respect to a true classic — {artist} from {year}, {title}.",
            "Taking it way back to the {decade} right now. Real ones know {artist} — {title}.",
            "Here's an oldie that still hits harder than half the new stuff: {artist}, {title}."
        ],
        ("street", "era-jump") =>
        [
            "Switching lanes real quick — from {prevArtist} straight back to {year} with {artist}.",
            "Plot twist on {station}: leaving {prevArtist} and dropping {artist} next."
        ],
        ("street", "throwback") =>
        [
            "Throwback alert from {year} — {artist} with {title}, run it back.",
            "Pulling one straight out of the {decade} vault: {artist}, {title}."
        ],
        ("street", "artist-streak") =>
        [
            "Two in a row from {artist}, we ain't switching up yet. Here's {title}.",
            "{artist} staying on the aux — rolling straight into {title}."
        ],
        ("street", "rediscovery") =>
        [
            "Haven't spun this in a minute — bringing {artist} back with {title}.",
            "Pulling a sleeper back out of the crate: {artist}, {title}."
        ],
        ("street", "favorite") =>
        [
            "Yeah, this is your anthem right here — {artist} with {title}, turn the bass up.",
            "Heavy rotation certified. Here comes {artist}, {title}."
        ],
        ("street", "energy-up") =>
        [
            "Windows down, volume up — {artist} is about to set it off with {title}.",
            "Enough chilling, let's turn it up with {artist} and {title}."
        ],
        ("street", "energy-down") =>
        [
            "Slowing the ride down for a minute — smooth one from {artist}, {title}.",
            "Cruising pace now on {station}. Here's {artist} with {title}."
        ],
        ("street", "late-night") =>
        [
            "Late-night drive music on {station}. Riding out with {artist} and {title}.",
            "After-hours rotation — {artist} coming through with {title}."
        ],
        ("street", _) =>
        [
            "Zero skips on {station}. Next up we got {artist} with {title}.",
            "Keeping the vibe right — here comes {artist}, {title}.",
            "Next in the queue, {artist} dropping {title}.",
            "Locked in with {station} — let {title} by {artist} ride."
        ],

        // --- Voice 3: Late Night FM ---
        ("midnight", "oldie") =>
        [
            "A timeless {decade} gem slipping into the night — {artist} with {title}.",
            "Here's an oldie from {year} that still glows in the dark: {artist}, {title}.",
            "Softening the dial back to {year} — let {artist} take it from here."
        ],
        ("midnight", "era-jump") =>
        [
            "Drifting across decades — from {prevArtist} right into {artist} and {title}.",
            "A quiet leap back to {year} on {station}: here's {artist}."
        ],
        ("midnight", "throwback") =>
        [
            "A little {decade} nostalgia for the moment — {title} by {artist}.",
            "Remember {year}? Slipping back there with {artist} and {title}."
        ],
        ("midnight", "artist-streak") =>
        [
            "Staying in {artist}'s world a little longer — here's {title}.",
            "One more from {artist} before we move on: {title}."
        ],
        ("midnight", "rediscovery") =>
        [
            "A familiar ghost from your library — it's been a while since {title} by {artist}.",
            "Rediscovering a quiet favorite tonight: {artist} with {title}."
        ],
        ("midnight", "favorite") =>
        [
            "One you always come back to — easing into {title} by {artist}.",
            "Your comfort track is up next on {station}: {artist}, {title}."
        ],
        ("midnight", "energy-up") =>
        [
            "Letting the pulse rise just a little — here's {artist} with {title}.",
            "Picking up the glow on {station}: {artist}, {title}."
        ],
        ("midnight", "energy-down") =>
        [
            "Exhale and settle in — {artist} is up next with {title}.",
            "Turning the lights low for {title} by {artist}."
        ],
        ("midnight", "late-night") =>
        [
            "For everyone still awake out there — {artist} with {title} on {station}.",
            "City lights and quiet streets. Here's {title} by {artist}."
        ],
        ("midnight", _) =>
        [
            "Drifting into the next track on {station} — {artist} with {title}.",
            "Smooth transition right into {title} by {artist}.",
            "Letting the night breathe with {artist} next.",
            "Stay right where you are — here's {artist} with {title}."
        ],

        // --- Voice 4: Unhinged FM ---
        ("chaotic", "oldie") =>
        [
            "Oh, look at you getting cultured — here's an oldie from {year}, {artist} with {title}.",
            "Breaking out the {decade} antiques. Don't pretend you don't know every word to {title} by {artist}.",
            "Certified dinosaur track from {year}, and honestly it still beats today's charts. Here's {artist}."
        ],
        ("chaotic", "era-jump") =>
        [
            "Emotional whiplash incoming: going straight from {prevArtist} to {artist} from {year}. Respect.",
            "Your queue has zero chill — leaving {prevArtist} and teleporting straight into {artist}."
        ],
        ("chaotic", "throwback") =>
        [
            "Time to feel old — this {artist} track dropped in {year}. Here's {title}.",
            "Ah yes, the {decade}. Simpler times, questionable haircuts, great music: {artist}, {title}."
        ],
        ("chaotic", "artist-streak") =>
        [
            "Another {artist} track? At this point we should rename the station. Here's {title}.",
            "Look, I'm not judging the {artist} obsession, I'm enabling it. Up next: {title}."
        ],
        ("chaotic", "rediscovery") =>
        [
            "Remember this song? Clearly not, it's been gathering dust in your library. Welcome back, {artist}.",
            "Digging deep into the forgotten archives for {title} by {artist}."
        ],
        ("chaotic", "favorite") =>
        [
            "Surprise, surprise, {title} by {artist} again. Fine, I'll allow it because it slaps.",
            "Your most predictable guilty pleasure is back — {artist} with {title}."
        ],
        ("chaotic", "energy-up") =>
        [
            "Alright, nap time's over — {artist} is kicking the door down with {title}.",
            "Hold onto your steering wheel, we're cranking it up with {artist}."
        ],
        ("chaotic", "energy-down") =>
        [
            "Deep breath, let's calm down before somebody gets a speeding ticket. Here's {artist} with {title}.",
            "Cooling off the chaos for three minutes with {artist}."
        ],
        ("chaotic", "late-night") =>
        [
            "Still awake? Bad life choices make great playlists. Here's {artist} with {title}.",
            "Welcome to the insomnia hour on {station}. Up next: {artist}, {title}."
        ],
        ("chaotic", _) =>
        [
            "I don't make the rules, your queue does. Up next on {station}: {artist} with {title}.",
            "No ads, no small talk — well, except me. Here's {artist} with {title}.",
            "Buckle up, next in the pipeline is {title} by {artist}.",
            "You're still listening to {station}, which says a lot about both of us. Here's {artist}."
        ],

        _ =>
        [
            "You're locked in to {station}. Up next, {artist} with {title}."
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

        // Strip trailing parenthetical credits like "(feat. ...)" so TTS reads the title naturally.
        var cleaned = FeatParenPattern().Replace(title, string.Empty).Trim();
        return cleaned.Length > 0 ? cleaned : title.Trim();
    }

    private static VoiceDefinition ResolveVoice(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id) && VoiceById.TryGetValue(id.Trim(), out var match))
        {
            return match;
        }
        return VoiceDefinitions[0];
    }

    private string ResolveExternalVoiceName(VoiceDefinition voice, RadioDjConfig settings)
    {
        var overrideName = configuration[$"RadioDj:VoiceMap:{voice.Id}"]?.Trim();
        if (!string.IsNullOrWhiteSpace(overrideName))
        {
            return overrideName;
        }

        if (settings.TtsBaseUri is not null
            && settings.TtsBaseUri.Host.Contains("openai.com", StringComparison.OrdinalIgnoreCase))
        {
            return voice.DefaultOpenAiVoice;
        }

        return voice.DefaultKokoroVoice;
    }

    private RadioDjConfig ReadConfig()
    {
        var ttsUrl = ParseConfiguredUri(configuration["RadioDj:TtsUrl"]);
        var llmUrl = ParseConfiguredUri(configuration["RadioDj:LlmUrl"]);
        var ttsModel = configuration["RadioDj:TtsModel"]?.Trim();
        if (string.IsNullOrWhiteSpace(ttsModel))
        {
            ttsModel = ttsUrl is not null && ttsUrl.Host.Contains("openai.com", StringComparison.OrdinalIgnoreCase)
                ? "tts-1"
                : "kokoro";
        }

        var llmModel = configuration["RadioDj:LlmModel"]?.Trim();
        if (string.IsNullOrWhiteSpace(llmModel))
        {
            llmModel = "llama3.2:3b";
        }

        var stationName = configuration["RadioDj:StationName"]?.Trim();
        if (string.IsNullOrWhiteSpace(stationName))
        {
            stationName = "Jesty FM";
        }

        var timeoutSeconds = configuration.GetValue<int?>("RadioDj:TimeoutSeconds") ?? 20;
        timeoutSeconds = Math.Clamp(timeoutSeconds, 3, 60);

        return new RadioDjConfig(
            TtsBaseUri: ttsUrl,
            TtsApiKey: configuration["RadioDj:TtsApiKey"]?.Trim(),
            TtsModel: ttsModel,
            LlmBaseUri: llmUrl,
            LlmApiKey: configuration["RadioDj:LlmApiKey"]?.Trim(),
            LlmModel: llmModel,
            StationName: stationName,
            Timeout: TimeSpan.FromSeconds(timeoutSeconds));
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

    private sealed record VoiceDefinition(
        string Id,
        string Label,
        string StationTag,
        string Description,
        string SampleLine,
        string DefaultKokoroVoice,
        string DefaultOpenAiVoice,
        double Speed,
        string SystemPrompt);

    private sealed record RadioDjConfig(
        Uri? TtsBaseUri,
        string? TtsApiKey,
        string TtsModel,
        Uri? LlmBaseUri,
        string? LlmApiKey,
        string LlmModel,
        string StationName,
        TimeSpan Timeout);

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

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ThinkBlockPattern();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\b(laughs|chuckles|music|jingle|beat|sfx)\b[^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex StageDirectionPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    [GeneratedRegex(@"\s*[\(\[]\s*(feat\.?|ft\.?|featuring|with)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex FeatParenPattern();
}
