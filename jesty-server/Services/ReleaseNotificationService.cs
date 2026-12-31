using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Jesty.Music.Api.Services;

/// <summary>
/// New albums by the artists a listener plays, looked up on Deezer (free, no API
/// key) and cached per artist so the Home badge stays cheap on a Raspberry Pi.
///
/// The artists come from the listening history and likes rather than the library,
/// so a band the listener only streams elsewhere still shows up. A background job
/// refreshes the cache once a day; the endpoint only reads it. The result is
/// informational: nothing is imported, it points at the release.
/// </summary>
public sealed class ReleaseNotificationService(
    MusicDbContext database,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IMemoryCache cache,
    IPushSender pushSender,
    ILogger<ReleaseNotificationService> logger)
{
    private const string HttpClientName = "deezer";
    private const int DefaultWindowDays = 120;
    private const int DefaultMaxArtists = 8;
    private const int DefaultMaxArtistsTotal = 60;
    private const int DefaultCacheHours = 12;
    private const int MaxItems = 40;
    /// <summary>How many days back a listener's very first check may push.</summary>
    private const int FirstPushWindowDays = 7;
    /// <summary>How long a name Deezer could not resolve is not asked about again.</summary>
    private static readonly TimeSpan FailureCache = TimeSpan.FromMinutes(30);
    /// <summary>The background refresh may spend this long on the whole artist set.</summary>
    private static readonly TimeSpan RefreshBudget = TimeSpan.FromMinutes(5);
    private static readonly string[] WantedRecordTypes = ["album", "ep"];

    /// <summary>
    /// Releases newer than the configured window for this listener's top artists,
    /// newest first. It never goes to the network: the daily refresh already did.
    /// </summary>
    public async Task<ReleaseNotification[]> GetForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue("Releases:Enabled", true))
        {
            return [];
        }

        var maxArtists = Math.Clamp(
            configuration.GetValue("Releases:MaxArtists", DefaultMaxArtists), 1, 30);
        var windowDays = Math.Clamp(
            configuration.GetValue("Releases:WindowDays", DefaultWindowDays), 1, 3650);

        var artists = await TopArtistsAsync(userId, maxArtists, cancellationToken);
        return artists.Count == 0 ? [] : Collect(artists, windowDays);
    }

    /// <summary>
    /// The daily job: warm the cache for every listener's top artists, then push the
    /// releases that listener has not been told about yet.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue("Releases:Enabled", true))
        {
            return;
        }

        var maxArtists = Math.Clamp(
            configuration.GetValue("Releases:MaxArtists", DefaultMaxArtists), 1, 30);
        var maxTotal = Math.Clamp(
            configuration.GetValue("Releases:MaxArtistsTotal", DefaultMaxArtistsTotal), 1, 500);
        // The cache must outlive the refresh interval; otherwise the shelf is
        // empty between the previous entries expiring and the next daily run.
        var cacheHours = (int)CacheDuration(configuration).TotalHours;
        var delay = TimeSpan.FromMilliseconds(Math.Clamp(
            configuration.GetValue("Releases:RequestDelayMilliseconds", 250), 0, 5_000));

        var artistsByUser = await AllTopArtistsAsync(maxArtists, cancellationToken);
        var artists = artistsByUser.Values
            .SelectMany(list => list)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxTotal)
            .ToArray();
        if (artists.Length == 0)
        {
            return;
        }

        var client = httpClientFactory.CreateClient(HttpClientName);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(RefreshBudget);
        foreach (var artist in artists)
        {
            await LoadArtistAsync(client, artist, cacheHours, delay, budget.Token);
        }

        await NotifyAsync(artistsByUser, cancellationToken);
    }

    internal static TimeSpan CacheDuration(IConfiguration configuration)
    {
        var refreshHours = Math.Clamp(
            configuration.GetValue("Releases:RefreshHours", 24), 1, 168);
        var configuredHours = Math.Clamp(
            configuration.GetValue("Releases:CacheHours", DefaultCacheHours), 1, 168);
        return TimeSpan.FromHours(Math.Max(configuredHours, refreshHours + 2));
    }

    /// <summary>
    /// The artists this listener plays most, with recent plays weighing more and a
    /// like counting as several plays. Older tastes fade out, so the shelf follows
    /// what the listener is into now.
    /// </summary>
    private async Task<List<string>> TopArtistsAsync(
        Guid userId,
        int limit,
        CancellationToken cancellationToken)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-180);
        var plays = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.PlayedAt >= since && play.Skipped != true)
            .Select(play => new { play.Song.Artist, play.PlayedAt })
            .ToListAsync(cancellationToken);
        var liked = await database.LikedSongs
            .AsNoTracking()
            .Where(like => like.UserId == userId)
            .Select(like => like.Song.Artist)
            .ToListAsync(cancellationToken);

        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        ScorePlays(scores, plays.Select(play => (play.Artist, play.PlayedAt)));
        ScoreLikes(scores, liked);
        return TopArtists(scores, limit);
    }

    /// <summary>Every listener's top artists, so one refresh covers the whole server.</summary>
    private async Task<Dictionary<Guid, List<string>>> AllTopArtistsAsync(
        int perUser,
        CancellationToken cancellationToken)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-180);
        var plays = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.PlayedAt >= since && play.Skipped != true)
            .Select(play => new { play.UserId, play.Song.Artist, play.PlayedAt })
            .ToListAsync(cancellationToken);
        var likes = await database.LikedSongs
            .AsNoTracking()
            .Select(like => new { like.UserId, like.Song.Artist })
            .ToListAsync(cancellationToken);

        var scores = new Dictionary<Guid, Dictionary<string, double>>();
        Dictionary<string, double> For(Guid userId) =>
            scores.TryGetValue(userId, out var existing)
                ? existing
                : scores[userId] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in plays.GroupBy(play => play.UserId))
        {
            ScorePlays(For(group.Key), group.Select(play => (play.Artist, play.PlayedAt)));
        }

        foreach (var group in likes.GroupBy(like => like.UserId))
        {
            ScoreLikes(For(group.Key), group.Select(like => like.Artist));
        }

        return scores.ToDictionary(
            pair => pair.Key,
            pair => TopArtists(pair.Value, perUser));
    }

    private static void ScorePlays(
        Dictionary<string, double> scores,
        IEnumerable<(string? Artist, DateTimeOffset PlayedAt)> plays)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (raw, playedAt) in plays)
        {
            var artist = raw?.Trim();
            if (string.IsNullOrEmpty(artist) || IsPlaceholderArtist(artist))
            {
                continue;
            }

            var ageDays = Math.Max(0, (now - playedAt).TotalDays);
            scores[artist] = scores.GetValueOrDefault(artist) + Math.Pow(0.5, ageDays / 30);
        }
    }

    private static void ScoreLikes(Dictionary<string, double> scores, IEnumerable<string?> liked)
    {
        foreach (var raw in liked)
        {
            var artist = raw?.Trim();
            if (string.IsNullOrEmpty(artist) || IsPlaceholderArtist(artist))
            {
                continue;
            }

            scores[artist] = scores.GetValueOrDefault(artist) + 5;
        }
    }

    private static List<string> TopArtists(Dictionary<string, double> scores, int limit) =>
        scores
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .Select(pair => pair.Key)
            .ToList();

    /// <summary>Reads the cached releases for these artists, newest first.</summary>
    private ReleaseNotification[] Collect(IReadOnlyCollection<string> artists, int windowDays)
    {
        var cutoff = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-windowDays));
        var items = new List<ReleaseNotification>();
        foreach (var artist in artists)
        {
            if (!cache.TryGetValue<IReadOnlyList<ReleaseNotification>>(CacheKey(artist), out var cached)
                || cached is null)
            {
                continue;
            }

            items.AddRange(cached.Where(release =>
                release.ReleaseDate is { } date && date >= cutoff));
        }

        return items
            .Where(release => release.ReleaseDate is not null)
            .GroupBy(release => (release.Artist.ToUpperInvariant(), release.Album.ToUpperInvariant()))
            .Select(group => group.OrderByDescending(release => release.ReleaseDate).First())
            .OrderByDescending(release => release.ReleaseDate)
            .ThenBy(release => release.Artist, StringComparer.OrdinalIgnoreCase)
            .Take(MaxItems)
            .ToArray();
    }

    /// <summary>Pushes the releases each device owner has not been told about yet.</summary>
    private async Task NotifyAsync(
        IReadOnlyDictionary<Guid, List<string>> artistsByUser,
        CancellationToken cancellationToken)
    {
        if (!pushSender.IsConfigured)
        {
            return;
        }

        var devices = await database.PushDevices.ToListAsync(cancellationToken);
        if (devices.Count == 0)
        {
            return;
        }

        var states = await database.ReleaseNotificationStates
            .ToDictionaryAsync(state => state.UserId, cancellationToken);
        var windowDays = Math.Clamp(
            configuration.GetValue("Releases:WindowDays", DefaultWindowDays), 1, 3650);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var notifyFrom = today.AddDays(-FirstPushWindowDays);

        foreach (var group in devices.GroupBy(device => device.UserId))
        {
            if (!artistsByUser.TryGetValue(group.Key, out var artists) || artists.Count == 0)
            {
                continue;
            }

            states.TryGetValue(group.Key, out var state);
            var releases = Collect(artists, windowDays)
                .Where(release => state?.LastNotifiedReleaseDate is { } last
                    ? release.ReleaseDate > last
                    : release.ReleaseDate >= notifyFrom)
                .OrderByDescending(release => release.ReleaseDate)
                .ToArray();
            if (releases.Length == 0)
            {
                continue;
            }

            var title = releases.Length == 1
                ? "New album from an artist you play"
                : $"{releases.Length} new albums from artists you play";
            var body = string.Join(
                "\n",
                releases.Take(3).Select(release => $"{release.Artist} — {release.Album}"));

            foreach (var device in group)
            {
                var result = await pushSender.SendAsync(
                    device.Token, title, body, cancellationToken: cancellationToken);
                if (result == PushSendResult.InvalidToken)
                {
                    database.PushDevices.Remove(device);
                }
            }

            // Never replay these on the next check; also skip back-catalogue releases
            // that a refreshed cache only now revealed.
            var newest = releases[0].ReleaseDate!.Value;
            if (newest < today)
            {
                newest = today;
            }

            if (state is null)
            {
                state = new ReleaseNotificationState
                {
                    UserId = group.Key,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                database.ReleaseNotificationStates.Add(state);
                states[group.Key] = state;
            }

            state.LastNotifiedReleaseDate = newest;
            state.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<ReleaseNotification>> LoadArtistAsync(
        HttpClient client,
        string artist,
        int cacheHours,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        var key = CacheKey(artist);
        if (cache.TryGetValue<IReadOnlyList<ReleaseNotification>>(key, out var cached)
            && cached is not null)
        {
            return cached;
        }

        try
        {
            var artistId = await FindArtistIdAsync(client, artist, delay, cancellationToken);
            if (artistId is null)
            {
                cache.Set(key, Array.Empty<ReleaseNotification>(), FailureCache);
                return [];
            }

            await DelayAsync(delay, cancellationToken);
            var albums = await client.GetFromJsonAsync<DeezerArtistAlbums>(
                $"/artist/{artistId}/albums?limit=50", cancellationToken);
            var releases = (albums?.Data ?? [])
                .Where(album => !string.IsNullOrWhiteSpace(album.Title))
                .Where(album => album.RecordType is null
                    || WantedRecordTypes.Contains(album.RecordType, StringComparer.OrdinalIgnoreCase))
                .Select(album => new ReleaseNotification(
                    artist,
                    album.Title!.Trim(),
                    ParseReleaseDate(album.ReleaseDate),
                    (album.RecordType ?? "album").Trim().ToLowerInvariant(),
                    album.CoverBig ?? album.CoverMedium,
                    album.Link))
                .Where(release => release.ReleaseDate is not null)
                .ToArray();
            cache.Set(key, releases, TimeSpan.FromHours(cacheHours));
            return releases;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The refresh budget ran out; the next run retries this artist.
            return [];
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Could not look up new releases for {Artist}.", artist);
            cache.Set(key, Array.Empty<ReleaseNotification>(), FailureCache);
            return [];
        }
    }

    private async Task<long?> FindArtistIdAsync(
        HttpClient client,
        string artist,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        await DelayAsync(delay, cancellationToken);
        var search = await client.GetFromJsonAsync<DeezerArtistSearch>(
            $"/search/artist?q={Uri.EscapeDataString(artist)}&limit=5", cancellationToken);
        var candidates = search?.Data ?? [];
        // Prefer the exact act over a fuzzy search hit that merely looks similar.
        var match = candidates.FirstOrDefault(candidate => NameMatches(candidate.Name, artist));
        return match?.Id;
    }

    private static string CacheKey(string artist) =>
        $"releases:artist:{artist.ToUpperInvariant()}";

    private static bool NameMatches(string? candidate, string wanted)
    {
        var left = NormalizeName(candidate);
        var right = NormalizeName(wanted);
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        if (left == right)
        {
            return true;
        }

        // "The Beatles" and "Beatles" are the same act.
        return TrimArticle(left) == TrimArticle(right);
    }

    private static string NormalizeName(string? value)
    {
        var words = (value ?? string.Empty)
            .ToLowerInvariant()
            .Replace('&', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => new string(word.Where(char.IsLetterOrDigit).ToArray()))
            .Where(word => word.Length > 0)
            .ToArray();
        return string.Join(' ', words);
    }

    private static string TrimArticle(string name) =>
        name.StartsWith("the ", StringComparison.Ordinal) ? name[4..] : name;

    private static DateOnly? ParseReleaseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateOnly.TryParseExact(
            raw.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            && date.Year > 1
            ? date
            : null;
    }

    private static bool IsPlaceholderArtist(string artist) =>
        artist.Equals("unknown", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("unknown artist", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("various artists", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("va", StringComparison.OrdinalIgnoreCase);

    private static Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        delay > TimeSpan.Zero ? Task.Delay(delay, cancellationToken) : Task.CompletedTask;

    private sealed class DeezerArtistSearch
    {
        public DeezerArtist[]? Data { get; init; }
    }

    private sealed class DeezerArtist
    {
        public long Id { get; init; }
        public string? Name { get; init; }
    }

    private sealed class DeezerArtistAlbums
    {
        public DeezerRelease[]? Data { get; init; }
    }

    private sealed class DeezerRelease
    {
        public string? Title { get; init; }

        [JsonPropertyName("release_date")]
        public string? ReleaseDate { get; init; }

        [JsonPropertyName("record_type")]
        public string? RecordType { get; init; }

        [JsonPropertyName("cover_big")]
        public string? CoverBig { get; init; }

        [JsonPropertyName("cover_medium")]
        public string? CoverMedium { get; init; }

        public string? Link { get; init; }
    }
}
