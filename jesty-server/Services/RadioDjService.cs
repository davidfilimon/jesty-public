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
    private const int MaxCachedClips = 48;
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
            Voice: settings.TtsVoice,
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
            var trimmedVoice = request.Voice.Trim();
            if (trimmedVoice.Length == 0)
            {
                document.RadioDjVoice = null;
            }
            else if (!SafeVoiceNamePattern().IsMatch(trimmedVoice))
            {
                throw new ArgumentException("Voice filename may only contain letters, digits, dots, underscores, and hyphens.");
            }
            else
            {
                document.RadioDjVoice = trimmedVoice;
            }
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
                Voice: settings.TtsVoice,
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
        return await SynthesizeAndRespondAsync(userId, script, usedLlm, settings, cancellationToken);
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
                Voice: settings.TtsVoice,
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

        return await SynthesizeAndRespondAsync(userId, script, usedLlm, settings, cancellationToken);
    }

    private async Task<RadioDjIntroResponse> SynthesizeAndRespondAsync(
        Guid userId,
        string script,
        bool usedLlm,
        RadioDjConfig settings,
        CancellationToken cancellationToken)
    {
        var synthesized = await TrySynthesizeAudioAsync(script, settings, cancellationToken);
        if (synthesized is not null)
        {
            var clipId = StoreClip(userId, synthesized.Value.Bytes, synthesized.Value.ContentType);
            return new RadioDjIntroResponse(
                Script: script,
                Voice: settings.TtsVoice,
                VoiceLabel: settings.StationName,
                UsedLlm: usedLlm,
                HasAudio: true,
                ClipId: clipId,
                AudioUrl: $"/api/radio-dj/clips/{clipId}");
        }

        return new RadioDjIntroResponse(
            Script: script,
            Voice: settings.TtsVoice,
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
            var llmLine = await TryGenerateLlmScriptAsync(context, settings, cancellationToken);
            if (!string.IsNullOrWhiteSpace(llmLine))
            {
                return (llmLine, true);
            }
        }

        return (BuildTemplateScript(userId, context), false);
    }

    private async Task<string?> TryGenerateLlmScriptAsync(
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
                max_tokens = 140,
                messages = new object[]
                {
                    new
                    {
                        role = "system",
                        content =
                            $"{HostSystemPrompt} " +
                            $"Station name: {context.StationName}. " +
                            "Write an electric, playful, spontaneous live FM radio break (2 to 3 lively sentences, around 30 to 46 words) bridging from the last track into the next song. " +
                            "Start with a fun natural reaction (like 'Oh wait!', 'Yes!', 'Hold everything!', or 'Okay, hear me out!'), tease the mood, era, or listening habit, and hype up the next artist and track with huge energy. " +
                            "Avoid generic corporate filler like 'hope you are having a great day'. Use exclamation marks, dashes, and short punchy phrases so it sounds super alive when spoken. " +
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

            var payload = new
            {
                model = settings.TtsModel,
                input = script,
                voice = settings.TtsVoice,
                response_format = "wav"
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
                contentType = "audio/wav";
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
        return cleaned.Length > 0 ? cleaned : title.Trim();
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

        var ttsVoice = !string.IsNullOrWhiteSpace(setup?.RadioDjVoice)
            ? setup.RadioDjVoice.Trim()
            : configuration["RadioDj:TtsVoice"]?.Trim();
        if (string.IsNullOrWhiteSpace(ttsVoice))
        {
            ttsVoice = DefaultTtsVoice;
        }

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

        return new RadioDjConfig(
            Enabled: enabled,
            TtsBaseUri: ttsUrl,
            TtsApiKey: configuration["RadioDj:TtsApiKey"]?.Trim(),
            TtsModel: ttsModel,
            TtsVoice: ttsVoice,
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

    private sealed record RadioDjConfig(
        bool Enabled,
        Uri? TtsBaseUri,
        string? TtsApiKey,
        string TtsModel,
        string TtsVoice,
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

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,80}$")]
    private static partial Regex SafeVoiceNamePattern();
}
