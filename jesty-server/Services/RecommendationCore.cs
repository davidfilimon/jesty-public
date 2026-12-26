using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

/// <summary>A song as it existed at the evaluation cutoff.</summary>
public sealed record RecommendationSong(
    Guid Id,
    string Title,
    string? Artist,
    string? Album,
    string? Genre,
    int? Year,
    DateTimeOffset IndexedAt,
    string? Country = null,
    /// <summary>Deezer track rank (0–1,000,000), null when unknown.</summary>
    int? ExternalPopularity = null);

/// <summary>The audio descriptors the content term needs.</summary>
public sealed record RecommendationFeatures(
    Guid SongId,
    double? Bpm,
    double Energy,
    double Valence,
    double Danceability,
    double Brightness,
    double Acousticness,
    // The timbre snapshot: 13 MFCC means and deviations, or null on old rows.
    double[]? MfccMean = null,
    double[]? MfccStd = null);

public sealed record RecommendationLike(Guid UserId, Guid SongId, DateTimeOffset LikedAt);

public sealed record RecommendationPlaylistEntry(
    Guid PlaylistId,
    Guid UserId,
    Guid SongId,
    DateTimeOffset AddedAt);

public sealed record RecommendationPlay(
    Guid SongId,
    DateTimeOffset PlayedAt,
    Guid? SessionId = null,
    int? ListenedSeconds = null,
    bool? Completed = null,
    bool? Skipped = null,
    int? DurationSeconds = null,
    /// <summary>True when the track was picked from a recommendation shelf, so
    /// the play partly echoes the model back to itself.</summary>
    bool FromRecommendation = false);

/// <summary>A play by another listener, used by the community shelf.</summary>
public sealed record RecommendationCommunityPlay(
    Guid UserId,
    Guid SongId,
    DateTimeOffset PlayedAt,
    int? ListenedSeconds = null,
    bool? Completed = null,
    bool? Skipped = null,
    int? DurationSeconds = null);

public sealed record RecommendationFeedbackEntry(Guid SongId, string Kind, DateTimeOffset CreatedAt);

/// <summary>
/// The in-memory inputs for one ranking. The server builds it from PostgreSQL and
/// tests build it from synthetic data, but both call the same
/// <see cref="RecommendationCore"/>, so the offline evaluation measures the code
/// that actually runs in production.
/// </summary>
public sealed record RecommendationSnapshot(
    IReadOnlyList<RecommendationSong> Songs,
    IReadOnlyList<RecommendationLike> Likes,
    IReadOnlyList<RecommendationPlaylistEntry> PlaylistEntries,
    IReadOnlyList<RecommendationPlay> Plays,
    IReadOnlyList<RecommendationFeedbackEntry> Feedback,
    IReadOnlyDictionary<Guid, RecommendationFeatures> Features);

public sealed record RecommendationResult(Guid SongId, string Reason);

/// <summary>
/// Extra context for a queue: the track the listener pressed play on. Its genre
/// and sound lead the first picks, and the listening sessions show what usually
/// follows it (for example, a rock song whose listeners put on a quiet pop track
/// next), even when the two share no genre.
/// </summary>
public sealed record RecommendationContext(
    Guid? SeedSongId = null,
    /// <summary>The radio may replay liked tracks (with the recency cooldown).</summary>
    bool IncludeLiked = false,
    /// <summary>When the listener started this station, from the client clock.</summary>
    DateTimeOffset? StationStartedAt = null,
    /// <summary>Keep the same artist at least this many picks apart (radio).</summary>
    int MinArtistGap = 0);

/// <summary>
/// Lets the evaluator switch parts of the ranker off for an ablation. Production
/// always uses the defaults, so the live shelf is unchanged.
/// </summary>
public sealed record RecommendationOptions(
    bool UseContent = true,
    bool UseRecency = true,
    bool UseDiversity = true,
    bool ContentOnlyForDiscovery = false,
    /// <summary>Seeded Gumbel noise for controlled exploration; null stays deterministic.</summary>
    int? SamplingSeed = null,
    /// <summary>How much the noise moves the order; 0 keeps the strict ranking.</summary>
    double SamplingTemperature = 0,
    /// <summary>External Deezer popularity signal; switch off for ablation.</summary>
    bool UseExternalPopularity = true);

/// <summary>
/// The deterministic ranking function. It never touches the database: it filters
/// the snapshot to <paramref name="asOf"/> (so a historical evaluation cannot see
/// the future), builds the taste profile, scores every candidate and re-ranks for
/// diversity.
/// </summary>
public static class RecommendationCore
{
    private const double PlayHalfLifeDays = 30;
    /// <summary>
    /// A play that followed a recommendation queue partly echoes the model back to
    /// itself, so it counts less than a track the listener chose on purpose. Manual
    /// plays keep their full weight, which also leaves histories written before the
    /// origin was recorded unchanged.
    /// </summary>
    private const double RecommendationPlayWeight = 0.75;
    /// <summary>Content only joins the score above this similarity, so noise cannot fill the shelf.</summary>
    private const double ContentFloor = 0.35;
    /// <summary>
    /// How much content adds, on the same scale as the log terms. It leans on content
    /// when the collaborative signals are thin and steps back once the listener has
    /// a rich profile: w(n) = min + (max - min) * exp(-n / tau).
    /// </summary>
    private const double ContentWeightMin = 1.0;
    private const double ContentWeightMax = 3.5;
    private const double ContentWeightTau = 15.0;
    /// <summary>How strongly the track that started the queue shapes its next picks.</summary>
    private const double SeedContentWeight = 2.5;
    /// <summary>How much a learned "after this track" habit counts. Behaviour can
    /// outweigh the seed's own genre, which is what makes a cross-genre pairing
    /// (a rock track followed by a quiet pop one) turn up. Plays now carry their
    /// engagement, so an uncompleted listen weighs less than the old flat +1.</summary>
    private const double SeedFollowWeight = 6.0;
    /// <summary>How close a track must sound to the seed to ride in its lane.</summary>
    private const double SeedLeadFloor = 0.6;
    /// <summary>How strongly the seed's scene (Romanian, Latin) leads its next picks.</summary>
    private const double SeedOriginWeight = 5.0;
    private const double SeedGenreWeight = 1.2;
    private const double SeedFamilyWeight = 0.5;
    /// <summary>
    /// The short-term mood profile: what the listener is playing now says more
    /// about the next pick than their average over the last month, so recent
    /// genres and scenes carry a fast half-life and a bounded additive boost.
    /// </summary>
    private const double RecentProfileHalfLifeDays = 3.0;
    private const double RecentProfileWindowDays = 21.0;
    private const double RecentGenreBoost = 4.5;
    private const double RecentFamilyBoost = 1.0;
    private const double RecentOriginBoost = 3.0;
    /// <summary>
    /// External popularity is a small, adaptive multiplier: it matters more to
    /// a new listener and steps back once personal history is rich. The signal
    /// is mostly relative to the artist, with a small global share so mainstream
    /// acts do not drown out niche/local catalogues.
    /// </summary>
    private const double PopularityWeightMin = 0.05;
    private const double PopularityWeightMax = 0.15;
    private const double PopularityWeightTau = 15.0;
    private const double PopularityArtistShare = 0.85;
    private const double PopularityGlobalShare = 0.15;

    /// <summary>A play with its engagement weight: positive when heard, negative when skipped.</summary>
    private readonly record struct WeightedPlay(RecommendationPlay Play, double Weight);

    /// <summary>
    /// How much a play says about taste: a full listen counts more than a glance, a
    /// quick skip is a negative signal, and a play whose result never arrived stays
    /// weakly positive instead of being treated as a skip.
    /// </summary>
    private static double Engagement(RecommendationPlay play) =>
        Engagement(play.ListenedSeconds, play.Completed, play.Skipped, play.DurationSeconds);

    private static double Engagement(
        int? listenedSeconds,
        bool? completed,
        bool? skipped,
        int? durationSeconds)
    {
        if (listenedSeconds is { } listened && durationSeconds is > 0 and var duration)
        {
            var ratio = Math.Clamp(listened / (double)duration, 0, 1);
            return ratio < 0.15 ? -0.6
                : ratio < 0.5 ? 0.35
                : ratio < 0.8 ? 0.8
                : 1.5;
        }

        if (skipped == true)
        {
            return -0.6;
        }

        return completed == true ? 1.5 : 0.5;
    }

    public static RecommendationResult[] Rank(
        Guid userId,
        RecommendationSnapshot snapshot,
        DateTimeOffset asOf,
        RecommendationFilters filters,
        int count,
        IReadOnlySet<Guid>? excluded,
        RecommendationOptions? options = null,
        RecommendationContext? context = null,
        /// <summary>Per-song score factors (for example an impression cooldown); null leaves them unchanged.</summary>
        IReadOnlyDictionary<Guid, double>? scoreMultipliers = null)
    {
        var settings = options ?? new RecommendationOptions();
        // Everything after the cutoff is the future: no likes, plays, playlist
        // additions, feedback or newly indexed songs may influence a historical rank.
        var songs = snapshot.Songs.Where(song => song.IndexedAt <= asOf).ToArray();
        if (songs.Length == 0)
        {
            return [];
        }

        // Gumbel sampling is only meaningful on a real pool; a tiny library (tests,
        // a fresh install) keeps the strict ranking so the shelf is repeatable.
        var sampling = settings.SamplingSeed is not null
            && settings.SamplingTemperature > 0
            && songs.Length >= 40;

        var songsById = songs.ToDictionary(song => song.Id);
        var now = asOf;
        var likes = snapshot.Likes.Where(like => like.LikedAt <= asOf).ToArray();
        var playlistEntries = snapshot.PlaylistEntries
            .Where(entry => entry.AddedAt <= asOf)
            .ToArray();
        var plays = snapshot.Plays
            .Where(play => play.PlayedAt <= asOf)
            .ToArray();
        // Engagement turns how much of each track was heard into a weight before the
        // recency half-life applies. A quick skip is a negative signal, not affinity.
        // A track the listener chose weighs more than one that merely followed the
        // algorithm's own queue, so manual listening shapes the profile first.
        var weightedPlays = plays
            .Select(play => new WeightedPlay(
                play,
                Engagement(play)
                    * (play.FromRecommendation ? RecommendationPlayWeight : 1.0)
                    * Math.Pow(0.5, Math.Max(0, (now - play.PlayedAt).TotalDays) / PlayHalfLifeDays)))
            .ToArray();
        var positivePlays = weightedPlays.Where(play => play.Weight > 0).ToArray();
        var negativePlays = weightedPlays.Where(play => play.Weight < 0).ToArray();
        var feedbackRows = snapshot.Feedback.Where(row => row.CreatedAt <= asOf).ToArray();
        var features = snapshot.Features;

        // 1. How much does this listener care about each song? Likes and own playlists are strong
        //    signals, plays fade with a half-life so old habits matter less.
        var affinity = new Dictionary<Guid, double>();
        void Add(Guid songId, double weight)
        {
            if (songsById.ContainsKey(songId))
            {
                affinity[songId] = affinity.GetValueOrDefault(songId) + weight;
            }
        }

        foreach (var like in likes.Where(like => like.UserId == userId))
        {
            Add(like.SongId, 3);
        }

        foreach (var entry in playlistEntries.Where(entry => entry.UserId == userId))
        {
            Add(entry.SongId, 1.5);
        }

        foreach (var play in positivePlays)
        {
            Add(play.Play.SongId, play.Weight);
        }

        // A skipped track is a negative signal even though it is not a play. It stays
        // out of `affinity` (the log terms cannot take negatives) and becomes a
        // penalty on the track and its artist below.
        var skipBySong = new Dictionary<Guid, double>();
        var skipByArtist = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var play in negativePlays)
        {
            var weight = -play.Weight;
            skipBySong[play.Play.SongId] = skipBySong.GetValueOrDefault(play.Play.SongId) + weight;
            if (songsById.TryGetValue(play.Play.SongId, out var skipped)
                && !string.IsNullOrWhiteSpace(skipped.Artist))
            {
                var artist = skipped.Artist.Trim();
                skipByArtist[artist] = skipByArtist.GetValueOrDefault(artist) + weight;
            }
        }

        var likedArtists = likes
            .Where(like => like.UserId == userId)
            .Select(like => songsById.GetValueOrDefault(like.SongId)?.Artist?.Trim())
            .Where(artist => !string.IsNullOrEmpty(artist))
            .Select(artist => artist!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The sound of the library, used both by the cold start and to centre the
        // content profiles. Built once and only read below.
        var libraryCentroid = ContentSimilarity.Centroid(
            songs.Select(song => ContentSimilarity.Vector(features.GetValueOrDefault(song.Id))));

        // The track the listener pressed play on. Its genre and sound lead the next
        // picks even with no history, and the listening sessions show what this
        // listener usually puts on after it, which can cross genres.
        var seedSong = context?.SeedSongId is { } seedId
            && songsById.TryGetValue(seedId, out var seedEntity)
            ? seedEntity
            : null;
        var seedProfile = seedSong is null
            ? null
            : BuildContentProfile(
                new Dictionary<Guid, double> { [seedSong.Id] = 1 },
                songsById,
                features,
                libraryCentroid);
        var seedGenre = EffectiveGenre(seedSong?.Genre);
        var seedFamily = GenreFamilies.Of(seedGenre);
        var seedOrigin = OriginGroup(seedSong);
        var seedFollows = new Dictionary<Guid, double>();
        var seedNeighborArtists = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (seedSong is not null)
        {
            // Sessions show what sits next to the seed in one sitting. A window of ±3
            // tracks (decayed by distance, with a small preference for what follows)
            // catches pairings the immediate neighbour misses, and the artists those
            // tracks belong to become neighbours of the seed's artist.
            foreach (var session in positivePlays
                .Where(play => play.Play.SessionId is not null)
                .GroupBy(play => play.Play.SessionId!.Value))
            {
                var ordered = session.OrderBy(play => play.Play.PlayedAt).ToArray();
                for (var index = 0; index < ordered.Length; index++)
                {
                    if (ordered[index].Play.SongId != seedSong.Id)
                    {
                        continue;
                    }

                    for (var offset = -3; offset <= 3; offset++)
                    {
                        var otherIndex = index + offset;
                        if (offset == 0 || otherIndex < 0 || otherIndex >= ordered.Length)
                        {
                            continue;
                        }

                        var other = ordered[otherIndex];
                        if (other.Play.SongId == seedSong.Id)
                        {
                            continue;
                        }

                        var weight = other.Weight / Math.Abs(offset) * (offset > 0 ? 1.0 : 0.6);
                        seedFollows[other.Play.SongId] = seedFollows.GetValueOrDefault(other.Play.SongId) + weight;
                        if (songsById.TryGetValue(other.Play.SongId, out var neighbor)
                            && !string.IsNullOrWhiteSpace(neighbor.Artist))
                        {
                            var artist = neighbor.Artist.Trim();
                            seedNeighborArtists[artist] = seedNeighborArtists.GetValueOrDefault(artist) + weight;
                        }
                    }
                }
            }
        }

        var lessSongIds = new HashSet<Guid>();
        var lessArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lessAlbums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moreArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var moreAlbums = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var feedback in feedbackRows)
        {
            if (!songsById.TryGetValue(feedback.SongId, out var reactedSong))
            {
                continue;
            }

            var artist = reactedSong.Artist?.Trim();
            var album = reactedSong.Album?.Trim();
            if (feedback.Kind == "less")
            {
                lessSongIds.Add(feedback.SongId);
                if (!string.IsNullOrEmpty(artist))
                {
                    lessArtists.Add(artist);
                }

                if (!string.IsNullOrEmpty(album))
                {
                    lessAlbums.Add(album);
                }
            }
            else if (feedback.Kind == "more")
            {
                if (!string.IsNullOrEmpty(artist))
                {
                    moreArtists.Add(artist);
                }

                if (!string.IsNullOrEmpty(album))
                {
                    moreAlbums.Add(album);
                }
            }
        }

        var historySize = likes.Count(like => like.UserId == userId)
            + playlistEntries.Count(entry => entry.UserId == userId)
            + plays.Length;
        var popularity = settings.UseExternalPopularity
            ? BuildPopularityModel(songs, historySize)
            : null;

        // Nothing to learn from yet: the newest music, spread across sound profiles
        // instead of ten tracks from the same album.
        if (affinity.Count == 0)
        {
            var seed = now.UtcDateTime.Date.GetHashCode();
            var freshCutoff = now.AddDays(-30);
            var moodActive = filters.Energy is not null || filters.Valence is not null;
            IEnumerable<RecommendationSong> coldPool = songs
                .Where(song => excluded?.Contains(song.Id) != true)
                .Where(song => !lessSongIds.Contains(song.Id))
                .Where(song => string.IsNullOrWhiteSpace(song.Artist)
                    || !lessArtists.Contains(song.Artist.Trim()))
                .Where(song => filters.Preset != "fresh" || song.IndexedAt >= freshCutoff)
                .Where(song => !filters.LikedArtistsOnly
                    || likedArtists.Contains(song.Artist ?? string.Empty))
                .Where(song => string.IsNullOrEmpty(filters.Genre)
                    || string.Equals(song.Genre, filters.Genre, StringComparison.OrdinalIgnoreCase))
                .Where(song => OriginMatches(song, filters.Origin))
                .Where(song => !filters.SameType
                    || seedSong is null
                    || SameTypeMatch(song, seedSong))
                .Where(song => filters.YearFrom is not { } yearFrom
                    || (song.Year is not null && song.Year >= yearFrom))
                .Where(song => filters.YearTo is not { } yearTo
                    || (song.Year is not null && song.Year <= yearTo))
                .Where(song => !moodActive || features.ContainsKey(song.Id));

            double Distance(RecommendationSong song)
            {
                if (!features.TryGetValue(song.Id, out var audio))
                {
                    return double.MaxValue;
                }

                var distance = 0.0;
                if (filters.Energy is { } energy)
                {
                    distance += Math.Abs(audio.Energy - energy);
                }

                if (filters.Valence is { } valence)
                {
                    distance += Math.Abs(audio.Valence - valence);
                }

                return distance;
            }

            if (moodActive)
            {
                return coldPool
                    .OrderBy(Distance)
                    .ThenByDescending(song => PopularitySignal(song, popularity))
                    .Take(count)
                    .Select(song => new RecommendationResult(song.Id, "Matches the mood you picked"))
                    .ToArray();
            }

            // A seeded queue starts from the track just played: the first picks
            // share its genre, scene and sound instead of being simply the newest
            // music.
            if (settings.UseContent && seedSong is not null && seedProfile is not null)
            {
                var seeded = coldPool
                    .Where(song => song.Id != seedSong.Id)
                    .Select(song =>
                    {
                        var match = ContentScore(
                            song, features.GetValueOrDefault(song.Id), seedProfile);
                        var scene = SeedSceneBoost(
                            seedGenre, seedFamily, seedOrigin, song.Genre, OriginGroup(song));
                        var baseScore = match.Score + scene;
                        var score = popularity is null
                            ? baseScore
                            : baseScore * popularity.Multiplier(song);
                        return (Song: song, Match: match, Scene: scene, Score: score);
                    })
                    .Where(item => item.Match.Score > ContentFloor || item.Scene > 0)
                    .OrderByDescending(item => item.Score)
                    .ThenBy(item => item.Song.Title, StringComparer.OrdinalIgnoreCase)
                    .Take(count)
                    .Select(item => new RecommendationResult(
                        item.Song.Id, $"More like {seedSong.Title}"))
                    .ToArray();
                if (seeded.Length > 0)
                {
                    return seeded;
                }
            }

            var newest = coldPool.OrderByDescending(song => song.IndexedAt).Take(60).ToList();
            var coldPicks = settings.UseContent
                ? PickDiverseByContent(newest, count, features, seed, popularity)
                : newest.Take(count);
            return coldPicks
                .Select(song => new RecommendationResult(song.Id, "New in your library"))
                .ToArray();
        }

        // 2. Taste profile by artist and by album.
        var artistWeight = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var albumWeight = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (songId, weight) in affinity)
        {
            var song = songsById[songId];
            if (!string.IsNullOrWhiteSpace(song.Artist))
            {
                artistWeight[song.Artist] = artistWeight.GetValueOrDefault(song.Artist) + weight;
            }

            if (!string.IsNullOrWhiteSpace(song.Album))
            {
                albumWeight[song.Album] = albumWeight.GetValueOrDefault(song.Album) + weight;
            }
        }

        // 3. Co-occurrence: songs that share a playlist (any user) with something this listener loves.
        var playlists = playlistEntries
            .GroupBy(entry => entry.PlaylistId)
            .Select(group => group.Select(entry => entry.SongId).Distinct().ToArray())
            .ToList();
        var coOccurrence = new Dictionary<Guid, (double Score, Guid Via)>();
        foreach (var members in playlists)
        {
            var anchors = members.Where(affinity.ContainsKey).ToArray();
            if (anchors.Length == 0)
            {
                continue;
            }

            var strongest = anchors.OrderByDescending(id => affinity[id]).First();
            foreach (var candidate in members.Where(id => !affinity.ContainsKey(id) && songsById.ContainsKey(id)))
            {
                var score = anchors.Sum(id => affinity[id]) / Math.Sqrt(members.Length);
                var existing = coOccurrence.GetValueOrDefault(candidate);
                coOccurrence[candidate] = (existing.Score + score, existing.Score >= score ? existing.Via : strongest);
            }
        }

        // 4. Similar listeners: users whose likes overlap with ours.
        var myLikes = likes.Where(like => like.UserId == userId).Select(like => like.SongId).ToHashSet();
        var neighbourScore = new Dictionary<Guid, double>();
        if (myLikes.Count > 0)
        {
            foreach (var other in likes.Where(like => like.UserId != userId).GroupBy(like => like.UserId))
            {
                var theirs = other.Select(like => like.SongId).ToHashSet();
                var overlap = theirs.Count(myLikes.Contains);
                if (overlap == 0)
                {
                    continue;
                }

                var similarity = overlap / Math.Sqrt((double)myLikes.Count * theirs.Count);
                foreach (var songId in theirs.Where(id => !myLikes.Contains(id)))
                {
                    neighbourScore[songId] = neighbourScore.GetValueOrDefault(songId) + similarity;
                }
            }
        }

        var playCounts = positivePlays
            .GroupBy(play => play.Play.SongId)
            .ToDictionary(group => group.Key, group => group.Count());
        var maxPlays = playCounts.Count > 0 ? playCounts.Values.Max() : 0;

        // Time-of-day affinity for the "Right now" preset: a small window around
        // the current hour is enough to notice an evening or morning habit.
        var hourAffinity = new Dictionary<Guid, int>();
        foreach (var play in positivePlays)
        {
            var distance = Math.Abs(play.Play.PlayedAt.Hour - now.Hour);
            if (distance > 12)
            {
                distance = 24 - distance;
            }

            if (distance <= 1)
            {
                hourAffinity[play.Play.SongId] = hourAffinity.GetValueOrDefault(play.Play.SongId) + 1;
            }
        }

        var lastPlayed = plays
            .GroupBy(play => play.SongId)
            .ToDictionary(group => group.Key, group => group.Max(play => play.PlayedAt));

        // The sound of the music this listener already plays, layered on top of the
        // seed profile so a seeded queue still follows the wider taste.
        var contentProfile = BuildContentProfile(affinity, songsById, features, libraryCentroid);
        var contentWeight = ContentWeightMin
            + (ContentWeightMax - ContentWeightMin) * Math.Exp(-affinity.Count / ContentWeightTau);

        // What is being played right now. Only a seeded station uses it: the last 45
        // minutes move the profile with the listener, and tracks skipped in that
        // window are pushed away instead of being averaged in. The window starts
        // at the station's own first moment: the client sends it with each request
        // because the first radio call can beat the play row to the server. Older
        // clients fall back to the seed's latest play.
        var liveCutoff = now.AddMinutes(-45);
        if (seedSong is not null)
        {
            var stationStart = context?.StationStartedAt;
            if (stationStart is null || stationStart < liveCutoff)
            {
                var lastSeedPlay = plays
                    .Where(play => play.SongId == seedSong.Id)
                    .Select(play => play.PlayedAt)
                    .DefaultIfEmpty(DateTimeOffset.MinValue)
                    .Max();
                if (lastSeedPlay > liveCutoff)
                {
                    stationStart = lastSeedPlay;
                }
            }

            if (stationStart is { } start)
            {
                // A client clock ahead of the server must not hide the whole window.
                var clamped = start > now ? now : start;
                if (clamped > liveCutoff)
                {
                    liveCutoff = clamped;
                }
            }
        }

        var livePlays = positivePlays.Where(play => play.Play.PlayedAt >= liveCutoff).ToArray();
        var liveSkips = negativePlays.Where(play => play.Play.PlayedAt >= liveCutoff).ToArray();
        ContentProfile? liveProfile = null;
        var liveArtists = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var liveMaxArtist = 0.0;
        if (seedSong is not null)
        {
            var liveAffinity = new Dictionary<Guid, double>();
            foreach (var play in livePlays)
            {
                liveAffinity[play.Play.SongId] = liveAffinity.GetValueOrDefault(play.Play.SongId) + play.Weight;
            }

            // The click that started the station is the strongest live signal. The
            // first request can beat the seed's play row, so a station younger than
            // ten minutes gets the seed itself, weighted like everything heard
            // since: without it the previous vibe would still decide the first
            // batch even though its plays were cut out by the window.
            var youngStation = context?.StationStartedAt is { } started
                && started <= now
                && now - started <= TimeSpan.FromMinutes(10);
            if (youngStation && liveAffinity.GetValueOrDefault(seedSong.Id) <= 0)
            {
                liveAffinity[seedSong.Id] = Math.Max(1, liveAffinity.Values.Sum());
            }

            if (liveAffinity.Count > 0)
            {
                liveProfile = BuildContentProfile(liveAffinity, songsById, features, libraryCentroid);
                foreach (var (songId, weight) in liveAffinity)
                {
                    if (songsById.TryGetValue(songId, out var live) && !string.IsNullOrWhiteSpace(live.Artist))
                    {
                        var artist = live.Artist.Trim();
                        liveArtists[artist] = liveArtists.GetValueOrDefault(artist) + weight;
                        liveMaxArtist = Math.Max(liveMaxArtist, liveArtists[artist]);
                    }
                }
            }
        }

        var rejectedArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rejectedGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var play in liveSkips)
        {
            if (!songsById.TryGetValue(play.Play.SongId, out var skippedLive))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(skippedLive.Artist))
            {
                rejectedArtists.Add(skippedLive.Artist.Trim());
            }

            var genre = skippedLive.Genre?.Trim();
            if (!string.IsNullOrEmpty(genre) && !GenreTags.IsPlaceholder(genre))
            {
                rejectedGenres.Add(genre);
            }
        }

        var recentTaste = BuildRecentTaste(plays, songsById, now);
        var candidates = new List<(RecommendationSong Song, double Score, string Reason)>();
        var freshnessCutoff = now.AddDays(-30);
        foreach (var song in songs)
        {
            if (excluded?.Contains(song.Id) == true || lessSongIds.Contains(song.Id))
            {
                continue; // already queued, or explicitly rejected
            }

            if (!string.IsNullOrWhiteSpace(song.Artist)
                && lessArtists.Contains(song.Artist.Trim()))
            {
                continue; // Not for me covers the artist, not only that one track
            }

            if (seedSong is not null && song.Id == seedSong.Id)
            {
                continue; // the track the queue started from
            }

            if (filters.SameType && seedSong is not null && !SameTypeMatch(song, seedSong))
            {
                continue; // Same type keeps the station on the seed's genre and scene
            }

            var isLiked = myLikes.Contains(song.Id);
            // Rediscover deliberately brings favourites back; the radio may too, with
            // the recency penalty as a cooldown. The other shelves skip them, and so
            // does Discover: a shelf set to zero familiarity must surface new music.
            if (isLiked
                && filters.Preset != "rediscover"
                && (context?.IncludeLiked != true || filters.Familiarity is <= 0.1))
            {
                continue;
            }

            var daysSincePlayed = lastPlayed.TryGetValue(song.Id, out var playedAt)
                ? (double?)(now - playedAt).TotalDays
                : null;
            if (filters.HideRecent && daysSincePlayed is < 7)
            {
                continue;
            }

            if (filters.LikedArtistsOnly
                && !likedArtists.Contains(song.Artist ?? string.Empty))
            {
                continue;
            }

            // Rediscover brings back what the listener once loved: a track played
            // long ago, or a favourite that was liked but never played here. A
            // never-played song nobody liked is not a rediscovery.
            if (filters.Preset == "rediscover")
            {
                var playedLongAgo = daysSincePlayed is >= 21;
                var likedButNeverPlayed = isLiked && daysSincePlayed is null;
                if (!playedLongAgo && !likedButNeverPlayed)
                {
                    continue;
                }
            }

            if (filters.Preset == "deep-cuts"
                && (playCounts.GetValueOrDefault(song.Id) > 2 || daysSincePlayed is < 14))
            {
                continue;
            }

            if (filters.Preset == "fresh"
                && (song.IndexedAt < freshnessCutoff || playCounts.GetValueOrDefault(song.Id) > 2))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(filters.Genre)
                && !string.Equals(song.Genre, filters.Genre, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!OriginMatches(song, filters.Origin))
            {
                continue;
            }

            if (filters.YearFrom is { } yearFrom
                && (song.Year is null || song.Year < yearFrom))
            {
                continue;
            }

            if (filters.YearTo is { } yearTo
                && (song.Year is null || song.Year > yearTo))
            {
                continue;
            }

            RecommendationFeatures? audio = null;
            var hasFeatures = features.TryGetValue(song.Id, out audio);
            // A mood filter can only rank tracks whose features we have.
            if ((filters.Energy is not null || filters.Valence is not null) && !hasFeatures)
            {
                continue;
            }

            var score = 0.0;
            var reasons = new List<(double Weight, string Text)>();

            if (!string.IsNullOrWhiteSpace(song.Artist) && artistWeight.TryGetValue(song.Artist, out var artistScore))
            {
                var weight = Math.Log(1 + artistScore) * 2;
                score += weight;
                reasons.Add((weight, $"Because you like {song.Artist}"));
            }

            if (!string.IsNullOrWhiteSpace(song.Album) && albumWeight.TryGetValue(song.Album, out var albumScore))
            {
                var weight = Math.Log(1 + albumScore) * 1.2;
                score += weight;
                reasons.Add((weight, $"From {song.Album}, an album you play"));
            }

            if (coOccurrence.TryGetValue(song.Id, out var together))
            {
                var weight = Math.Log(1 + together.Score) * 1.5;
                score += weight;
                reasons.Add((weight, $"Often in playlists with {songsById[together.Via].Title}"));
            }

            var seedArtistName = seedSong?.Artist?.Trim();
            if (seedSong is not null
                && !string.IsNullOrWhiteSpace(song.Artist)
                && seedNeighborArtists.TryGetValue(song.Artist.Trim(), out var neighborWeight))
            {
                var weight = Math.Log(1 + neighborWeight) * SeedFollowWeight * 0.5;
                score += weight;
                reasons.Add((weight, string.IsNullOrEmpty(seedArtistName)
                    ? "Played in the same sessions as this track"
                    : $"Often played with {seedArtistName}"));
            }

            if (neighbourScore.TryGetValue(song.Id, out var neighbours))
            {
                var weight = Math.Log(1 + neighbours) * 2;
                score += weight;
                reasons.Add((weight, "Liked by people with similar taste"));
            }

            // Content can either add to every candidate (the default) or only
            // introduce songs that no collaborative signal reached yet, so a strong
            // artist/playlist pick is never reordered by a broad sound match.
            if (settings.UseContent && (!settings.ContentOnlyForDiscovery || score <= 0))
            {
                var content = ContentScore(song, audio, contentProfile);
                if (content.Score > ContentFloor)
                {
                    // Map floor..1 onto 0..weight, so a weak match adds nothing and only
                    // music that really sounds like the profile pulls a pick in.
                    var weight = contentWeight * (content.Score - ContentFloor) / (1 - ContentFloor);
                    score += weight;
                    reasons.Add((weight, content.Reason));
                }
            }

            // The track the listener pressed play on shapes the next picks: its
            // genre and sound come first, then the wider profile adds variety.
            if (settings.UseContent && seedSong is not null && seedProfile is not null)
            {
                var seedMatch = ContentScore(song, audio, seedProfile);
                if (seedMatch.Score > ContentFloor)
                {
                    var weight = SeedContentWeight * (seedMatch.Score - ContentFloor) / (1 - ContentFloor);
                    score += weight;
                    reasons.Add((weight, $"More like {seedSong.Title}"));
                }
            }

            // A Romanian seed stays in Romanian company, and a Latin one in Latin
            // company, before the wider family takes over.
            if (seedSong is not null)
            {
                var sceneWeight = SeedSceneBoost(
                    seedGenre, seedFamily, seedOrigin, song.Genre, OriginGroup(song));
                if (sceneWeight > 0)
                {
                    score += sceneWeight;
                    reasons.Add((sceneWeight, $"More like {seedSong.Title}"));
                }
            }

            // The short-term mood: genres and scenes played in the last few days
            // pull matching tracks forward, so a Latin pop run recommends Latin pop
            // instead of only the average of the last month.
            if (recentTaste is not null)
            {
                var recentWeight = recentTaste.Boost(song.Genre, song.Country);
                if (recentWeight > 0)
                {
                    score += recentWeight;
                    var playedGenre = EffectiveGenre(song.Genre);
                    reasons.Add((recentWeight * 0.6, playedGenre is null
                        ? "Matches what you've been playing"
                        : $"Because you've been playing {playedGenre}"));
                }
            }

            // The learned habit: tracks this listener usually plays right after the
            // seed. It can cross genres, which is the point.
            if (seedSong is not null && seedFollows.TryGetValue(song.Id, out var follows))
            {
                var weight = Math.Log(1 + follows) * SeedFollowWeight;
                score += weight;
                reasons.Add((weight, $"You often play this after {seedSong.Title}"));
            }

            // A skipped track and its artist lose ground even when they would score.
            if (skipBySong.TryGetValue(song.Id, out var skippedWeight))
            {
                score /= 1 + Math.Min(2.0, skippedWeight);
            }

            if (!string.IsNullOrWhiteSpace(song.Artist)
                && skipByArtist.TryGetValue(song.Artist.Trim(), out var skippedArtist))
            {
                score /= 1 + 0.5 * Math.Min(2.0, skippedArtist);
            }

            if (score <= 0)
            {
                continue;
            }

            // Prefer things not heard lately, so the shelf doesn't just replay the last session.
            // Familiar mode softens the cooldown: a favourite played three days ago is
            // exactly what that shelf is for, while an unplayed track stops winning.
            if (settings.UseRecency)
            {
                var familiarMode = filters.Familiarity is >= 0.7;
                if (daysSincePlayed is { } days)
                {
                    score *= days < 1
                        ? 0.25
                        : days < 7
                            ? (familiarMode ? 0.85 : 0.6)
                            : 0.9;
                }
                else
                {
                    score *= familiarMode ? 0.95 : 1.15;
                }
            }

            if (filters.Preset == "right-now" && hourAffinity.ContainsKey(song.Id))
            {
                score *= 1.3;
                reasons.Add((score, "You usually play this around now"));
            }

            if (filters.Preset == "rediscover")
            {
                score *= 1.35;
                reasons.Add((score, "A favourite you haven't played in a while"));
            }

            if (filters.Preset == "deep-cuts")
            {
                score *= 1.3;
                reasons.Add((score, "A deep cut from your library"));
            }

            if (filters.Preset == "fresh")
            {
                score *= 1.3;
                reasons.Add((score, "New in your library"));
            }

            // 0 means discovery, 1 means the listener's habits; 0.5 is neutral.
            if (filters.Familiarity is { } familiarity && maxPlays > 0)
            {
                var known = Math.Log(1 + playCounts.GetValueOrDefault(song.Id)) / Math.Log(1 + maxPlays);
                // A like is a strong "I know this" even when it was never played here.
                if (isLiked)
                {
                    known = Math.Max(known, 0.7);
                }

                score *= 0.6 + 0.9 * (familiarity * known + (1 - familiarity) * (1 - known));
            }

            if (!string.IsNullOrWhiteSpace(song.Artist) && moreArtists.Contains(song.Artist))
            {
                score *= 1.35;
                reasons.Add((score * 0.7, "More like this, as you asked"));
            }

            if (!string.IsNullOrWhiteSpace(song.Album) && moreAlbums.Contains(song.Album))
            {
                score *= 1.2;
            }

            if (!string.IsNullOrWhiteSpace(song.Artist) && lessArtists.Contains(song.Artist))
            {
                score *= 0.55;
            }

            if (!string.IsNullOrWhiteSpace(song.Album) && lessAlbums.Contains(song.Album))
            {
                score *= 0.7;
            }

            if (scoreMultipliers?.TryGetValue(song.Id, out var multiplier) == true)
            {
                score *= multiplier;
            }

            if (audio is not null && (filters.Energy is not null || filters.Valence is not null))
            {
                if (filters.Energy is { } energy)
                {
                    var closeness = 1 - Math.Min(1, Math.Abs(audio.Energy - energy));
                    score *= 0.45 + 1.3 * closeness;
                }

                if (filters.Valence is { } valence)
                {
                    var closeness = 1 - Math.Min(1, Math.Abs(audio.Valence - valence));
                    score *= 0.45 + 1.3 * closeness;
                }

                reasons.Add((score * 0.75, "Matches the mood you picked"));
            }

            // Live session fit: what the listener plays now matters more than the
            // long history. The multiplier is bounded so it moves the order without
            // erasing a strong, separate signal.
            if (liveProfile is not null)
            {
                var fit = 0.65 * ContentScore(song, audio, liveProfile).Score;
                if (!string.IsNullOrWhiteSpace(song.Artist)
                    && liveArtists.TryGetValue(song.Artist.Trim(), out var liveArtist)
                    && liveMaxArtist > 0)
                {
                    fit += 0.35 * Math.Min(1, liveArtist / liveMaxArtist);
                }

                score *= 0.7 + 0.8 * Math.Clamp(fit, 0, 1);

                if (!string.IsNullOrWhiteSpace(song.Artist)
                    && rejectedArtists.Contains(song.Artist.Trim()))
                {
                    score *= 0.75;
                }

                var genre = song.Genre?.Trim();
                if (!string.IsNullOrEmpty(genre)
                    && !GenreTags.IsPlaceholder(genre)
                    && rejectedGenres.Contains(genre))
                {
                    score *= 0.8;
                }
            }

            if (popularity is not null)
            {
                score *= popularity.Multiplier(song);
            }

            var rankedScore = sampling ? Perturb(score, song.Id, settings) : score;
            candidates.Add((song, rankedScore, reasons.OrderByDescending(reason => reason.Weight).First().Text));
        }

        var picked = new List<RecommendationResult>();
        if (count <= 0 || candidates.Count == 0)
        {
            return picked.ToArray();
        }

        if (!settings.UseDiversity)
        {
            return candidates
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Song.Title, StringComparer.OrdinalIgnoreCase)
                .Take(count)
                .Select(item => new RecommendationResult(item.Song.Id, item.Reason))
                .ToArray();
        }

        var artistCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // How many leading picks the seed lane owns; the artist-gap pass below must
        // not shuffle them, or spacing two tracks by the same artist would pull a
        // different genre into the station's opening.
        var protectedLead = 0;
        // A seeded station starts in the seed's lane: the listener just pressed play
        // on that track, so the first picks share its artist, album, genre or sound,
        // or one of the tracks this listener usually pairs with it. Once the lane
        // runs out the ordinary ranking and its diversity fill the station.
        if (seedSong is not null)
        {
            var lane = candidates
                .Where(candidate => IsSeedLane(candidate.Song, seedSong, seedProfile, features)
                    || seedFollows.ContainsKey(candidate.Song.Id))
                .ToList();
            if (lane.Count > 0)
            {
                var leadCount = Math.Min(count, Math.Max(3, count / 2));
                var originLane = new List<(RecommendationSong Song, double Score, string Reason)>();
                if (seedOrigin is not null)
                {
                    originLane = lane
                        .Where(candidate => string.Equals(
                            OriginGroup(candidate.Song),
                            seedOrigin,
                            StringComparison.OrdinalIgnoreCase))
                        .ToList();
                }

                if (originLane.Count > 0)
                {
                    picked.AddRange(PickDiverse(originLane, leadCount, artistCounts));
                    if (picked.Count < leadCount)
                    {
                        var pickedIds = picked.Select(item => item.SongId).ToHashSet();
                        var restLane = lane
                            .Where(candidate => !pickedIds.Contains(candidate.Song.Id))
                            .ToList();
                        picked.AddRange(PickDiverse(
                            restLane,
                            leadCount - picked.Count,
                            artistCounts));
                    }
                }
                else
                {
                    picked.AddRange(PickDiverse(lane, leadCount, artistCounts));
                }

                protectedLead = picked.Count;
                var taken = picked.Select(result => result.SongId).ToHashSet();
                candidates = candidates
                    .Where(candidate => !taken.Contains(candidate.Song.Id))
                    .ToList();
            }
        }

        picked.AddRange(PickDiverse(candidates, count - picked.Count, artistCounts));
        var minArtistGap = context?.MinArtistGap ?? 0;
        if (minArtistGap > 0)
        {
            SpaceArtists(picked, songsById, minArtistGap, protectedLead);
        }

        return picked.ToArray();
    }

    /// <summary>
    /// Tracks to widen the shelf: songs by artists the listener has barely played
    /// (0–1 plays) and has never played here, scored only on sound, genre family
    /// and playlist co-occurrence — no artist or album affinity — so the same few
    /// artists cannot fill the whole shelf. A station can pass its seed track so
    /// the same picks stay in the vibe of the queue rather than the whole history.
    /// </summary>
    public static RecommendationResult[] Explore(
        Guid userId,
        RecommendationSnapshot snapshot,
        DateTimeOffset asOf,
        RecommendationFilters filters,
        int count,
        IReadOnlySet<Guid>? excluded,
        RecommendationOptions? options = null,
        Guid? seedSongId = null,
        IReadOnlyDictionary<Guid, double>? scoreMultipliers = null)
    {
        var settings = options ?? new RecommendationOptions();
        if (count <= 0)
        {
            return [];
        }

        var songs = snapshot.Songs.Where(song => song.IndexedAt <= asOf).ToArray();
        // A pure-explore shelf only makes sense once there is a real catalog to
        // mine; a handful of tracks is already fully covered by the normal shelf.
        if (songs.Length < 40)
        {
            return [];
        }

        var songsById = songs.ToDictionary(song => song.Id);
        var plays = snapshot.Plays.Where(play => play.PlayedAt <= asOf).ToArray();
        var likes = snapshot.Likes.Where(like => like.LikedAt <= asOf && like.UserId == userId).ToArray();
        var playlistEntries = snapshot.PlaylistEntries.Where(entry => entry.AddedAt <= asOf).ToArray();
        var features = snapshot.Features;

        var songPlays = new Dictionary<Guid, int>();
        var artistPlays = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var play in plays)
        {
            songPlays[play.SongId] = songPlays.GetValueOrDefault(play.SongId) + 1;
            if (songsById.TryGetValue(play.SongId, out var played)
                && !string.IsNullOrWhiteSpace(played.Artist))
            {
                var playedArtist = played.Artist.Trim();
                artistPlays[playedArtist] = artistPlays.GetValueOrDefault(playedArtist) + 1;
            }
        }

        var likedSongs = likes.Select(like => like.SongId).ToHashSet();
        var likedArtists = new HashSet<string>(
            likes
                .Select(like => songsById.GetValueOrDefault(like.SongId)?.Artist?.Trim())
                .Where(artist => !string.IsNullOrEmpty(artist))
                .Select(artist => artist!),
            StringComparer.OrdinalIgnoreCase);

        // "Not for me" is a rejection, not an affinity: the explore shelf must
        // honour it too, or the same rejected discovery comes back on the next
        // Home load and after an explicit refresh.
        var lessSongIds = new HashSet<Guid>();
        var lessArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var feedback in snapshot.Feedback.Where(entry => entry.CreatedAt <= asOf))
        {
            if (feedback.Kind != "less")
            {
                continue;
            }

            lessSongIds.Add(feedback.SongId);
            if (songsById.TryGetValue(feedback.SongId, out var rejected)
                && !string.IsNullOrWhiteSpace(rejected.Artist))
            {
                lessArtists.Add(rejected.Artist.Trim());
            }
        }

        // A 30-day profile: what the listener is into now, not the whole history.
        var recentAffinity = new Dictionary<Guid, double>();
        foreach (var play in plays.Where(play => play.PlayedAt >= asOf.AddDays(-30)))
        {
            var weight = Engagement(play)
                * (play.FromRecommendation ? RecommendationPlayWeight : 1.0)
                * Math.Pow(0.5, Math.Max(0, (asOf - play.PlayedAt).TotalDays) / PlayHalfLifeDays);
            if (weight > 0)
            {
                recentAffinity[play.SongId] = recentAffinity.GetValueOrDefault(play.SongId) + weight;
            }
        }

        var centroid = ContentSimilarity.Centroid(
            songs.Select(song => ContentSimilarity.Vector(features.GetValueOrDefault(song.Id))));
        if (recentAffinity.Count == 0)
        {
            return [];
        }

        var profile = BuildContentProfile(recentAffinity, songsById, features, centroid);
        // A station's explore picks stay in the seed's lane: the new artist must
        // sound like (or belong to the genre family of) the track the listener
        // started from, not just like the wider history.
        var seedSong = seedSongId is { } seedId && songsById.TryGetValue(seedId, out var seedEntity)
            ? seedEntity
            : null;
        var seedProfile = seedSong is null
            ? null
            : BuildContentProfile(
                new Dictionary<Guid, double> { [seedSong.Id] = 1 },
                songsById,
                features,
                centroid);
        var seedGenre = EffectiveGenre(seedSong?.Genre);
        var seedFamily = GenreFamilies.Of(seedGenre);
        var seedOrigin = OriginGroup(seedSong);
        var sampling = settings.SamplingSeed is not null && settings.SamplingTemperature > 0;

        var coOccurrence = ExploreCoOccurrence(userId, playlistEntries, recentAffinity);
        var popularity = settings.UseExternalPopularity
            ? BuildPopularityModel(
                songs,
                plays.Length + likes.Length + playlistEntries.Count(entry => entry.UserId == userId))
            : null;

        var pool = new List<(RecommendationSong Song, double Score, string Reason)>();
        foreach (var song in songs)
        {
            if (excluded?.Contains(song.Id) == true
                || lessSongIds.Contains(song.Id)
                || songPlays.GetValueOrDefault(song.Id) > 0
                || likedSongs.Contains(song.Id))
            {
                continue;
            }

            var artist = song.Artist?.Trim();
            if (!string.IsNullOrEmpty(artist)
                && (artistPlays.GetValueOrDefault(artist) > 1 || lessArtists.Contains(artist)))
            {
                continue;
            }

            if (filters.LikedArtistsOnly && !likedArtists.Contains(artist ?? string.Empty))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(filters.Genre)
                && !string.Equals(song.Genre, filters.Genre, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!OriginMatches(song, filters.Origin))
            {
                continue;
            }

            if (filters.YearFrom is { } yearFrom && (song.Year is null || song.Year < yearFrom))
            {
                continue;
            }

            if (filters.YearTo is { } yearTo && (song.Year is null || song.Year > yearTo))
            {
                continue;
            }

            var audio = features.GetValueOrDefault(song.Id);
            if ((filters.Energy is not null || filters.Valence is not null) && audio is null)
            {
                continue;
            }

            var score = 0.0;
            var soundMatch = false;
            if (profile is not null)
            {
                var content = ContentScore(song, audio, profile);
                score += content.Score;
                soundMatch = content.Score > 0;
            }

            if (coOccurrence.TryGetValue(song.Id, out var together))
            {
                score += 0.4 * Math.Log(1 + together);
            }

            if (seedProfile is not null)
            {
                var seedMatch = ContentScore(song, audio, seedProfile);
                if (seedMatch.Score > ContentFloor)
                {
                    score += SeedContentWeight
                        * (seedMatch.Score - ContentFloor) / (1 - ContentFloor);
                    soundMatch = true;
                }
            }

            if (seedSong is not null)
            {
                var sceneWeight = SeedSceneBoost(
                    seedGenre, seedFamily, seedOrigin, song.Genre, OriginGroup(song));
                if (sceneWeight > 0)
                {
                    score += sceneWeight;
                    soundMatch = true;
                }
            }

            if (scoreMultipliers?.TryGetValue(song.Id, out var multiplier) == true)
            {
                score *= multiplier;
            }

            if (popularity is not null)
            {
                score *= popularity.Multiplier(song);
            }

            if (audio is not null)
            {
                if (filters.Energy is { } energy)
                {
                    var closeness = 1 - Math.Min(1, Math.Abs(audio.Energy - energy));
                    score *= 0.45 + 1.3 * closeness;
                }

                if (filters.Valence is { } valence)
                {
                    var closeness = 1 - Math.Min(1, Math.Abs(audio.Valence - valence));
                    score *= 0.45 + 1.3 * closeness;
                }
            }

            var reason = soundMatch
                ? "A new artist that sounds like your music"
                : "A new artist to explore";
            var rankedScore = sampling ? Perturb(score, song.Id, settings) : score;
            pool.Add((song, rankedScore, reason));
        }

        if (pool.Count == 0)
        {
            return [];
        }

        var picked = new List<RecommendationResult>();
        var usedArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ranked = pool
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Song.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Song.Id);
        foreach (var item in ranked)
        {
            var itemArtist = item.Song.Artist?.Trim();
            if (!string.IsNullOrEmpty(itemArtist) && !usedArtists.Add(itemArtist))
            {
                continue;
            }

            picked.Add(new RecommendationResult(item.Song.Id, item.Reason));
            if (picked.Count >= count)
            {
                break;
            }
        }

        return picked.ToArray();
    }

    /// <summary>
    /// Playlist co-occurrence over the listener's recent top songs, used by the
    /// explore pick without any artist affinity.
    /// </summary>
    private static Dictionary<Guid, double> ExploreCoOccurrence(
        Guid userId,
        IReadOnlyList<RecommendationPlaylistEntry> entries,
        IReadOnlyDictionary<Guid, double> affinity)
    {
        var coOccurrence = new Dictionary<Guid, double>();
        if (affinity.Count == 0)
        {
            return coOccurrence;
        }

        var top = affinity
            .OrderByDescending(pair => pair.Value)
            .Take(40)
            .Select(pair => pair.Key)
            .ToHashSet();
        foreach (var playlist in entries.Where(entry => entry.UserId == userId).GroupBy(entry => entry.PlaylistId))
        {
            var ids = playlist.Select(entry => entry.SongId).ToArray();
            if (!ids.Any(top.Contains))
            {
                continue;
            }

            foreach (var id in ids)
            {
                coOccurrence[id] = coOccurrence.GetValueOrDefault(id) + 1;
            }
        }

        return coOccurrence;
    }

    /// <summary>
    /// Songs that sound like one chosen track, independent of the listener's
    /// history and the Home filters: a direct "more like this song" list. Familiar
    /// and unfamiliar library tracks compete on the same content score, with a
    /// small boost for the same artist or album so a seed without audio features
    /// still returns its neighbours.
    /// </summary>
    public static RecommendationResult[] RankSimilar(
        Guid seedSongId,
        IReadOnlyList<RecommendationSong> songs,
        IReadOnlyDictionary<Guid, RecommendationFeatures> features,
        int count)
    {
        if (count <= 0)
        {
            return [];
        }

        var songsById = songs.ToDictionary(song => song.Id);
        if (!songsById.TryGetValue(seedSongId, out var seed))
        {
            return [];
        }

        var centroid = ContentSimilarity.Centroid(
            songs.Select(song => ContentSimilarity.Vector(features.GetValueOrDefault(song.Id))));
        var profile = BuildContentProfile(
            new Dictionary<Guid, double> { [seed.Id] = 1 },
            songsById,
            features,
            centroid);
        var seedGenre = EffectiveGenre(seed.Genre);
        var seedFamily = GenreFamilies.Of(seedGenre);
        var seedOrigin = OriginGroup(seed);

        return songs
            .Where(song => song.Id != seed.Id)
            .Select(song =>
            {
                var sameArtist = SameText(seed.Artist, song.Artist);
                var sameAlbum = sameArtist && SameText(seed.Album, song.Album);
                var match = ContentScore(song, features.GetValueOrDefault(song.Id), profile);
                var scene = SeedSceneBoost(
                    seedGenre, seedFamily, seedOrigin, song.Genre, OriginGroup(song));
                var score = match.Score
                    + (sameArtist ? 0.12 : 0)
                    + (sameAlbum ? 0.06 : 0)
                    + (scene > 0 ? 0.12 * Math.Min(1, scene / SeedOriginWeight) : 0);
                return (Song: song, Score: score, SameArtist: sameArtist, SameAlbum: sameAlbum);
            })
            .Where(item => item.Score > 0.05)
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Song.Title, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .Select(item => new RecommendationResult(
                item.Song.Id,
                SimilarReason(seed, item.Song, item.SameArtist, item.SameAlbum)))
            .ToArray();
    }

    private static bool SameText(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left)
        && !string.IsNullOrWhiteSpace(right)
        && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string SimilarReason(
        RecommendationSong seed,
        RecommendationSong song,
        bool sameArtist,
        bool sameAlbum)
    {
        if (sameAlbum && !string.IsNullOrWhiteSpace(song.Album))
        {
            return "From the same album";
        }

        if (sameArtist && !string.IsNullOrWhiteSpace(song.Artist))
        {
            return "Same artist";
        }

        return $"Similar to {seed.Title}";
    }

    /// <summary>
    /// Whether a track belongs to the starting track's lane: the same artist or
    /// album, the same genre, or a sound close enough to it. The lane is what the
    /// first picks of a seeded station stay in before the wider taste takes over.
    /// </summary>
    private static bool IsSeedLane(
        RecommendationSong song,
        RecommendationSong seed,
        ContentProfile? profile,
        IReadOnlyDictionary<Guid, RecommendationFeatures> features)
    {
        var artist = seed.Artist?.Trim();
        if (!string.IsNullOrEmpty(artist)
            && string.Equals(song.Artist?.Trim(), artist, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var album = seed.Album?.Trim();
        if (!string.IsNullOrEmpty(album)
            && string.Equals(song.Album?.Trim(), album, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var genre = seed.Genre?.Trim();
        if (!string.IsNullOrEmpty(genre)
            && !GenreTags.IsPlaceholder(genre)
            && string.Equals(song.Genre?.Trim(), genre, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var seedFamily = GenreFamilies.Of(genre);
        if (seedFamily is not null
            && string.Equals(GenreFamilies.Of(song.Genre), seedFamily, StringComparison.Ordinal))
        {
            return true;
        }

        var seedOrigin = OriginFamilies.EffectiveGroup(seed.Country, genre);
        if (seedOrigin is not null
            && string.Equals(
                OriginFamilies.EffectiveGroup(song.Country, song.Genre),
                seedOrigin,
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return profile is not null
            && profile.HasAudio
            && features.TryGetValue(song.Id, out var audio)
            && ContentScore(song, audio, profile).Score >= SeedLeadFloor;
    }

    /// <summary>
    /// Adds seeded Gumbel noise to a candidate's log score, so a rotation of the
    /// seed reorders a few picks while the strongest still win most of the time.
    /// With no seed (the offline evaluator, tests) the score is returned unchanged.
    /// </summary>
    private static double Perturb(double score, Guid songId, RecommendationOptions settings)
    {
        if (settings.SamplingSeed is not { } seed
            || settings.SamplingTemperature <= 0
            || score <= 0)
        {
            return score;
        }

        return Math.Exp(Math.Log(score) + settings.SamplingTemperature * Gumbel(songId, seed));
    }

    private static double Gumbel(Guid songId, int seed)
    {
        var hash = StableHash(songId, seed);
        // A uniform in (0, 1): a zero would make the double log undefined.
        var unit = ((hash & 0xFFFFFF) + 1) / 16_777_217.0;
        return -Math.Log(-Math.Log(unit));
    }

    private static string ArtistKey(RecommendationSong song) =>
        string.IsNullOrWhiteSpace(song.Artist) ? string.Empty : song.Artist.Trim();

    /// <summary>
    /// Reorders a batch so the same artist is at least <paramref name="gap"/> picks
    /// apart when the pool allows it (the radio queue uses five).
    /// </summary>
    private static void SpaceArtists(
        List<RecommendationResult> picked,
        IReadOnlyDictionary<Guid, RecommendationSong> songsById,
        int gap,
        int protectedLead = 0)
    {
        for (var index = protectedLead; index < picked.Count; index++)
        {
            if (!songsById.TryGetValue(picked[index].SongId, out var song))
            {
                continue;
            }

            var artist = ArtistKey(song);
            if (artist.Length == 0 || !AppearsWithin(picked, index, gap, artist, songsById))
            {
                continue;
            }

            for (var swap = index + 1; swap < picked.Count; swap++)
            {
                if (!songsById.TryGetValue(picked[swap].SongId, out var other))
                {
                    continue;
                }

                var otherArtist = ArtistKey(other);
                if (otherArtist.Length == 0
                    || AppearsWithin(picked, index, gap, otherArtist, songsById))
                {
                    continue;
                }

                (picked[index], picked[swap]) = (picked[swap], picked[index]);
                break;
            }
        }
    }

    private static bool AppearsWithin(
        List<RecommendationResult> picked,
        int index,
        int gap,
        string artist,
        IReadOnlyDictionary<Guid, RecommendationSong> songsById)
    {
        var start = Math.Max(0, index - gap);
        for (var probe = start; probe < index; probe++)
        {
            if (songsById.TryGetValue(picked[probe].SongId, out var other)
                && string.Equals(ArtistKey(other), artist, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Greedy pick with a firm penalty for repeating an artist, so one artist
    /// cannot fill a shelf. A max-heap avoids re-sorting the whole pool on every
    /// pick: only the picked artist's entries change score, so a stale entry is
    /// re-scored and pushed back once when it surfaces.
    /// </summary>
    private static RecommendationResult[] PickDiverse(
        IReadOnlyList<(RecommendationSong Song, double Score, string Reason)> candidates,
        int count,
        Dictionary<string, int>? sharedArtistCounts = null)
    {
        var picked = new List<RecommendationResult>();
        if (count <= 0)
        {
            return [];
        }

        var artistCounts = sharedArtistCounts
            ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var rankComparer = Comparer<(double Adjusted, string Title, Guid Id)>.Create((left, right) =>
        {
            var byScore = right.Adjusted.CompareTo(left.Adjusted);
            if (byScore != 0)
            {
                return byScore;
            }

            var byTitle = string.Compare(left.Title, right.Title, StringComparison.OrdinalIgnoreCase);
            return byTitle != 0 ? byTitle : left.Id.CompareTo(right.Id);
        });
        var heap = new PriorityQueue<
            (RecommendationSong Song, double Score, string Reason, int ArtistCount),
            (double Adjusted, string Title, Guid Id)>(rankComparer);
        foreach (var candidate in candidates)
        {
            heap.Enqueue(
                (candidate.Song, candidate.Score, candidate.Reason, 0),
                (candidate.Score, candidate.Song.Title, candidate.Song.Id));
        }

        while (picked.Count < count && heap.TryDequeue(out var entry, out _))
        {
            var artist = entry.Song.Artist ?? string.Empty;
            var currentCount = artistCounts.GetValueOrDefault(artist);
            if (entry.ArtistCount != currentCount)
            {
                // The artist was picked since this entry was queued, so its penalty
                // changed: re-score it and let the heap order it again.
                var adjusted = entry.Score / (1 + 1.6 * currentCount);
                heap.Enqueue(
                    (entry.Song, entry.Score, entry.Reason, currentCount),
                    (adjusted, entry.Song.Title, entry.Song.Id));
                continue;
            }

            picked.Add(new RecommendationResult(entry.Song.Id, entry.Reason));
            artistCounts[artist] = currentCount + 1;
        }

        return picked.ToArray();
    }

    /// <summary>
    /// The community shelf: tracks other listeners play that this listener has not
    /// played or liked yet. A listener whose own plays overlap with ours counts for
    /// more, so the shelf reflects similar taste instead of raw popularity. With no
    /// history yet it falls back to what everyone else plays most, and the Home
    /// content filters (genre, era, mood, liked artists) apply as on every shelf.
    /// </summary>
    public static RecommendationResult[] Community(
        Guid userId,
        RecommendationSnapshot snapshot,
        IReadOnlyList<RecommendationCommunityPlay> communityPlays,
        DateTimeOffset asOf,
        RecommendationFilters filters,
        int count)
    {
        var songs = snapshot.Songs.Where(song => song.IndexedAt <= asOf).ToArray();
        if (songs.Length == 0 || count <= 0 || communityPlays.Count == 0)
        {
            return [];
        }

        var songsById = songs.ToDictionary(song => song.Id);
        var features = snapshot.Features;
        var now = asOf;

        // Everything this listener already knows: a pick must be new to them.
        var mine = new HashSet<Guid>(
            snapshot.Likes.Where(like => like.UserId == userId).Select(like => like.SongId));
        foreach (var play in snapshot.Plays.Where(play => play.PlayedAt <= asOf))
        {
            mine.Add(play.SongId);
        }

        double Weight(int? listened, bool? completed, bool? skipped, int? duration, DateTimeOffset playedAt)
        {
            var ageDays = Math.Max(0, (now - playedAt).TotalDays);
            return Math.Max(0, Engagement(listened, completed, skipped, duration))
                * Math.Pow(0.5, ageDays / PlayHalfLifeDays);
        }

        // My own habits, so the similarity compares how much, not just whether.
        var myWeights = new Dictionary<Guid, double>();
        foreach (var play in snapshot.Plays.Where(play => play.PlayedAt <= asOf && songsById.ContainsKey(play.SongId)))
        {
            var weight = Weight(
                play.ListenedSeconds, play.Completed, play.Skipped, play.DurationSeconds, play.PlayedAt);
            if (weight > 0)
            {
                myWeights[play.SongId] = myWeights.GetValueOrDefault(play.SongId) + weight;
            }
        }

        foreach (var like in snapshot.Likes.Where(like => like.UserId == userId && like.LikedAt <= asOf))
        {
            if (songsById.ContainsKey(like.SongId))
            {
                myWeights[like.SongId] = myWeights.GetValueOrDefault(like.SongId) + 3;
            }
        }

        var likedArtists = snapshot.Likes
            .Where(like => like.UserId == userId && like.LikedAt <= asOf)
            .Select(like => songsById.GetValueOrDefault(like.SongId)?.Artist?.Trim())
            .Where(artist => !string.IsNullOrEmpty(artist))
            .Select(artist => artist!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lessSongIds = new HashSet<Guid>();
        var lessArtists = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var feedback in snapshot.Feedback.Where(row => row.CreatedAt <= asOf && row.Kind == "less"))
        {
            lessSongIds.Add(feedback.SongId);
            if (songsById.TryGetValue(feedback.SongId, out var rejected)
                && !string.IsNullOrWhiteSpace(rejected.Artist))
            {
                lessArtists.Add(rejected.Artist.Trim());
            }
        }

        // Each other listener's history, recency-decayed like our own affinity.
        var listeners = new Dictionary<Guid, Dictionary<Guid, double>>();
        foreach (var play in communityPlays)
        {
            if (play.UserId == userId || play.PlayedAt > asOf || !songsById.ContainsKey(play.SongId))
            {
                continue;
            }

            var weights = listeners.TryGetValue(play.UserId, out var existing)
                ? existing
                : listeners[play.UserId] = new Dictionary<Guid, double>();
            var weight = Weight(
                play.ListenedSeconds, play.Completed, play.Skipped, play.DurationSeconds, play.PlayedAt);
            if (weight <= 0)
            {
                continue;
            }

            weights[play.SongId] = weights.GetValueOrDefault(play.SongId) + weight;
        }

        var myNorm = Math.Sqrt(myWeights.Values.Sum(weight => weight * weight));
        var scores = new Dictionary<Guid, double>();
        var popularity = new Dictionary<Guid, double>();
        foreach (var weights in listeners.Values)
        {
            var theirNorm = Math.Sqrt(weights.Values.Sum(weight => weight * weight));
            var dot = 0.0;
            foreach (var (songId, weight) in myWeights)
            {
                if (weights.TryGetValue(songId, out var theirs))
                {
                    dot += weight * theirs;
                }
            }

            var similarity = myNorm > 0 && theirNorm > 0 ? dot / (myNorm * theirNorm) : 0;
            foreach (var (songId, weight) in weights)
            {
                popularity[songId] = popularity.GetValueOrDefault(songId) + weight;
                if (similarity <= 0 || mine.Contains(songId))
                {
                    continue;
                }

                scores[songId] = scores.GetValueOrDefault(songId) + similarity * weight;
            }
        }

        // No taste to compare yet (or no neighbour has anything new): fall back to
        // what the whole server plays, which is still "what other listeners hear".
        var usingPopularity = scores.Count == 0;
        var pool = usingPopularity ? popularity : scores;
        var reason = usingPopularity
            ? "Played a lot on this server"
            : "Played by listeners with similar taste";

        var freshnessCutoff = now.AddDays(-30);
        var moodActive = filters.Energy is not null || filters.Valence is not null;
        var candidates = new List<(RecommendationSong Song, double Score, string Reason)>();
        foreach (var song in songs)
        {
            if (!pool.TryGetValue(song.Id, out var score) || score <= 0)
            {
                continue;
            }

            if (mine.Contains(song.Id) || lessSongIds.Contains(song.Id))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(filters.Genre)
                && !string.Equals(song.Genre, filters.Genre, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!OriginMatches(song, filters.Origin))
            {
                continue;
            }

            if (filters.YearFrom is { } yearFrom && (song.Year is null || song.Year < yearFrom))
            {
                continue;
            }

            if (filters.YearTo is { } yearTo && (song.Year is null || song.Year > yearTo))
            {
                continue;
            }

            if (filters.LikedArtistsOnly && !likedArtists.Contains(song.Artist ?? string.Empty))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(song.Artist) && lessArtists.Contains(song.Artist))
            {
                continue;
            }

            if (filters.Preset == "fresh" && song.IndexedAt < freshnessCutoff)
            {
                continue;
            }

            var audio = features.GetValueOrDefault(song.Id);
            if (moodActive && audio is null)
            {
                continue;
            }

            if (audio is not null)
            {
                if (filters.Energy is { } energy)
                {
                    var closeness = 1 - Math.Min(1, Math.Abs(audio.Energy - energy));
                    score *= 0.45 + 1.3 * closeness;
                }

                if (filters.Valence is { } valence)
                {
                    var closeness = 1 - Math.Min(1, Math.Abs(audio.Valence - valence));
                    score *= 0.45 + 1.3 * closeness;
                }
            }

            candidates.Add((song, score, reason));
        }

        return candidates.Count == 0 ? [] : PickDiverse(candidates, count);
    }

    private static string? EffectiveGenre(string? genre)
    {
        var trimmed = genre?.Trim();
        return string.IsNullOrEmpty(trimmed) || GenreTags.IsPlaceholder(trimmed)
            ? null
            : trimmed;
    }

    private static string? OriginGroup(RecommendationSong? song) =>
        song is null
            ? null
            : OriginFamilies.EffectiveGroup(song.Country, song.Genre);

    private static bool OriginMatches(RecommendationSong song, string? origin) =>
        string.IsNullOrEmpty(origin)
        || string.Equals(OriginGroup(song), origin, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Strict "same type" match for the Same type tuner: the candidate shares
    /// the seed's artist/album, or its scene and genre family. When the seed has
    /// both a scene and a genre, a fully tagged candidate has to match both; a
    /// candidate missing one tag can still match on the other, so a sparsely
    /// tagged library does not go silent.
    /// </summary>
    private static bool SameTypeMatch(RecommendationSong song, RecommendationSong seed)
    {
        if (SameText(song.Artist, seed.Artist) || SameText(song.Album, seed.Album))
        {
            return true;
        }

        var seedGenre = EffectiveGenre(seed.Genre);
        var songGenre = EffectiveGenre(song.Genre);
        var seedFamily = GenreFamilies.Of(seedGenre);
        var songFamily = GenreFamilies.Of(songGenre);
        var genreMatch = seedGenre is not null
            && songGenre is not null
            && (string.Equals(seedGenre, songGenre, StringComparison.OrdinalIgnoreCase)
                || (seedFamily is not null
                    && string.Equals(seedFamily, songFamily, StringComparison.Ordinal)));

        var seedOrigin = OriginGroup(seed);
        var songOrigin = OriginGroup(song);
        var originMatch = seedOrigin is not null
            && songOrigin is not null
            && string.Equals(seedOrigin, songOrigin, StringComparison.OrdinalIgnoreCase);

        if (seedOrigin is not null && seedGenre is not null)
        {
            return songOrigin is not null && songGenre is not null
                ? originMatch && genreMatch
                : originMatch || genreMatch;
        }

        if (seedOrigin is not null)
        {
            return originMatch;
        }

        return seedGenre is not null && genreMatch;
    }

    /// <summary>
    /// Extra score for a candidate in the seed's own scene: the same origin group
    /// (Romanian, Latin, English) leads, then the same genre, then its family.
    /// The group folds countries that share a language, so a Romanian seed also
    /// matches a Moldovan track and a Spanish seed an Argentine one. Without an
    /// origin cue this is only the genre-family preference the seed lane already
    /// had, so untagged libraries rank as before.
    /// </summary>
    private static double SeedSceneBoost(
        string? seedGenre,
        string? seedFamily,
        string? seedOrigin,
        string? songGenre,
        string? songOrigin)
    {
        var candidate = EffectiveGenre(songGenre);
        var boost = 0.0;
        if (candidate is not null)
        {
            if (seedGenre is not null
                && string.Equals(candidate, seedGenre, StringComparison.OrdinalIgnoreCase))
            {
                boost += SeedGenreWeight;
            }
            else if (seedFamily is not null
                && string.Equals(GenreFamilies.Of(candidate), seedFamily, StringComparison.Ordinal))
            {
                boost += SeedFamilyWeight;
            }
        }

        if (seedOrigin is not null
            && songOrigin is not null
            && string.Equals(songOrigin, seedOrigin, StringComparison.OrdinalIgnoreCase))
        {
            boost += SeedOriginWeight;
        }

        return boost;
    }

    /// <summary>
    /// The listener's current mood: genres, genre families and scenes from the
    /// last few weeks, weighted by engagement and a short half-life so yesterday's
    /// listening counts far more than last month's.
    /// </summary>
    private sealed record RecentTaste(
        IReadOnlyDictionary<string, double> Genres,
        double MaxGenre,
        IReadOnlyDictionary<string, double> Families,
        double MaxFamily,
        IReadOnlyDictionary<string, double> Origins,
        double MaxOrigin)
    {
        public double Boost(string? genre, string? country)
        {
            var value = EffectiveGenre(genre);
            var boost = 0.0;
            if (value is not null)
            {
                if (MaxGenre > 0
                    && Genres.TryGetValue(value, out var genreWeight))
                {
                    boost += RecentGenreBoost * Math.Clamp(genreWeight / MaxGenre, 0, 1);
                }

                if (MaxFamily > 0
                    && GenreFamilies.Of(value) is { } family
                    && Families.TryGetValue(family, out var familyWeight))
                {
                    boost += RecentFamilyBoost * Math.Clamp(familyWeight / MaxFamily, 0, 1);
                }
            }

            if (MaxOrigin > 0
                && OriginFamilies.EffectiveGroup(country, genre) is { } origin
                && Origins.TryGetValue(origin, out var originWeight))
            {
                boost += RecentOriginBoost * Math.Clamp(originWeight / MaxOrigin, 0, 1);
            }

            return boost;
        }
    }

    private static RecentTaste? BuildRecentTaste(
        IReadOnlyList<RecommendationPlay> plays,
        IReadOnlyDictionary<Guid, RecommendationSong> songsById,
        DateTimeOffset now)
    {
        var cutoff = now.AddDays(-RecentProfileWindowDays);
        var genres = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var families = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var origins = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var play in plays)
        {
            if (play.PlayedAt > now || play.PlayedAt < cutoff)
            {
                continue;
            }

            if (!songsById.TryGetValue(play.SongId, out var song))
            {
                continue;
            }

            var genre = EffectiveGenre(song.Genre);
            var origin = OriginFamilies.EffectiveGroup(song.Country, song.Genre);
            if (genre is null && origin is null)
            {
                continue;
            }

            var engagement = Engagement(play);
            if (engagement <= 0)
            {
                continue;
            }

            var weight = engagement
                * (play.FromRecommendation ? RecommendationPlayWeight : 1.0)
                * Math.Pow(0.5, Math.Max(0, (now - play.PlayedAt).TotalDays) / RecentProfileHalfLifeDays);
            if (genre is not null)
            {
                genres[genre] = genres.GetValueOrDefault(genre) + weight;
                if (GenreFamilies.Of(genre) is { } family)
                {
                    families[family] = families.GetValueOrDefault(family) + weight;
                }
            }

            if (origin is not null)
            {
                origins[origin] = origins.GetValueOrDefault(origin) + weight;
            }
        }

        if (genres.Count == 0 && families.Count == 0 && origins.Count == 0)
        {
            return null;
        }

        return new RecentTaste(
            genres,
            genres.Count > 0 ? genres.Values.Max() : 0,
            families,
            families.Count > 0 ? families.Values.Max() : 0,
            origins,
            origins.Count > 0 ? origins.Values.Max() : 0);
    }

    private sealed record ContentProfile(
        double[] Audio,
        double[] Centroid,
        IReadOnlyDictionary<string, double> Genres,
        double MaxGenreWeight,
        IReadOnlyDictionary<string, double> Families,
        double MaxFamilyWeight)
    {
        public bool HasAudio => Audio.Length > 0;
        public bool HasGenres => MaxGenreWeight > 0 || MaxFamilyWeight > 0;
    }

    private readonly record struct ContentMatch(double Score, string Reason);

    private static ContentProfile BuildContentProfile(
        Dictionary<Guid, double> affinity,
        IReadOnlyDictionary<Guid, RecommendationSong> songsById,
        IReadOnlyDictionary<Guid, RecommendationFeatures> features,
        double[] centroid)
    {
        var vectors = new List<double[]>();
        var weights = new List<double>();
        var genres = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var families = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var (songId, weight) in affinity)
        {
            if (weight <= 0 || !songsById.TryGetValue(songId, out var song))
            {
                continue;
            }

            if (features.TryGetValue(songId, out var audio))
            {
                var vector = ContentSimilarity.Vector(audio);
                if (vector.Length > 0)
                {
                    vectors.Add(vector);
                    weights.Add(weight);
                }
            }

            var genre = song.Genre?.Trim();
            if (!string.IsNullOrEmpty(genre) && !GenreTags.IsPlaceholder(genre))
            {
                genres[genre] = genres.GetValueOrDefault(genre) + weight;
                if (GenreFamilies.Of(genre) is { } family)
                {
                    families[family] = families.GetValueOrDefault(family) + weight;
                }
            }
        }

        var audioProfile = ContentSimilarity.Center(WeightedAverage(vectors, weights), centroid);
        var maxGenre = genres.Count > 0 ? genres.Values.Max() : 0;
        var maxFamily = families.Count > 0 ? families.Values.Max() : 0;
        return new ContentProfile(audioProfile, centroid, genres, maxGenre, families, maxFamily);
    }

    private static double[] WeightedAverage(List<double[]> vectors, List<double> weights)
    {
        if (vectors.Count == 0)
        {
            return [];
        }

        // Average each dimension over the vectors that actually have it, so a track
        // without BPM does not drag the profile's tempo toward an artificial value.
        var sum = new double[ContentSimilarity.Dimensions];
        var weightSum = new double[ContentSimilarity.Dimensions];
        for (var index = 0; index < vectors.Count; index++)
        {
            var vector = vectors[index];
            if (vector.Length != sum.Length)
            {
                continue;
            }

            for (var dimension = 0; dimension < sum.Length; dimension++)
            {
                if (double.IsNaN(vector[dimension]))
                {
                    continue;
                }

                sum[dimension] += vector[dimension] * weights[index];
                weightSum[dimension] += weights[index];
            }
        }

        var result = new double[ContentSimilarity.Dimensions];
        var hasValue = false;
        for (var dimension = 0; dimension < result.Length; dimension++)
        {
            if (weightSum[dimension] > 0)
            {
                result[dimension] = sum[dimension] / weightSum[dimension];
                hasValue = true;
            }
            else
            {
                result[dimension] = double.NaN;
            }
        }

        return hasValue ? result : [];
    }

    private static ContentMatch ContentScore(
        RecommendationSong song,
        RecommendationFeatures? audio,
        ContentProfile profile)
    {
        var hasAudio = profile.HasAudio && audio is not null;
        var genre = song.Genre?.Trim();
        var hasGenre = profile.HasGenres
            && !string.IsNullOrEmpty(genre)
            && !GenreTags.IsPlaceholder(genre);

        if (!hasAudio && !hasGenre)
        {
            return new ContentMatch(0, string.Empty);
        }

        var genreScore = 0.0;
        var exactGenre = false;
        if (hasGenre && profile.Genres.TryGetValue(genre!, out var genreWeight))
        {
            genreScore = Math.Clamp(genreWeight / profile.MaxGenreWeight, 0, 1);
            exactGenre = true;
        }
        else if (hasGenre
            && GenreFamilies.Of(genre) is { } family
            && profile.Families.TryGetValue(family, out var familyWeight)
            && profile.MaxFamilyWeight > 0)
        {
            // A sibling genre (Shoegaze against Dream Pop) is a weaker match than
            // the same tag, but it is not "unrelated" either.
            genreScore = 0.6 * Math.Clamp(familyWeight / profile.MaxFamilyWeight, 0, 1);
        }

        var audioScore = 0.0;
        if (hasAudio && audio is not null)
        {
            var songVector = ContentSimilarity.Center(
                ContentSimilarity.Vector(audio), profile.Centroid);
            audioScore = ContentSimilarity.Similarity(songVector, profile.Audio);
        }

        if (hasAudio && hasGenre)
        {
            var score = 0.75 * audioScore + 0.25 * genreScore;
            // Compare what each term actually contributed, not the raw scores.
            var reason = 0.75 * audioScore >= 0.25 * genreScore
                ? "Similar sound to what you play"
                : exactGenre
                    ? $"Because you listen to {genre}"
                    : "Similar genre to what you listen to";
            return new ContentMatch(score, reason);
        }

        return hasAudio
            ? new ContentMatch(audioScore, "Similar sound to what you play")
            : new ContentMatch(genreScore, exactGenre
                ? $"Because you listen to {genre}"
                : "Similar genre to what you listen to");
    }

    /// <summary>
    /// Picks a varied slice of the newest tracks: after a seeded anchor, each next
    /// pick is the one least similar in centred audio space and from a genre the
    /// shelf does not have yet, so a new library opens on range instead of one album.
    /// </summary>
    private static IEnumerable<RecommendationSong> PickDiverseByContent(
        List<RecommendationSong> pool,
        int count,
        IReadOnlyDictionary<Guid, RecommendationFeatures> features,
        int seed,
        PopularityModel? popularity = null)
    {
        var picked = new List<RecommendationSong>(count);
        if (pool.Count == 0 || count <= 0)
        {
            return picked;
        }

        // Centre on the cold pool's own mean, for the same reason as the profile:
        // raw cosine of two positive vectors sits near 0.9 even for opposite music.
        // With no audio at all the vectors are empty and every candidate ties, so
        // the genre penalty below is what still spreads the shelf across genres.
        var centroid = ContentSimilarity.Centroid(
            pool.Select(song => ContentSimilarity.Vector(features.GetValueOrDefault(song.Id))));
        var vectors = new Dictionary<Guid, double[]>(pool.Count);
        foreach (var song in pool)
        {
            vectors[song.Id] = ContentSimilarity.Center(
                ContentSimilarity.Vector(features.GetValueOrDefault(song.Id)), centroid);
        }

        // A different anchor each day keeps the shelf from feeling static.
        var anchor = pool.OrderBy(song => StableHash(song.Id, seed)).First();
        picked.Add(anchor);
        var remaining = pool.Where(song => song.Id != anchor.Id).ToList();
        var pickedGenres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddGenre(pickedGenres, anchor.Genre);

        while (picked.Count < count && remaining.Count > 0)
        {
            RecommendationSong? best = null;
            var lowest = double.MaxValue;
            foreach (var candidate in remaining)
            {
                var vector = vectors[candidate.Id];
                // A track with no analysis has nothing to compare, so it is only
                // chosen once the analysed tracks run out.
                var similarity = vector.Length == 0
                    ? 1.0
                    : picked
                        .Select(song => ContentSimilarity.Similarity(vector, vectors[song.Id]))
                        .DefaultIfEmpty(0)
                        .Max();

                // A genre the shelf already has is less interesting, so a new one wins
                // ties and the first screen samples several kinds of music.
                if (!string.IsNullOrEmpty(candidate.Genre?.Trim())
                    && pickedGenres.Contains(candidate.Genre.Trim()))
                {
                    similarity += 0.25;
                }

                if (popularity is not null)
                {
                    similarity -= popularity.Weight
                        * (PopularitySignal(candidate, popularity) - popularity.Neutral);
                }

                if (similarity < lowest)
                {
                    lowest = similarity;
                    best = candidate;
                }
            }

            best ??= remaining[0];
            remaining.Remove(best);
            picked.Add(best);
            AddGenre(pickedGenres, best.Genre);
        }

        return picked;
    }

    /// <summary>
    /// A stable hash of a song id and the daily seed. <see cref="HashCode.Combine"/>
    /// mixes a random per-process seed, so it would pick a different cold-start
    /// anchor on every restart and make the evaluator non-repeatable.
    /// </summary>
    private static ulong StableHash(Guid id, int seed)
    {
        const ulong offset = 14_695_981_039_346_656_037UL;
        const ulong prime = 1_099_511_628_211UL;
        var hash = offset;
        foreach (var value in id.ToByteArray())
        {
            hash = (hash ^ value) * prime;
        }

        for (var shift = 0; shift < 32; shift += 8)
        {
            hash = (hash ^ (byte)(seed >> shift)) * prime;
        }

        return hash;
    }

    /// <summary>
    /// Builds the per-artist plus small global popularity signal. Missing tracks
    /// receive the median signal rather than zero, so a local or rare song is
    /// neutral instead of penalised just because Deezer does not know it.
    /// </summary>
    private static PopularityModel? BuildPopularityModel(
        IReadOnlyList<RecommendationSong> songs,
        int historySize)
    {
        var maxGlobal = 0;
        var artistMax = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in songs)
        {
            if (song.ExternalPopularity is not { } popularity || popularity <= 0)
            {
                continue;
            }

            if (popularity > maxGlobal)
            {
                maxGlobal = popularity;
            }

            var artist = ArtistKey(song);
            if (artist.Length > 0 && popularity > artistMax.GetValueOrDefault(artist))
            {
                artistMax[artist] = popularity;
            }
        }

        if (maxGlobal == 0)
        {
            return null;
        }

        var signals = new Dictionary<Guid, double>();
        var known = new List<double>();
        foreach (var song in songs)
        {
            if (song.ExternalPopularity is not { } popularity || popularity <= 0)
            {
                continue;
            }

            var artist = ArtistKey(song);
            var artistTop = artist.Length > 0 ? artistMax.GetValueOrDefault(artist) : 0;
            var global = (double)popularity / maxGlobal;
            var relative = artistTop > 0 ? (double)popularity / artistTop : global;
            var signal = Math.Clamp(
                PopularityArtistShare * relative + PopularityGlobalShare * global,
                0,
                1);
            signals[song.Id] = signal;
            known.Add(signal);
        }

        if (known.Count == 0)
        {
            return null;
        }

        known.Sort();
        var middle = known.Count / 2;
        var neutral = known.Count % 2 == 0
            ? (known[middle - 1] + known[middle]) / 2
            : known[middle];
        var weight = PopularityWeightMin
            + (PopularityWeightMax - PopularityWeightMin)
                * Math.Exp(-Math.Max(0, historySize) / PopularityWeightTau);
        return new PopularityModel(signals, neutral, weight);
    }

    private static double PopularitySignal(
        RecommendationSong song,
        PopularityModel? popularity)
    {
        if (popularity is null)
        {
            return 0.5;
        }

        return popularity.Signals.TryGetValue(song.Id, out var signal)
            ? signal
            : popularity.Neutral;
    }

    private sealed record PopularityModel(
        IReadOnlyDictionary<Guid, double> Signals,
        double Neutral,
        double Weight)
    {
        public double Multiplier(RecommendationSong song)
        {
            var signal = Signals.TryGetValue(song.Id, out var known) ? known : Neutral;
            return 1 + Weight * (signal - Neutral);
        }
    }

    private static void AddGenre(HashSet<string> genres, string? genre)
    {
        var trimmed = genre?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            genres.Add(trimmed);
        }
    }
}
