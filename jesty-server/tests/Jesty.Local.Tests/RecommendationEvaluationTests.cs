using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class RecommendationEvaluationTests
{
    [Fact]
    public void Computes_recall_ndcg_and_map_like_the_python_harness()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var d = Guid.NewGuid();
        var ranking = new[] { a, b, c, d };
        var relevant = new HashSet<Guid> { b, d };

        Assert.Equal(0.5, EvaluationMetrics.RecallAtK(ranking, relevant, 3), 4);
        Assert.Equal(0.3869, EvaluationMetrics.NdcgAtK(ranking, relevant, 3), 4);
        Assert.Equal(0.25, EvaluationMetrics.AveragePrecisionAtK(ranking, relevant, 3), 4);
    }

    [Fact]
    public void Metrics_are_zero_when_nothing_is_relevant()
    {
        var ranking = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var relevant = new HashSet<Guid>();

        Assert.Equal(0, EvaluationMetrics.RecallAtK(ranking, relevant, 2));
        Assert.Equal(0, EvaluationMetrics.NdcgAtK(ranking, relevant, 2));
        Assert.Equal(0, EvaluationMetrics.AveragePrecisionAtK(ranking, relevant, 2));
    }

    [Fact]
    public void Groups_by_session_id_then_falls_back_to_the_gap()
    {
        var start = DateTimeOffset.UtcNow;
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var plays = new[]
        {
            new ListeningPlay(Guid.NewGuid(), start, first),
            new ListeningPlay(Guid.NewGuid(), start.AddMinutes(5), first),
            new ListeningPlay(Guid.NewGuid(), start.AddMinutes(10), second),
            new ListeningPlay(Guid.NewGuid(), start.AddMinutes(15)),
            new ListeningPlay(Guid.NewGuid(), start.AddHours(3)),
        };

        var sessions = ListeningSessions.Build(plays);

        Assert.Equal(3, sessions.Count);
        Assert.Equal(2, sessions[0].Count);
        Assert.Equal(2, sessions[1].Count);
        Assert.Single(sessions[2]);
    }

    [Fact]
    public void Rank_ignores_interactions_after_the_cutoff()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var liked = Song("Liked", "Artist A", now.AddDays(-5));
        var sameArtist = Song("Same artist", "Artist A", now.AddDays(-5));
        var futureLike = Song("Future like", "Artist B", now.AddDays(-5));
        var indexedAfter = Song("Indexed later", "Artist A", now.AddDays(1));

        var snapshot = new RecommendationSnapshot(
            [liked, sameArtist, futureLike, indexedAfter],
            [
                new RecommendationLike(user, liked.Id, now.AddDays(-1)),
                new RecommendationLike(user, futureLike.Id, now.AddDays(1)),
            ],
            [],
            [
                new RecommendationPlay(liked.Id, now.AddDays(-2)),
                new RecommendationPlay(futureLike.Id, now.AddDays(2)),
            ],
            [],
            new Dictionary<Guid, RecommendationFeatures>());

        var results = RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 10, excluded: null);

        // A like after the cutoff must not turn its artist into a signal.
        Assert.DoesNotContain(results, result => result.SongId == futureLike.Id);
        // A song indexed after the cutoff did not exist yet.
        Assert.DoesNotContain(results, result => result.SongId == indexedAfter.Id);
        // The artist of the pre-cutoff like is still recommended.
        Assert.Contains(results, result => result.SongId == sameArtist.Id);
    }

    [Fact]
    public void Manual_plays_outweigh_plays_that_followed_a_recommendation()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        // The titles sort the recommended track first on a tie, so only the play
        // weight can lift the track the listener chose for themselves.
        var manual = Song("Zed", "Artist A", now.AddDays(-10));
        var recommended = Song("Alpha", "Artist B", now.AddDays(-10));
        var snapshot = new RecommendationSnapshot(
            [manual, recommended],
            [],
            [],
            [
                new RecommendationPlay(
                    manual.Id,
                    now.AddDays(-1),
                    ListenedSeconds: 200,
                    Completed: true,
                    DurationSeconds: 200),
                new RecommendationPlay(
                    recommended.Id,
                    now.AddDays(-1),
                    ListenedSeconds: 200,
                    Completed: true,
                    DurationSeconds: 200,
                    FromRecommendation: true),
            ],
            [],
            new Dictionary<Guid, RecommendationFeatures>());

        var results = RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 2, excluded: null);

        Assert.Equal(manual.Id, results[0].SongId);
    }

    [Fact]
    public void Rolling_origin_scores_each_session_against_the_history_before_it()
    {
        var start = DateTimeOffset.UtcNow.AddDays(-2);
        var user = Guid.NewGuid();
        var song = Song("Reprise", "Artist A", start.AddHours(-1));
        var snapshot = new RecommendationSnapshot(
            [song],
            [],
            [],
            [new RecommendationPlay(song.Id, start)],
            [],
            new Dictionary<Guid, RecommendationFeatures>());

        var plays = new[]
        {
            new ListeningPlay(song.Id, start, Guid.NewGuid(), Completed: true),
            new ListeningPlay(song.Id, start.AddHours(1), Guid.NewGuid(), Completed: true),
        };

        var report = RollingOrigin.Evaluate(
            user,
            snapshot,
            plays,
            new RollingOriginOptions(K: 10, MinTrainPlays: 1));

        // The first session has no history, so only the second is scored.
        Assert.Equal(1, report.Sessions);
        Assert.Equal(1.0, report.Recall, 4);
    }

    [Fact]
    public void Content_ablation_removes_content_only_candidates()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var anchor = Song("Anchor", "Artist A", now.AddDays(-5));
        var similar = Song("Similar", "Artist B", now.AddDays(-5));
        var different = Song("Different", "Artist C", now.AddDays(-5));
        var features = new Dictionary<Guid, RecommendationFeatures>
        {
            [anchor.Id] = new(anchor.Id, 120, 0.90, 0.50, 0.80, 0.70, 0.10),
            [similar.Id] = new(similar.Id, 118, 0.88, 0.52, 0.78, 0.68, 0.12),
            [different.Id] = new(different.Id, 70, 0.10, 0.90, 0.20, 0.30, 0.90),
        };
        var snapshot = new RecommendationSnapshot(
            [anchor, similar, different],
            [new RecommendationLike(user, anchor.Id, now.AddDays(-1))],
            [],
            [new RecommendationPlay(anchor.Id, now.AddDays(-2))],
            [],
            features);

        var withContent = RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 10, excluded: null);
        var withoutContent = RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 10, excluded: null,
            new RecommendationOptions(UseContent: false));
        var discoveryOnly = RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 10, excluded: null,
            new RecommendationOptions(ContentOnlyForDiscovery: true));

        Assert.Contains(withContent, result => result.SongId == similar.Id);
        // Discovery-only still lets content reach a song no collaborative signal
        // touched; it just cannot reorder the ones that already have a score.
        Assert.Contains(discoveryOnly, result => result.SongId == similar.Id);
        // The anchor is liked (excluded) and the other tracks had only content
        // reasons, so switching content off leaves nothing.
        Assert.Empty(withoutContent);
    }

    [Fact]
    public void Discovery_measurement_removes_songs_liked_before_the_session()
    {
        var start = DateTimeOffset.UtcNow.AddDays(-2);
        var user = Guid.NewGuid();
        var song = Song("Liked", "Artist A", start.AddHours(-1));
        var snapshot = new RecommendationSnapshot(
            [song],
            [new RecommendationLike(user, song.Id, start.AddHours(-1))],
            [],
            [new RecommendationPlay(song.Id, start)],
            [],
            new Dictionary<Guid, RecommendationFeatures>());
        var plays = new[]
        {
            new ListeningPlay(song.Id, start, Guid.NewGuid(), Completed: true),
            new ListeningPlay(song.Id, start.AddHours(1), Guid.NewGuid(), Completed: true),
        };

        var discovery = RollingOrigin.Evaluate(
            user, snapshot, plays,
            new RollingOriginOptions(K: 10, MinTrainPlays: 1, MeasureDiscovery: true));
        var all = RollingOrigin.Evaluate(
            user, snapshot, plays,
            new RollingOriginOptions(K: 10, MinTrainPlays: 1, MeasureDiscovery: false));

        // The song was liked before the session, so "for you" could never recommend
        // it; a discovery score must not count it as a miss.
        Assert.Equal(0, discovery.Sessions);
        Assert.Equal(1, all.Sessions);
    }

    [Fact]
    public void Rank_keeps_a_repeat_artist_at_least_the_gap_apart()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var songs = new List<RecommendationSong>();
        var plays = new List<RecommendationPlay>();
        for (var artist = 0; artist < 3; artist++)
        {
            for (var track = 0; track < 2; track++)
            {
                var song = Song($"Artist {artist} Track {track}", $"Artist {artist}", now.AddDays(-5));
                songs.Add(song);
                plays.Add(new RecommendationPlay(song.Id, now.AddDays(-2)));
            }
        }

        var snapshot = new RecommendationSnapshot(
            songs, [], [], plays, [], new Dictionary<Guid, RecommendationFeatures>());
        var results = RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 6, excluded: null,
            context: new RecommendationContext(MinArtistGap: 3));

        Assert.Equal(6, results.Length);
        var artistById = songs.ToDictionary(song => song.Id, song => song.Artist);
        foreach (var group in results
            .Select((result, index) => (result, index))
            .GroupBy(entry => artistById[entry.result.SongId]))
        {
            var indices = group.Select(entry => entry.index).OrderBy(index => index).ToArray();
            for (var index = 1; index < indices.Length; index++)
            {
                Assert.True(
                    indices[index] - indices[index - 1] >= 3,
                    $"{group.Key} repeats {indices[index] - indices[index - 1]} picks apart.");
            }
        }
    }

    [Fact]
    public void Rank_is_deterministic_for_the_same_sampling_seed()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var songs = Enumerable.Range(0, 45)
            .Select(index => Song($"Track {index:00}", $"Artist {index}", now.AddDays(-5)))
            .ToArray();
        var plays = songs
            .Select(song => new RecommendationPlay(song.Id, now.AddDays(-2)))
            .ToArray();
        var snapshot = new RecommendationSnapshot(
            songs, [], [], plays, [], new Dictionary<Guid, RecommendationFeatures>());

        RecommendationResult[] Rank(int seed) => RecommendationCore.Rank(
            user, snapshot, now, new RecommendationFilters(), 12, excluded: null,
            options: new RecommendationOptions(SamplingSeed: seed, SamplingTemperature: 0.6));

        Assert.Equal(Rank(7), Rank(7));
        // A different seed re-rolls the controlled exploration into another order.
        Assert.NotEqual(Rank(7), Rank(8));
    }

    [Fact]
    public void Explore_skips_artists_the_listener_already_plays()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var songs = new List<RecommendationSong>();
        var plays = new List<RecommendationPlay>();

        // Two plays make this artist's whole discography too familiar to explore.
        var heard = Enumerable.Range(0, 3)
            .Select(index => Song($"Heard {index}", "Heard Artist", now.AddDays(-5)))
            .ToArray();
        songs.AddRange(heard);
        plays.Add(new RecommendationPlay(heard[0].Id, now.AddDays(-2)));
        plays.Add(new RecommendationPlay(heard[1].Id, now.AddDays(-2)));

        // One play still leaves this artist with a single unplayed track to surface.
        var oncePlayed = Song("Once Played", "Once Artist", now.AddDays(-5));
        var onceFresh = Song("A One-Time Track", "Once Artist", now.AddDays(-5));
        songs.Add(oncePlayed);
        songs.Add(onceFresh);
        plays.Add(new RecommendationPlay(oncePlayed.Id, now.AddDays(-2)));

        // Enough catalog for the explore shelf to turn on at all.
        for (var index = 0; index < 42; index++)
        {
            songs.Add(Song($"Track {index:00}", $"Other {index}", now.AddDays(-5)));
        }

        var snapshot = new RecommendationSnapshot(
            songs, [], [], plays, [], new Dictionary<Guid, RecommendationFeatures>());
        var results = RecommendationCore.Explore(
            user, snapshot, now, new RecommendationFilters(), 10, excluded: null);

        Assert.Equal(10, results.Length);
        Assert.DoesNotContain(results, result => heard.Any(song => song.Id == result.SongId));
        Assert.Contains(results, result => result.SongId == onceFresh.Id);
    }

    [Fact]
    public void Explore_applies_the_impression_cooldown()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var anchor = Song("Anchor", "Anchor Artist", now.AddDays(-5), "Rock");
        var fresh = Enumerable.Range(0, 39)
            .Select(index => Song($"Track {index:00}", $"Fresh {index}", now.AddDays(-5), "Rock"))
            .ToArray();
        var songs = new List<RecommendationSong> { anchor };
        songs.AddRange(fresh);
        var snapshot = new RecommendationSnapshot(
            songs,
            [],
            [],
            [new RecommendationPlay(anchor.Id, now.AddDays(-2))],
            [],
            new Dictionary<Guid, RecommendationFeatures>());

        // Every fresh track shares the anchor's genre, so the title breaks the tie.
        var plain = RecommendationCore.Explore(
            user, snapshot, now, new RecommendationFilters(), 5, excluded: null);
        Assert.Equal(fresh[0].Id, plain[0].SongId);

        // The cooldown factor must apply to explore picks too, not just the shelf.
        var cooled = RecommendationCore.Explore(
            user, snapshot, now, new RecommendationFilters(), 5, excluded: null,
            options: null,
            seedSongId: null,
            scoreMultipliers: new Dictionary<Guid, double> { [fresh[0].Id] = 0.5 });
        Assert.Equal(fresh[1].Id, cooled[0].SongId);
    }

    [Fact]
    public void Explore_follows_the_station_seed_over_the_global_profile()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var songs = new List<RecommendationSong>();
        var features = new Dictionary<Guid, RecommendationFeatures>();
        var plays = new List<RecommendationPlay>();

        // A heavily played metal history makes the global 30-day profile metal.
        for (var index = 0; index < 40; index++)
        {
            var song = Song($"Metal {index:00}", $"Metal Band {index % 8}", now.AddDays(-5), "Metal");
            songs.Add(song);
            features[song.Id] = Audio(song.Id, energy: 0.9, acousticness: 0.05);
            plays.Add(new RecommendationPlay(song.Id, now.AddDays(-2)));
        }

        // An electronic seed and two untouched artists on either side of the divide.
        var seed = Song("Chill Seed", "Chill Artist", now.AddDays(-5), "Electronic");
        var chillFresh = Song("Chill Fresh", "Chill New Artist", now.AddDays(-5), "House");
        var metalFresh = Song("Metal Fresh", "Metal New Artist", now.AddDays(-5), "Metal");
        songs.AddRange([seed, chillFresh, metalFresh]);
        features[seed.Id] = Audio(seed.Id, energy: 0.2, acousticness: 0.8);
        features[chillFresh.Id] = Audio(chillFresh.Id, energy: 0.2, acousticness: 0.8);
        features[metalFresh.Id] = Audio(metalFresh.Id, energy: 0.9, acousticness: 0.05);

        var snapshot = new RecommendationSnapshot(songs, [], [], plays, [], features);
        var excluded = new HashSet<Guid> { seed.Id };

        // Without a station the global profile sends the metal newcomer.
        var global = RecommendationCore.Explore(
            user, snapshot, now, new RecommendationFilters(), 1, excluded);
        Assert.Equal(metalFresh.Id, global[0].SongId);

        // With the station seed the explore pick stays in the chill lane.
        var station = RecommendationCore.Explore(
            user, snapshot, now, new RecommendationFilters(), 1, excluded,
            seedSongId: seed.Id);
        Assert.Equal(chillFresh.Id, station[0].SongId);
    }

    [Fact]
    public void Explore_respects_not_for_me_feedback()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        var songs = new List<RecommendationSong>();
        var plays = new List<RecommendationPlay>();
        for (var index = 0; index < 40; index++)
        {
            var song = Song($"Heard {index:00}", $"Heard Artist {index}", now.AddDays(-5));
            songs.Add(song);
            plays.Add(new RecommendationPlay(song.Id, now.AddDays(-2)));
        }

        // One rejected discovery, a sibling by the same artist, and a track the
        // explore shelf is still allowed to surface.
        var rejected = Song("Rejected", "Rejected Artist", now.AddDays(-5));
        var rejectedSibling = Song("Rejected Sibling", "Rejected Artist", now.AddDays(-5));
        var good = Song("Z Good Discovery", "Good Artist", now.AddDays(-5));
        songs.AddRange([rejected, rejectedSibling, good]);

        var snapshot = new RecommendationSnapshot(
            songs,
            [],
            [],
            plays,
            [new RecommendationFeedbackEntry(rejected.Id, "less", now.AddDays(-1))],
            new Dictionary<Guid, RecommendationFeatures>());

        var results = RecommendationCore.Explore(
            user, snapshot, now, new RecommendationFilters(), 10, excluded: null);

        Assert.DoesNotContain(results, result => result.SongId == rejected.Id);
        // A "not for me" covers the artist, so a sibling track must not replace it.
        Assert.DoesNotContain(results, result => result.SongId == rejectedSibling.Id);
        Assert.Contains(results, result => result.SongId == good.Id);
    }

    [Fact]
    public void External_popularity_prefers_an_artist_hit_over_a_filler_and_has_an_ablation()
    {
        var now = DateTimeOffset.UtcNow;
        var user = Guid.NewGuid();
        // On a tie the title puts the filler first; only popularity can lift the hit.
        var hit = Song("Z Hit", "Artist A", now.AddDays(-5), popularity: 900_000);
        var filler = Song("A Filler", "Artist A", now.AddDays(-5), popularity: 50_000);
        var other = Song("Other", "Artist B", now.AddDays(-5), popularity: 10_000);
        var snapshot = new RecommendationSnapshot(
            [hit, filler, other],
            [],
            [],
            [
                new RecommendationPlay(hit.Id, now.AddDays(-1)),
                new RecommendationPlay(filler.Id, now.AddDays(-1)),
            ],
            [],
            new Dictionary<Guid, RecommendationFeatures>());

        var withPopularity = RecommendationCore.Rank(
            user,
            snapshot,
            now,
            new RecommendationFilters(),
            2,
            excluded: null,
            options: new RecommendationOptions(
                UseContent: false,
                UseRecency: false,
                UseDiversity: false));
        var withoutPopularity = RecommendationCore.Rank(
            user,
            snapshot,
            now,
            new RecommendationFilters(),
            2,
            excluded: null,
            options: new RecommendationOptions(
                UseContent: false,
                UseRecency: false,
                UseDiversity: false,
                UseExternalPopularity: false));

        Assert.Equal(hit.Id, withPopularity[0].SongId);
        Assert.Equal(filler.Id, withoutPopularity[0].SongId);
    }

    private static RecommendationFeatures Audio(Guid songId, double energy, double acousticness) =>
        new(songId, 120, energy, 0.5, 0.5, 0.5, acousticness);

    private static RecommendationSong Song(
        string title,
        string artist,
        DateTimeOffset indexedAt,
        string? genre = null,
        string? album = null,
        int? popularity = null) =>
        new(
            Guid.NewGuid(),
            title,
            artist,
            album,
            genre,
            null,
            indexedAt,
            ExternalPopularity: popularity);
}
