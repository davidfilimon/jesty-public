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
/// Generates short GTA-style radio host transitions between queued tracks using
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
            Label: "Voice 1 · Classic FM",
            StationTag: "Classic FM",
            Description: "Warm FM radio host for classics, throwbacks, and timeless cuts.",
            SampleLine: "You're locked in to Jesty FM — turning the dial back for a timeless classic up next.",
            DefaultKokoroVoice: "am_michael",
            DefaultOpenAiVoice: "onyx",
            Speed: 1.02,
            SystemPrompt:
                "You are a warm, charismatic classic FM radio DJ (think GTA Vice City / Los Santos Rock Radio). " +
                "Keep it smooth, upbeat, and nostalgic."),
        new(
            Id: "street",
            Label: "Voice 2 · Radio Street",
            StationTag: "Radio Street",
            Description: "Laid-back West Coast hip-hop and R&B selector.",
            SampleLine: "Keep the windows down — we got heavy bass and zero skips coming right up.",
            DefaultKokoroVoice: "am_fenrir",
            DefaultOpenAiVoice: "echo",
            Speed: 1.03,
            SystemPrompt:
                "You are a cool, laid-back West Coast hip-hop and R&B radio DJ (think GTA Radio Los Santos). " +
                "Keep it effortless, confident, and streetwise without forcing slang."),
        new(
            Id: "midnight",
            Label: "Voice 3 · Late Night FM",
            StationTag: "Late Night FM",
            Description: "Velvety after-hours host for moody grooves and night drives.",
            SampleLine: "City lights rolling by — let's ease right into the next record on Late Night FM.",
            DefaultKokoroVoice: "af_bella",
            DefaultOpenAiVoice: "nova",
            Speed: 0.97,
            SystemPrompt:
                "You are a smooth, velvety late-night FM radio host (think GTA Non-Stop-Pop / Mirror Park after midnight). " +
                "Keep it intimate, relaxed, and stylish."),
        new(
            Id: "chaotic",
            Label: "Voice 4 · Unhinged FM",
            StationTag: "Unhinged FM",
            Description: "Dry, sarcastic GTA talk-radio host with sharp one-liners.",
            SampleLine: "Look, I don't make the rules, your queue does. Brace yourself, this next one's coming in hot.",
            DefaultKokoroVoice: "bm_george",
            DefaultOpenAiVoice: "fable",
            Speed: 1.04,
            SystemPrompt:
                "You are a dry, witty, deadpan GTA-style radio DJ with light sarcasm and sharp comedic timing. " +
                "Tease the listener's taste playfully, never mean or profane.")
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
                            "Write ONE short spoken radio intro (1 to 2 punchy sentences, maximum 26 words) introducing the next song. " +
                            "Speak directly to the listener as if talking over the opening bars of the song. " +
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
        // --- Voice 1: Classic FM ---
        ("classic", "oldie") =>
        [
            "Here's an oldie that never loses its magic — {artist} with {title}, straight from {year}.",
            "Turning the clock back to {year} on {station}. You already know this one: {artist}, {title}.",
            "Some records age like gold. Here's a timeless {decade} classic from {artist}.",
            "Taking it all the way back to {year} — turn it up for {artist} and {title}."
        ],
        ("classic", "era-jump") =>
        [
            "Now that's a time jump — leaving {prevArtist} behind and heading back to {year} with {artist}.",
            "Switching eras right here on {station}. From {prevArtist} straight into {artist} with {title}.",
            "Only on {station} do we jump straight from {prevArtist} into a {decade} cut from {artist}."
        ],
        ("classic", "throwback") =>
        [
            "A proper {decade} throwback coming up next — {artist} with {title}.",
            "Remember where you were in {year}? Here's {artist} bringing back {title}.",
            "Classic {decade} energy on {station}: here's {title} by {artist}."
        ],
        ("classic", "artist-streak") =>
        [
            "Not done with {artist} just yet — keeping the streak alive with {title}.",
            "Back to back {artist} on {station}. Here comes {title}.",
            "Double dose of {artist} — rolling straight into {title}."
        ],
        ("classic", "rediscovery") =>
        [
            "Been a while since this one hit the speakers — welcome back {artist} with {title}.",
            "Dusting off a gem from your library: {title} by {artist}.",
            "Long time no hear — bringing back {artist} right here on {station}."
        ],
        ("classic", "favorite") =>
        [
            "One of your all-time heavy hitters coming up next — {artist} with {title}.",
            "You never skip this one, and neither do we. Here's {artist}, {title}.",
            "Certified favorite in the rotation — turn up {title} by {artist}."
        ],
        ("classic", "energy-up") =>
        [
            "Time to wake the room up — stepping up the tempo with {artist} and {title}.",
            "Shifting gears into high energy next: here's {artist} with {title}."
        ],
        ("classic", "energy-down") =>
        [
            "Let's bring the pulse down a notch — easing into {title} by {artist}.",
            "Taking a breather right here on {station} with {artist}."
        ],
        ("classic", "late-night") =>
        [
            "Late-night hours on {station}. Keeping you company with {artist} and {title}.",
            "Past midnight and still spinning — here's {title} from {artist}."
        ],
        ("classic", _) =>
        [
            "You're locked in to {station}. Up next, {artist} with {title}.",
            "Keeping the music rolling — here comes {title} by {artist}.",
            "Next up in the mix on {station}: {artist}, {title}.",
            "No commercials, just good records. Here's {artist} with {title}."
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
