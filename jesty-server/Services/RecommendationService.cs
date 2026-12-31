using System.Text;
using System.Text.RegularExpressions;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Recommendations for a small, local library. There is no external catalogue, so the signal
/// comes from four places: what the listener likes/plays (artist and album affinity),
/// which songs sit together in playlists (co-occurrence), what similar listeners on this
/// server like, and how much a track sounds like the music the listener already plays.
/// Everything is scored in memory and each result carries a human-readable reason.
/// </summary>
/// <remarks>
/// The same service owns the listening log: a play starts a row and the client completes
/// it with the outcome, so the data needed to evaluate the recommendations is captured
/// even when the listener never finishes the track.
/// </remarks>
public sealed class RecommendationService(
    MusicDbContext database,
    IMemoryCache? cache = null,
    ScrobbleQueue? scrobbles = null,
    ArtistOriginLookupService? origins = null,
    TasteProfileService? tastes = null)
{
    /// <summary>How many tracks the shelf asks for; the five presets share it.</summary>
    private const int RecommendationCount = 12;
    private const int MaxRecommendationCount = 50;
    private const int MaxExcluded = 500;
    private const int RecentCount = 12;
    private const int MaxAlbumRecommendations = 8;
    /// <summary>Share of the Home shelf reserved for artists the listener barely plays.</summary>
    private const int ExploreSlots = 4;
    /// <summary>One radio pick in this many is a pure-explore track.</summary>
    private const int RadioExploreEvery = 4;
    private const double HomeSamplingTemperature = 0.6;
    private const double RadioSamplingTemperature = 0.5;
    /// <summary>How long a Home impression is remembered for the refresh cooldown.</summary>
    private static readonly TimeSpan ImpressionWindow = TimeSpan.FromHours(72);
    /// <summary>Score factor for a track shown twice but never played.</summary>
    private const double ImpressionDecay = 0.55;
    private static readonly object ImpressionGate = new();
    /// <summary>The presets blended into the one Home shelf; the order sets its rhythm.</summary>
    private static readonly string[] HomePresets =
        ["for-you", "right-now", "rediscover", "deep-cuts", "fresh"];
    /// <summary>How many tracks the "listeners like you" shelf asks for.</summary>
    private const int CommunityCount = 10;
    /// <summary>How much of other listeners' history one shelf may read.</summary>
    private const int CommunityPlayLimit = 20_000;
    /// <summary>Older listening habits say less about what the server is into now.</summary>
    private static readonly TimeSpan CommunityWindow = TimeSpan.FromDays(180);
    /// <summary>A play counts once this many seconds or half the track were heard, whichever is shorter.</summary>
    private const int CompletionSeconds = 30;
    private const int MaxListenedSeconds = 86_400;

    public async Task<bool> RecordPlayAsync(
        Guid userId,
        Guid songId,
        PlayStartRequest? context = null,
        CancellationToken cancellationToken = default)
    {
        var song = await database.Songs
            .AsNoTracking()
            .Where(candidate => candidate.Id == songId)
            .Select(candidate => new { candidate.DurationSeconds })
            .FirstOrDefaultAsync(cancellationToken);
        if (song is null)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var sessionId = context?.SessionId;
        // A client replaying the same song within seconds (reconnects, double clicks)
        // counts once. The session id comes from the client, so it must not be the
        // thing that unlocks a replay burst inside the same 20 seconds.
        var recentlyRecorded = await database.PlayEvents.AnyAsync(
            play => play.UserId == userId
                && play.SongId == songId
                && play.PlayedAt > now.AddSeconds(-20),
            cancellationToken);
        if (recentlyRecorded)
        {
            return true;
        }

        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = songId,
            PlayedAt = now,
            SessionId = sessionId,
            Source = NormalizeToken(context?.Source),
            SourceId = context?.SourceId,
            RecommendationReason = NormalizeText(context?.RecommendationReason, 300),
            RecommendationRank = context?.RecommendationRank is >= 0 ? context.RecommendationRank : null,
            Device = NormalizeToken(context?.Device),
            DurationSeconds = song.DurationSeconds
        });
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Completes the play that is still open for this user and song. The completion
    /// flag is derived from the seconds heard when the duration is known, so a client
    /// cannot report a four second listen as completed.
    /// </summary>
    public async Task<bool> RecordResultAsync(
        Guid userId,
        Guid songId,
        PlayResultRequest? result,
        CancellationToken cancellationToken = default)
    {
        if (result is null)
        {
            return false;
        }

        var query = database.PlayEvents
            .Where(play => play.UserId == userId && play.SongId == songId && play.Completed == null);
        if (result.SessionId is { } sessionId)
        {
            query = query.Where(play => play.SessionId == sessionId);
        }

        var play = await query
            .OrderByDescending(play => play.PlayedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (play is null)
        {
            return false;
        }

        var listened = Math.Clamp(result.ListenedSeconds, 0, MaxListenedSeconds);
        play.EndedAt = DateTimeOffset.UtcNow;
        play.ListenedSeconds = listened;
        if (play.DurationSeconds is > 0 and var duration)
        {
            var threshold = Math.Min(CompletionSeconds, Math.Ceiling(duration / 2.0));
            play.Completed = listened >= threshold;
            play.Skipped = !play.Completed;
        }
        else
        {
            play.Completed = result.Completed;
            play.Skipped = result.Skipped;
        }

        await database.SaveChangesAsync(cancellationToken);

        if (play.Completed == true && scrobbles is not null)
        {
            var song = await database.Songs
                .AsNoTracking()
                .Where(candidate => candidate.Id == songId)
                .Select(candidate => new { candidate.Title, candidate.Artist, candidate.Album })
                .FirstOrDefaultAsync(cancellationToken);
            var token = await database.Users
                .AsNoTracking()
                .Where(candidate => candidate.Id == userId)
                .Select(candidate => candidate.ListenBrainzToken)
                .FirstOrDefaultAsync(cancellationToken);
            if (song is not null && !string.IsNullOrWhiteSpace(token))
            {
                scrobbles.Enqueue(new ScrobbleRequest(
                    userId,
                    token.Trim(),
                    string.IsNullOrWhiteSpace(song.Artist) ? "Unknown artist" : song.Artist,
                    song.Title,
                    song.Album,
                    play.PlayedAt,
                    play.DurationSeconds));
            }
        }

        return true;
    }

    private static string? NormalizeToken(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > 32 ? trimmed[..32] : trimmed;
    }

    private static string? NormalizeText(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    public async Task<HomeData> GetHomeAsync(
        Guid userId,
        RecommendationFilters? filters = null,
        CancellationToken cancellationToken = default,
        string? refresh = null)
    {
        var normalized = NormalizeFilters(filters);
        var now = DateTimeOffset.UtcNow;
        var songs = await database.Songs.AsNoTracking().ToListAsync(cancellationToken);
        var songsById = songs.ToDictionary(song => song.Id);

        // The snapshot is the same input the offline evaluator uses, built from the
        // current data (asOf = now). Home needs the whole listening history for
        // presets such as rediscover and time-of-day affinity.
        var snapshot = await LoadSnapshotAsync(userId, playLimit: 2000, songs, cancellationToken);
        var options = HomeOptions(userId, now, refresh);
        var multipliers = ImpressionMultipliers(userId, snapshot, now);
        // The listener no longer picks a preset: the shelf blends a few tracks from
        // every preset and keeps the reason each one was chosen for. An explicit
        // preset (radio filters, older clients, tests) still returns that ranking.
        var recommended = normalized.Preset == "for-you"
            ? BlendPresets(userId, snapshot, normalized, songsById, now, options, multipliers)
            : RecommendationCore
                .Rank(
                    userId,
                    snapshot,
                    now,
                    normalized,
                    RecommendationCount,
                    excluded: null,
                    options: options,
                    scoreMultipliers: multipliers)
                .Where(result => songsById.ContainsKey(result.SongId))
                .Select(result => new Recommendation(songsById[result.SongId], result.Reason))
                .ToArray();
        // Remember what the shelf showed, so a track that keeps coming back without
        // being played can cool down for a few days.
        RecordImpressions(userId, recommended.Select(item => item.Song.Id), now);
        var community = await CommunityAsync(userId, snapshot, songsById, normalized, cancellationToken);

        var recentlyPlayed = snapshot.Plays
            .Select(play => play.SongId)
            .Distinct()
            .Where(songsById.ContainsKey)
            .Take(RecentCount)
            .Select(id => songsById[id])
            .ToArray();
        var genres = songs
            .Select(song => song.Genre?.Trim())
            .Where(genre => !string.IsNullOrEmpty(genre) && !GenreTags.IsPlaceholder(genre))
            .Select(genre => genre!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(genre => genre, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var years = songs
            .Where(song => song.Year is not null)
            .Select(song => song.Year!.Value)
            .ToArray();
        var origins = songs
            .Select(song => OriginFamilies.EffectiveGroup(song.Country, song.Genre))
            .Where(origin => !string.IsNullOrEmpty(origin))
            .Select(origin => origin!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(origin => origin, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var dailyMixes = BuildDailyMixes(userId, snapshot, songsById, now);
        var recentlyAdded = songs
            .OrderByDescending(song => song.IndexedAt)
            .Take(12)
            .ToArray();
        var originLabels = origins.ToDictionary(
            origin => origin,
            origin => TasteProfileService.OriginLabel(origin),
            StringComparer.OrdinalIgnoreCase);
        return new HomeData(
            recommended,
            recentlyPlayed,
            BuildAlbumRecommendations(recommended, songs),
            genres,
            years.Length > 0 ? years.Min() : null,
            years.Length > 0 ? years.Max() : null,
            snapshot.Features.Count,
            community,
            origins,
            dailyMixes,
            recentlyAdded,
            originLabels);
    }

    private const int DailyMixSize = 20;

    /// <summary>
    /// Builds a few fresh mixes for the day from the listener's recent genres,
    /// languages and tastes. The order is deterministic for one calendar day and
    /// changes the next day, so Home does not shuffle on every re-render.
    /// </summary>
    private DailyMix[] BuildDailyMixes(
        Guid userId,
        RecommendationSnapshot snapshot,
        IReadOnlyDictionary<Guid, Song> songsById,
        DateTimeOffset now)
    {
        var snapshotSongs = snapshot.Songs
            .Where(song => songsById.ContainsKey(song.Id))
            .ToDictionary(song => song.Id, song => song);
        if (snapshotSongs.Count == 0)
        {
            return [];
        }

        var genreScores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var originScores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        void Add(Dictionary<string, double> scores, string? key, double value)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }

            scores[key] = scores.GetValueOrDefault(key) + value;
        }

        var cutoff = now.AddDays(-90);
        foreach (var play in snapshot.Plays)
        {
            if (play.PlayedAt < cutoff || !snapshotSongs.TryGetValue(play.SongId, out var song))
            {
                continue;
            }

            var weight = play.Skipped == true ? 0.2 : play.Completed == true ? 1.5 : 1.0;
            Add(genreScores, GenreFamilies.Of(song.Genre), weight);
            Add(originScores, OriginFamilies.EffectiveGroup(song.Country, song.Genre), weight);
        }

        foreach (var like in snapshot.Likes)
        {
            if (!snapshotSongs.TryGetValue(like.SongId, out var song))
            {
                continue;
            }

            Add(genreScores, GenreFamilies.Of(song.Genre), 3);
            Add(originScores, OriginFamilies.EffectiveGroup(song.Country, song.Genre), 3);
        }

        foreach (var feedback in snapshot.Feedback)
        {
            if (!snapshotSongs.TryGetValue(feedback.SongId, out var song))
            {
                continue;
            }

            var weight = feedback.Kind == "more" ? 2 : feedback.Kind == "less" ? -1 : 0;
            Add(genreScores, GenreFamilies.Of(song.Genre), weight);
            Add(originScores, OriginFamilies.EffectiveGroup(song.Country, song.Genre), weight);
        }

        // A new listener has no history yet; a small library-count nudge still
        // gives them useful mixes from whatever genres the server carries.
        foreach (var group in snapshotSongs.Values
            .Select(song => GenreFamilies.Of(song.Genre))
            .Where(genre => !string.IsNullOrEmpty(genre))
            .GroupBy(genre => genre!, StringComparer.OrdinalIgnoreCase))
        {
            Add(genreScores, group.Key, group.Count() * 0.01);
        }

        foreach (var group in snapshotSongs.Values
            .Select(song => OriginFamilies.EffectiveGroup(song.Country, song.Genre))
            .Where(origin => !string.IsNullOrEmpty(origin))
            .GroupBy(origin => origin!, StringComparer.OrdinalIgnoreCase))
        {
            Add(originScores, group.Key, group.Count() * 0.01);
        }

        var day = now.UtcDateTime.ToString("yyyy-MM-dd");
        var mixes = new List<DailyMix>();
        foreach (var (family, _) in genreScores
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(3))
        {
            var candidates = snapshotSongs.Values
                .Where(song => string.Equals(
                    GenreFamilies.Of(song.Genre),
                    family,
                    StringComparison.OrdinalIgnoreCase))
                .Select(song => songsById[song.Id])
                .ToList();
            var picked = DailyOrder(userId, day, $"genre:{family}", candidates)
                .Take(DailyMixSize)
                .ToArray();
            if (picked.Length < 3)
            {
                continue;
            }

            mixes.Add(new DailyMix(
                $"genre:{family}",
                $"{TasteProfileService.GenreLabel(family)} mix",
                $"Fresh {TasteProfileService.GenreLabel(family)} picks for today",
                picked));
        }

        foreach (var (origin, _) in originScores
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(1))
        {
            var candidates = snapshotSongs.Values
                .Where(song => string.Equals(
                    OriginFamilies.EffectiveGroup(song.Country, song.Genre),
                    origin,
                    StringComparison.OrdinalIgnoreCase))
                .Select(song => songsById[song.Id])
                .ToList();
            var picked = DailyOrder(userId, day, $"origin:{origin}", candidates)
                .Take(DailyMixSize)
                .ToArray();
            if (picked.Length < 3)
            {
                continue;
            }

            mixes.Add(new DailyMix(
                $"origin:{origin}",
                $"{TasteProfileService.OriginLabel(origin)} mix",
                $"Fresh {TasteProfileService.OriginLabel(origin)} picks for today",
                picked));
        }

        if (mixes.Count == 0)
        {
            var picked = DailyOrder(
                    userId,
                    day,
                    "all",
                    snapshotSongs.Values.Select(song => songsById[song.Id]).ToList())
                .Take(DailyMixSize)
                .ToArray();
            if (picked.Length > 0)
            {
                mixes.Add(new DailyMix(
                    "all",
                    "Daily mix",
                    "A fresh mix from your library every day",
                    picked));
            }
        }

        return mixes.Take(4).ToArray();
    }

    private static IEnumerable<Song> DailyOrder(
        Guid userId,
        string day,
        string key,
        IReadOnlyList<Song> songs) =>
        songs
            .OrderBy(song => StableHash($"{userId:N}|{day}|{key}|{song.Id:N}"))
            .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase);

    private static ulong StableHash(string value)
    {
        ulong hash = 14695981039346656037UL;
        foreach (var character in value)
        {
            hash ^= character;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    /// <summary>
    /// A few picks from every Home preset, interleaved so the shelf never turns
    /// into one block of the same kind of track, and backfilled from the leading
    /// presets when they overlap, so a small library or a new listener still gets
    /// a full shelf. A song several presets agree on keeps the contextual reason
    /// the plain ranking gives it ("Because you like ..."), so the shelf always
    /// explains itself instead of naming a preset the listener never chose. One
    /// track per artist and per album, with a few slots reserved for artists the
    /// listener has barely played.
    /// </summary>
    private Recommendation[] BlendPresets(
        Guid userId,
        RecommendationSnapshot snapshot,
        RecommendationFilters filters,
        IReadOnlyDictionary<Guid, Song> songsById,
        DateTimeOffset now,
        RecommendationOptions options,
        IReadOnlyDictionary<Guid, double>? multipliers)
    {
        var baseReasons = RecommendationCore
            .Rank(
                userId,
                snapshot,
                now,
                filters with { Preset = "for-you" },
                RecommendationCount * 2,
                excluded: null,
                options: options,
                scoreMultipliers: multipliers)
            .ToDictionary(result => result.SongId, result => result.Reason);

        // Enough candidates per preset to backfill the shelf when the presets
        // agree on the same tracks (a new listener, or a small library) and when
        // the one-per-artist/album cap drops duplicates.
        var poolPerPreset = RecommendationCount * 2;
        var picks = HomePresets
            .Select(preset => RecommendationCore
                .Rank(
                    userId,
                    snapshot,
                    now,
                    filters with { Preset = preset },
                    poolPerPreset,
                    excluded: null,
                    options: options,
                    scoreMultipliers: multipliers)
                .Where(result => songsById.ContainsKey(result.SongId))
                .ToArray())
            .ToArray();

        var blended = new List<Recommendation>();
        var seen = new HashSet<Guid>();
        // One track per artist and per album across the whole shelf, so the blend
        // cannot stack five songs from the same act.
        var usedArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedAlbums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // The first positions take a track from every preset in turn; later rounds
        // only fill the gaps left by presets that had duplicates or ran out, so the
        // cap can still be backfilled from the wider pool without stacking a genre.
        for (var position = 0; position < poolPerPreset && blended.Count < RecommendationCount; position++)
        {
            foreach (var preset in picks)
            {
                if (blended.Count >= RecommendationCount)
                {
                    break;
                }

                if (position >= preset.Length)
                {
                    continue;
                }

                var pick = preset[position];
                if (!seen.Add(pick.SongId))
                {
                    continue;
                }

                var song = songsById[pick.SongId];
                var artist = song.Artist?.Trim();
                var album = song.Album?.Trim();
                if (!string.IsNullOrEmpty(artist) && usedArtists.Contains(artist))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(album) && usedAlbums.Contains(album))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(artist))
                {
                    usedArtists.Add(artist);
                }

                if (!string.IsNullOrEmpty(album))
                {
                    usedAlbums.Add(album);
                }

                var reason = baseReasons.TryGetValue(pick.SongId, out var baseReason)
                    ? baseReason
                    : pick.Reason;
                blended.Add(new Recommendation(song, reason));
            }
        }

        // Reserve a few slots for artists the listener has barely played, and
        // spread them through the shelf instead of dumping them at the end.
        var explore = new List<Recommendation>();
        foreach (var result in RecommendationCore.Explore(
            userId,
            snapshot,
            now,
            filters,
            // Ask for double the slots: the artist/album cap below may drop a
            // candidate that overlaps the blended shelf, and the shelf still
            // needs all four explore picks.
            ExploreSlots * 2,
            excluded: blended.Select(item => item.Song.Id).ToHashSet(),
            options: options,
            scoreMultipliers: multipliers))
        {
            if (!songsById.TryGetValue(result.SongId, out var song) || explore.Count >= ExploreSlots)
            {
                continue;
            }

            var artist = song.Artist?.Trim();
            var album = song.Album?.Trim();
            if (!string.IsNullOrEmpty(artist) && usedArtists.Contains(artist))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(album) && usedAlbums.Contains(album))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(artist))
            {
                usedArtists.Add(artist);
            }

            if (!string.IsNullOrEmpty(album))
            {
                usedAlbums.Add(album);
            }

            explore.Add(new Recommendation(song, result.Reason));
        }

        if (explore.Count == 0)
        {
            return blended.ToArray();
        }

        var shelf = new List<Recommendation>(RecommendationCount);
        var blendedIndex = 0;
        var exploreIndex = 0;
        // Spread the explore picks over the shelf after the opening track, so a
        // 12-track shelf gets them in slots 3, 6, 9 and 12 rather than only three.
        var stride = Math.Max(2, RecommendationCount / ExploreSlots);
        var firstExplore = stride - 1;
        for (var position = 0; position < RecommendationCount; position++)
        {
            if (exploreIndex < explore.Count
                && position >= firstExplore
                && (position - firstExplore) % stride == 0)
            {
                shelf.Add(explore[exploreIndex++]);
                continue;
            }

            if (blendedIndex < blended.Count)
            {
                shelf.Add(blended[blendedIndex++]);
                continue;
            }

            if (exploreIndex < explore.Count)
            {
                shelf.Add(explore[exploreIndex++]);
                continue;
            }

            break;
        }

        return shelf.ToArray();
    }

    /// <summary>
    /// A seed that changes every three hours, so the shelf refreshes a couple of
    /// times a day without re-rolling on every request. The Refresh picks button
    /// sends a nonce that substitutes for the clock and re-rolls immediately.
    /// </summary>
    private static RecommendationOptions HomeOptions(Guid userId, DateTimeOffset now, string? refresh)
    {
        var bucket = string.IsNullOrEmpty(refresh)
            ? (int)(now.ToUnixTimeSeconds() / 10_800L)
            : StableStringHash(refresh);
        var seed = unchecked((int)((uint)userId.GetHashCode() * 397u) ^ bucket);
        return new RecommendationOptions(
            SamplingSeed: seed,
            SamplingTemperature: HomeSamplingTemperature);
    }

    /// <summary>
    /// A process-stable hash for the refresh nonce. Unlike string.GetHashCode it
    /// does not change between restarts, so retrying a nonce reuses its seed.
    /// </summary>
    private static int StableStringHash(string value)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var character in value)
            {
                hash = (hash ^ character) * 16777619u;
            }

            return (int)hash;
        }
    }

    /// <summary>
    /// A per-session seed for the radio; a station keeps one order for its life.
    /// </summary>
    private static RecommendationOptions RadioOptions(Guid userId, DateTimeOffset anchor)
    {
        var bucket = (int)(anchor.ToUnixTimeSeconds() / 600L);
        var seed = unchecked((int)((uint)userId.GetHashCode() * 397u) ^ bucket);
        return new RecommendationOptions(
            SamplingSeed: seed,
            SamplingTemperature: RadioSamplingTemperature);
    }

    private sealed record HomeImpressions(IReadOnlyList<(Guid SongId, DateTimeOffset ShownAt)> Items);

    private static string ImpressionKey(Guid userId) => $"home-impressions:{userId}";

    /// <summary>
    /// Tracks the shelf has shown twice in the last three days without the
    /// listener playing them, so Home refreshes on its own instead of repeating
    /// the same rows until "Not for me" is pressed.
    /// </summary>
    private IReadOnlyDictionary<Guid, double>? ImpressionMultipliers(
        Guid userId,
        RecommendationSnapshot snapshot,
        DateTimeOffset now)
    {
        if (cache is null)
        {
            return null;
        }

        HomeImpressions? state;
        lock (ImpressionGate)
        {
            cache.TryGetValue(ImpressionKey(userId), out state);
        }

        if (state is null)
        {
            return null;
        }

        var since = now - ImpressionWindow;
        var counts = new Dictionary<Guid, int>();
        var firstShown = new Dictionary<Guid, DateTimeOffset>();
        foreach (var (songId, shownAt) in state.Items)
        {
            if (shownAt < since)
            {
                continue;
            }

            counts[songId] = counts.GetValueOrDefault(songId) + 1;
            if (!firstShown.TryGetValue(songId, out var first) || shownAt < first)
            {
                firstShown[songId] = shownAt;
            }
        }

        var lastPlayed = snapshot.Plays
            .GroupBy(play => play.SongId)
            .ToDictionary(group => group.Key, group => group.Max(play => play.PlayedAt));
        var multipliers = new Dictionary<Guid, double>();
        foreach (var (songId, count) in counts)
        {
            if (count < 2)
            {
                continue;
            }

            if (lastPlayed.TryGetValue(songId, out var played)
                && firstShown.TryGetValue(songId, out var first)
                && played >= first)
            {
                continue; // the listener actually tried it
            }

            multipliers[songId] = ImpressionDecay;
        }

        return multipliers.Count > 0 ? multipliers : null;
    }

    private void RecordImpressions(Guid userId, IEnumerable<Guid> songIds, DateTimeOffset now)
    {
        if (cache is null)
        {
            return;
        }

        var ids = songIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        var key = ImpressionKey(userId);
        lock (ImpressionGate)
        {
            cache.TryGetValue(key, out HomeImpressions? state);
            var since = now - ImpressionWindow;
            var items = (state?.Items ?? [])
                .Where(item => item.ShownAt >= since)
                .ToList();
            items.AddRange(ids.Select(id => (id, now)));
            if (items.Count > 300)
            {
                items = items.Skip(items.Count - 300).ToList();
            }

            cache.Set(
                key,
                new HomeImpressions(items),
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(4)
                });
        }
    }

    /// <summary>
    /// What other listeners play that this listener has not heard yet. The query is
    /// bounded so a busy server does not load its whole history for one shelf.
    /// </summary>
    private async Task<Recommendation[]> CommunityAsync(
        Guid userId,
        RecommendationSnapshot snapshot,
        IReadOnlyDictionary<Guid, Song> songsById,
        RecommendationFilters filters,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var since = now - CommunityWindow;
        var plays = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId != userId && play.PlayedAt >= since)
            .OrderByDescending(play => play.PlayedAt)
            .Take(CommunityPlayLimit)
            .Select(play => new RecommendationCommunityPlay(
                play.UserId,
                play.SongId,
                play.PlayedAt,
                play.ListenedSeconds,
                play.Completed,
                play.Skipped,
                play.DurationSeconds))
            .ToListAsync(cancellationToken);
        if (plays.Count == 0)
        {
            return [];
        }

        return RecommendationCore
            .Community(userId, snapshot, plays, now, filters, CommunityCount)
            .Where(result => songsById.ContainsKey(result.SongId))
            .Select(result => new Recommendation(songsById[result.SongId], result.Reason))
            .ToArray();
    }

    /// <summary>Stores or replaces this listener's reaction to a recommended track.</summary>
    public async Task<bool> RecordFeedbackAsync(
        Guid userId,
        Guid songId,
        string? kind,
        CancellationToken cancellationToken = default)
    {
        var normalized = kind?.Trim().ToLowerInvariant();
        if (normalized is not ("more" or "less"))
        {
            return false;
        }

        if (!await database.Songs.AnyAsync(song => song.Id == songId, cancellationToken))
        {
            return false;
        }

        var existing = await database.RecommendationFeedback
            .FirstOrDefaultAsync(
                feedback => feedback.UserId == userId && feedback.SongId == songId,
                cancellationToken);
        if (existing is null)
        {
            database.RecommendationFeedback.Add(new RecommendationFeedback
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = songId,
                Kind = normalized,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existing.Kind = normalized;
            existing.CreatedAt = DateTimeOffset.UtcNow;
        }

        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<string[]> GetBlockedArtistsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        await database.BlockedArtists
            .AsNoTracking()
            .Where(row => row.UserId == userId)
            .OrderBy(row => row.ArtistName)
            .Select(row => row.ArtistName)
            .ToArrayAsync(cancellationToken);

    public async Task<bool> BlockArtistAsync(
        Guid userId,
        string? artist,
        CancellationToken cancellationToken = default)
    {
        var name = NormalizeArtistName(artist);
        if (name is null)
        {
            return false;
        }

        var normalized = name.ToLowerInvariant();
        var exists = await database.BlockedArtists.AnyAsync(
            row => row.UserId == userId && row.ArtistName.ToLower() == normalized,
            cancellationToken);
        if (!exists)
        {
            database.BlockedArtists.Add(new BlockedArtist
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                ArtistName = name,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public async Task<bool> UnblockArtistAsync(
        Guid userId,
        string? artist,
        CancellationToken cancellationToken = default)
    {
        var name = NormalizeArtistName(artist);
        if (name is null)
        {
            return false;
        }

        var normalized = name.ToLowerInvariant();
        var row = await database.BlockedArtists.FirstOrDefaultAsync(
            item => item.UserId == userId && item.ArtistName.ToLower() == normalized,
            cancellationToken);
        if (row is not null)
        {
            database.BlockedArtists.Remove(row);
            await database.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    private static string? NormalizeArtistName(string? artist)
    {
        var trimmed = artist?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > 200 ? trimmed[..200] : trimmed;
    }


    private static RecommendationFilters NormalizeFilters(RecommendationFilters? filters)
    {
        var presetValue = filters?.Preset?.Trim().ToLowerInvariant();
        var preset = presetValue is "right-now" or "rediscover" or "deep-cuts" or "fresh"
            ? presetValue
            : "for-you";
        var familiarity = filters?.Familiarity is { } level && double.IsFinite(level)
            ? Math.Clamp(level, 0, 1)
            : (double?)null;
        var genre = filters?.Genre?.Trim();
        if (string.IsNullOrEmpty(genre))
        {
            genre = null;
        }
        else if (genre.Length > 100)
        {
            genre = genre[..100];
        }

        var yearFrom = filters?.YearFrom is >= 1 and <= 3000 ? filters.YearFrom : null;
        var yearTo = filters?.YearTo is >= 1 and <= 3000 ? filters.YearTo : null;
        if (yearFrom is { } from && yearTo is { } to && from > to)
        {
            (yearFrom, yearTo) = (to, from);
        }

        var energy = filters?.Energy is { } energyValue && double.IsFinite(energyValue)
            ? Math.Clamp(energyValue, 0, 1)
            : (double?)null;
        var valence = filters?.Valence is { } valenceValue && double.IsFinite(valenceValue)
            ? Math.Clamp(valenceValue, 0, 1)
            : (double?)null;
        var origin = OriginFamilies.NormalizeFilter(filters?.Origin);
        return new RecommendationFilters(
            preset,
            familiarity,
            filters?.HideRecent ?? false,
            filters?.LikedArtistsOnly ?? false,
            genre,
            yearFrom,
            yearTo,
            energy,
            valence,
            origin,
            filters?.SameType ?? false);
    }

    /// <summary>
    /// Builds the in-memory ranking input from the current data. The offline
    /// evaluator builds the same shape, so both call <see cref="RecommendationCore"/>.
    /// </summary>
    private async Task<RecommendationSnapshot> LoadSnapshotAsync(
        Guid userId,
        int playLimit,
        IReadOnlyList<Song> songs,
        CancellationToken cancellationToken)
    {
        // Artists the listener blocked and tracks outside their taste profile
        // never become candidates on the Home shelf or the radio. Removing them
        // here keeps the recommender from filling a slot filtered later.
        var blocked = await BlockedArtistFilter.LoadAsync(database, userId, cancellationToken);
        var taste = tastes is null
            ? UserTasteProfile.Empty
            : await tastes.LoadAsync(userId, cancellationToken);

        var recommendationSongs = songs
            .Where(song => !BlockedArtistFilter.IsBlocked(song.Artist, blocked)
                && TasteProfileService.Matches(song, taste))
            .Select(song => new RecommendationSong(
                song.Id,
                song.Title,
                song.Artist,
                song.Album,
                song.Genre,
                song.Year,
                song.IndexedAt,
                song.Country,
                song.ExternalPopularity))
            .ToList();

        var likes = await database.LikedSongs
            .AsNoTracking()
            .Select(like => new RecommendationLike(like.UserId, like.SongId, like.LikedAt))
            .ToListAsync(cancellationToken);

        var playlistEntries = await database.PlaylistSongs
            .AsNoTracking()
            // Co-occurrence may use the listener's own playlists and anyone's
            // public ones, but never another user's private playlists.
            .Where(entry => entry.Playlist.UserId == userId || entry.Playlist.IsPublic)
            .Select(entry => new RecommendationPlaylistEntry(
                entry.PlaylistId,
                entry.Playlist.UserId,
                entry.SongId,
                entry.AddedAt))
            .ToListAsync(cancellationToken);

        var plays = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId)
            .OrderByDescending(play => play.PlayedAt)
            .Take(playLimit)
            .Select(play => new RecommendationPlay(
                play.SongId,
                play.PlayedAt,
                play.SessionId,
                play.ListenedSeconds,
                play.Completed,
                play.Skipped,
                play.DurationSeconds,
                // A reason means the listener picked the track from a shelf the
                // recommender built; a plain play came from their own choice.
                play.RecommendationReason != null))
            .ToListAsync(cancellationToken);

        var feedback = await database.RecommendationFeedback
            .AsNoTracking()
            .Where(row => row.UserId == userId)
            .Select(row => new RecommendationFeedbackEntry(row.SongId, row.Kind, row.CreatedAt))
            .ToListAsync(cancellationToken);

        var features = await database.SongFeatures
            .AsNoTracking()
            .Select(feature => new RecommendationFeatures(
                feature.SongId,
                feature.Bpm,
                feature.Energy,
                feature.Valence,
                feature.Danceability,
                feature.Brightness,
                feature.Acousticness,
                feature.MfccMean,
                feature.MfccStd))
            .ToDictionaryAsync(feature => feature.SongId, cancellationToken);

        return new RecommendationSnapshot(
            recommendationSongs, likes, playlistEntries, plays, feedback, features);
    }

    /// <summary>
    /// Keeps playback going once a queue runs out: the same scoring as the home
    /// shelves, with the home filters applied and the track the queue started from
    /// as context, skipping whatever is already queued so the list keeps moving.
    /// </summary>
    public async Task<Recommendation[]> GetRadioAsync(
        Guid userId,
        IReadOnlyCollection<Guid>? exclude,
        int count,
        RecommendationFilters? filters = null,
        Guid? seedSongId = null,
        DateTimeOffset? stationStartedAt = null,
        CancellationToken cancellationToken = default)
    {
        var songs = await database.Songs.AsNoTracking().ToListAsync(cancellationToken);
        var songsById = songs.ToDictionary(song => song.Id);
        if (origins is not null
            && seedSongId is { } seedId
            && songsById.TryGetValue(seedId, out var seedSong)
            && OriginFamilies.EffectiveGroup(seedSong.Country, seedSong.Genre) is null
            && !string.IsNullOrWhiteSpace(seedSong.Artist))
        {
            // A fresh library may not have run the metadata job yet. Resolve the
            // seed artist once so a Romanian song still keeps its station in scene.
            var country = await origins.LookupCountryAsync(seedSong.Artist, cancellationToken);
            if (country is not null)
            {
                var artistKey = SongTitle.CleanArtist(seedSong.Artist).Trim().ToLowerInvariant();
                var missing = songs
                    .Where(song => string.IsNullOrWhiteSpace(song.Country)
                        && !string.IsNullOrWhiteSpace(song.Artist)
                        && string.Equals(
                            SongTitle.CleanArtist(song.Artist).Trim().ToLowerInvariant(),
                            artistKey,
                            StringComparison.Ordinal))
                    .ToArray();
                if (missing.Length > 0)
                {
                    var ids = missing.Select(song => song.Id).ToHashSet();
                    var tracked = await database.Songs
                        .Where(song => ids.Contains(song.Id))
                        .ToListAsync(cancellationToken);
                    foreach (var song in tracked)
                    {
                        song.Country = country;
                    }

                    await database.SaveChangesAsync(cancellationToken);
                    foreach (var song in missing)
                    {
                        song.Country = country;
                    }
                }
            }
        }

        var snapshot = await LoadSnapshotAsync(userId, playLimit: 500, songs, cancellationToken);
        var excluded = exclude is { Count: > 0 }
            ? exclude.Take(MaxExcluded).ToHashSet()
            : null;

        var now = DateTimeOffset.UtcNow;
        var normalized = NormalizeFilters(filters);
        var limit = Math.Clamp(count, 1, MaxRecommendationCount);
        var options = RadioOptions(userId, stationStartedAt ?? now);
        var ranked = RecommendationCore
            .Rank(
                userId,
                snapshot,
                now,
                normalized,
                limit,
                excluded,
                options: options,
                context: new RecommendationContext(
                    seedSongId,
                    IncludeLiked: true,
                    StationStartedAt: stationStartedAt,
                    MinArtistGap: 5))
            .Where(result => songsById.ContainsKey(result.SongId))
            .Select(result => new Recommendation(songsById[result.SongId], result.Reason))
            .ToList();

        // One pick in every four is a pure-explore track: an unheard song from an
        // artist the listener has barely played, so the radio keeps widening the
        // catalog instead of circling the same names.
        if (!normalized.SameType && ranked.Count >= RadioExploreEvery)
        {
            var explore = RecommendationCore
                .Explore(
                    userId,
                    snapshot,
                    now,
                    normalized,
                    Math.Max(1, ranked.Count / RadioExploreEvery),
                    excluded: (excluded ?? new HashSet<Guid>())
                        .Concat(ranked.Select(item => item.Song.Id))
                        .ToHashSet(),
                    options: options,
                    seedSongId: seedSongId)
                .Where(result => songsById.ContainsKey(result.SongId))
                .Select(result => new Recommendation(songsById[result.SongId], result.Reason))
                .ToArray();
            var exploreIndex = 0;
            for (var slot = RadioExploreEvery - 1;
                slot < ranked.Count && exploreIndex < explore.Length;
                slot += RadioExploreEvery)
            {
                ranked[slot] = explore[exploreIndex++];
            }
        }

        return ranked.ToArray();
    }

    /// <summary>
    /// Songs similar to one chosen track. This is a direct content query, not a
    /// taste shelf: it ignores the listener's history, likes and Home filters, so
    /// familiar and unfamiliar library tracks compete only on how much they sound
    /// like the seed. Blocked artists and "Not for me" reactions still apply, so
    /// the Similar Up Next tuner never brings back a hidden artist.
    /// </summary>
    public async Task<Recommendation[]> GetSimilarAsync(
        Guid userId,
        Guid seedSongId,
        int count,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? exclude = null)
    {
        var songs = await database.Songs.AsNoTracking().ToListAsync(cancellationToken);
        var songsById = songs.ToDictionary(song => song.Id);
        if (!songsById.ContainsKey(seedSongId))
        {
            return [];
        }

        var blocked = await BlockedArtistFilter.LoadAsync(database, userId, cancellationToken);
        var rejectedSongIds = (await database.RecommendationFeedback
            .AsNoTracking()
            .Where(row => row.UserId == userId && row.Kind == "less")
            .Select(row => row.SongId)
            .ToListAsync(cancellationToken))
            .ToHashSet();
        var rejectedArtists = songs
            .Where(song => rejectedSongIds.Contains(song.Id) && !string.IsNullOrWhiteSpace(song.Artist))
            .Select(song => song.Artist!.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool Hidden(Song song) =>
            song.Id != seedSongId
            && (rejectedSongIds.Contains(song.Id)
                || BlockedArtistFilter.IsBlocked(song.Artist, blocked)
                || (!string.IsNullOrWhiteSpace(song.Artist)
                    && rejectedArtists.Contains(song.Artist.Trim())));

        var features = await database.SongFeatures
            .AsNoTracking()
            .Select(feature => new RecommendationFeatures(
                feature.SongId,
                feature.Bpm,
                feature.Energy,
                feature.Valence,
                feature.Danceability,
                feature.Brightness,
                feature.Acousticness,
                feature.MfccMean,
                feature.MfccStd))
            .ToDictionaryAsync(feature => feature.SongId, cancellationToken);
        var excluded = exclude is null ? null : exclude.ToHashSet();
        var recommendationSongs = songs
            .Where(song => !Hidden(song) && (excluded is null || !excluded.Contains(song.Id)))
            .Select(song => new RecommendationSong(
                song.Id,
                song.Title,
                song.Artist,
                song.Album,
                song.Genre,
                song.Year,
                song.IndexedAt,
                song.Country,
                song.ExternalPopularity))
            .ToList();

        return RecommendationCore
            .RankSimilar(
                seedSongId,
                recommendationSongs,
                features,
                Math.Clamp(count, 1, MaxRecommendationCount))
            .Where(result => songsById.ContainsKey(result.SongId))
            .Select(result => new Recommendation(songsById[result.SongId], result.Reason))
            .ToArray();
    }

    /// <summary>
    /// Groups recommended songs into albums so the home screen can suggest whole
    /// albums as well as single tracks. An album is a release, not an artist, so a
    /// soundtrack whose tracks each have a different artist still becomes one
    /// card labelled "Various artists".
    /// </summary>
    private static AlbumRecommendation[] BuildAlbumRecommendations(
        Recommendation[] recommended,
        List<Song> songs)
    {
        var groups = new Dictionary<string, List<Song>>(StringComparer.Ordinal);
        foreach (var song in songs)
        {
            var album = song.Album?.Trim();
            if (string.IsNullOrEmpty(album))
            {
                continue;
            }

            var key = AlbumKey(album);
            if (key.Length == 0)
            {
                continue;
            }

            if (!groups.TryGetValue(key, out var tracks))
            {
                tracks = [];
                groups[key] = tracks;
            }

            tracks.Add(song);
        }

        var result = new List<AlbumRecommendation>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in recommended)
        {
            var album = item.Song.Album?.Trim();
            if (string.IsNullOrEmpty(album))
            {
                continue;
            }

            var key = AlbumKey(album);
            if (key.Length == 0
                || !seen.Add(key)
                || !groups.TryGetValue(key, out var tracks)
                || tracks.Count == 0)
            {
                continue;
            }

            var ordered = tracks
                .OrderBy(track => track.FilePath, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var artist = ResolveAlbumArtist(ordered);
            result.Add(new AlbumRecommendation(
                album,
                artist,
                ordered[0].Id,
                item.Reason,
                ordered));
            if (result.Count >= MaxAlbumRecommendations)
            {
                break;
            }
        }

        return result.ToArray();
    }

    // Splits credited names only on separators that join artists. "and" and a
    // lone "x" are left alone because they are common inside band names.
    private static readonly Regex AlbumArtistSeparator = new(
        @"\s*(?:&|,|;|\bfeat\.?\b|\bft\.?\b|\bfeaturing\b|\bwith\b)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A guest after "feat."/"ft."/"with" is the part that usually differs
    // between tracks; cutting there keeps the lead credit's punctuation intact
    // ("Tyler, The Creator feat. X" must not become "Tyler & The Creator").
    private static readonly Regex FeaturedArtistSeparator = new(
        @"\s+(?:feat\.?|ft\.?|featuring|with)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// The artist(s) credited on every track of the release. A guest that only
    /// appears on a few tracks is dropped, so an album by one artist with features
    /// is not labelled "Various artists"; a compilation where no artist spans the
    /// whole album keeps that label. A two-artist split release names both.
    /// </summary>
    private static string? ResolveAlbumArtist(IReadOnlyList<Song> tracks)
    {
        var firstRaw = tracks
            .Select(track => track.Artist?.Trim())
            .FirstOrDefault(artist => !string.IsNullOrEmpty(artist));
        if (string.IsNullOrEmpty(firstRaw))
        {
            return null;
        }

        var firstNames = SplitAlbumArtistNames(firstRaw);
        if (firstNames.Count == 0)
        {
            return firstRaw;
        }

        HashSet<string>? common = null;
        var creditedNames = new List<string>();
        var credited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in tracks)
        {
            var names = SplitAlbumArtistNames(track.Artist);
            if (names.Count == 0)
            {
                continue;
            }

            foreach (var name in names)
            {
                if (credited.Add(name))
                {
                    creditedNames.Add(name);
                }
            }

            if (common is null)
            {
                common = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                common.IntersectWith(names);
            }
        }

        if (common is { Count: > 0 } shared)
        {
            // The first track already lists exactly the shared names: keep its
            // original spelling and separators ("Earth, Wind & Fire").
            if (shared.SetEquals(firstNames))
            {
                return firstRaw;
            }

            // Keep the lead artist's own punctuation when only a featured guest
            // was dropped.
            var lead = FeaturedArtistSeparator
                .Split(firstRaw, 2)[0]
                .Trim()
                .TrimEnd(' ', ',', '&', ';');
            var leadNames = SplitAlbumArtistNames(lead);
            if (lead.Length > 0
                && lead.Length < firstRaw.Length
                && leadNames.Count == shared.Count
                && leadNames.All(shared.Contains))
            {
                return lead;
            }

            return string.Join(" & ", firstNames.Where(shared.Contains));
        }

        return creditedNames.Count switch
        {
            0 => null,
            1 => creditedNames[0],
            2 => $"{creditedNames[0]} & {creditedNames[1]}",
            _ => "Various artists"
        };
    }

    private static List<string> SplitAlbumArtistNames(string? artist)
    {
        var value = artist?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return [];
        }

        return AlbumArtistSeparator
            .Split(value)
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Album identity: case, punctuation and spacing vary between tags and Deezer
    /// ("i am &gt; i was" vs a folder's "i am - i was"), and two tracks of the same
    /// release must land in the same group even when their artists differ.
    /// </summary>
    private static string AlbumKey(string album)
    {
        var normalized = album.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var builder = new StringBuilder(normalized.Length);
        var space = false;
        foreach (var character in normalized)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
                space = false;
            }
            else if (!space)
            {
                builder.Append(' ');
                space = true;
            }
        }

        return builder.ToString().Trim();
    }
}
