using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

/// <summary>One play as the evaluator sees it: the log row plus its outcome.</summary>
public sealed record ListeningPlay(
    Guid SongId,
    DateTimeOffset PlayedAt,
    Guid? SessionId = null,
    bool? Completed = null,
    bool? Skipped = null);

/// <summary>
/// Turns a flat listening log into sessions. Rows that already carry a
/// <c>SessionId</c> group by it; older rows without one fall back to the same
/// rule the clients use, a 30-minute gap of inactivity.
/// </summary>
public static class ListeningSessions
{
    public static readonly TimeSpan DefaultGap = TimeSpan.FromMinutes(30);

    public static IReadOnlyList<IReadOnlyList<ListeningPlay>> Build(
        IEnumerable<ListeningPlay> plays,
        TimeSpan? gap = null)
    {
        var threshold = gap ?? DefaultGap;
        var ordered = plays.OrderBy(play => play.PlayedAt).ToList();
        var sessions = new List<IReadOnlyList<ListeningPlay>>();
        var current = new List<ListeningPlay>();
        Guid? currentSessionId = null;
        DateTimeOffset? lastPlayedAt = null;

        foreach (var play in ordered)
        {
            var startsNew = current.Count == 0;
            if (!startsNew)
            {
                if (play.SessionId is { } playSession && currentSessionId is { } currentSession)
                {
                    startsNew = playSession != currentSession;
                }
                else
                {
                    startsNew = lastPlayedAt is { } last && play.PlayedAt - last > threshold;
                }
            }

            if (startsNew && current.Count > 0)
            {
                sessions.Add(current);
                current = new List<ListeningPlay>();
                currentSessionId = null;
            }

            if (startsNew || currentSessionId is null)
            {
                currentSessionId = play.SessionId;
            }

            current.Add(play);
            lastPlayedAt = play.PlayedAt;
        }

        if (current.Count > 0)
        {
            sessions.Add(current);
        }

        return sessions;
    }
}

/// <summary>
/// Top-k ranking metrics with binary relevance, matching
/// <c>tools/evaluate/metrics.py</c> so the online and offline tables use the same
/// definitions.
/// </summary>
public static class EvaluationMetrics
{
    public static double RecallAtK(IReadOnlyList<Guid> ranking, IReadOnlySet<Guid> relevant, int k)
    {
        if (relevant.Count == 0 || k <= 0)
        {
            return 0;
        }

        var hits = 0;
        for (var index = 0; index < Math.Min(k, ranking.Count); index++)
        {
            if (relevant.Contains(ranking[index]))
            {
                hits++;
            }
        }

        return (double)hits / relevant.Count;
    }

    public static double NdcgAtK(IReadOnlyList<Guid> ranking, IReadOnlySet<Guid> relevant, int k)
    {
        if (relevant.Count == 0 || k <= 0)
        {
            return 0;
        }

        var dcg = 0.0;
        for (var index = 0; index < Math.Min(k, ranking.Count); index++)
        {
            if (relevant.Contains(ranking[index]))
            {
                dcg += 1.0 / Math.Log2(index + 2);
            }
        }

        var ideal = 0.0;
        for (var index = 0; index < Math.Min(relevant.Count, k); index++)
        {
            ideal += 1.0 / Math.Log2(index + 2);
        }

        return ideal > 0 ? dcg / ideal : 0;
    }

    public static double AveragePrecisionAtK(IReadOnlyList<Guid> ranking, IReadOnlySet<Guid> relevant, int k)
    {
        if (relevant.Count == 0 || k <= 0)
        {
            return 0;
        }

        var hits = 0;
        var total = 0.0;
        for (var index = 0; index < Math.Min(k, ranking.Count); index++)
        {
            if (relevant.Contains(ranking[index]))
            {
                hits++;
                total += (double)hits / (index + 1);
            }
        }

        return total / Math.Min(relevant.Count, k);
    }
}

public sealed record RollingOriginOptions(
    int K = 10,
    int MinTrainPlays = 10,
    bool CompletedOnly = true,
    TimeSpan? SessionGap = null,
    RecommendationOptions? Core = null,
    bool MeasureDiscovery = true);

public sealed record RollingOriginSessionResult(
    DateTimeOffset StartedAt,
    int RelevantCount,
    double Recall,
    double Ndcg,
    double AveragePrecision);

public sealed record RollingOriginReport(
    int Sessions,
    double Recall,
    double Ndcg,
    double AveragePrecision,
    IReadOnlyList<RollingOriginSessionResult> Results);

/// <summary>
/// Rolling-origin evaluation on the server's own log: each session is a test set,
/// everything before it is the training history. The ranking itself is
/// <see cref="RecommendationCore"/>, so the numbers describe the deployed model.
/// </summary>
public static class RollingOrigin
{
    /// <summary>Matches the production loader's history cap.</summary>
    private const int TrainingPlayLimit = 2_000;

    public static RollingOriginReport Evaluate(
        Guid userId,
        RecommendationSnapshot snapshot,
        IEnumerable<ListeningPlay> plays,
        RollingOriginOptions? options = null,
        Func<RecommendationSnapshot, DateTimeOffset, IReadOnlySet<Guid>, IReadOnlyList<Guid>>? rankingOverride = null)
    {
        var settings = options ?? new RollingOriginOptions();
        var k = Math.Max(1, settings.K);
        var sessions = ListeningSessions.Build(plays, settings.SessionGap);
        var results = new List<RollingOriginSessionResult>();
        var playsBefore = 0;

        foreach (var session in sessions)
        {
            if (playsBefore >= settings.MinTrainPlays && session.Count > 0)
            {
                var startedAt = session[0].PlayedAt;
                var asOf = startedAt.AddTicks(-1);
                var excluded = settings.MeasureDiscovery
                    ? BuildExcluded(snapshot, userId, startedAt)
                    : new HashSet<Guid>();
                var relevant = session
                    .Where(play => settings.CompletedOnly ? play.Completed == true : play.Skipped != true)
                    .Select(play => play.SongId)
                    .ToHashSet();

                if (settings.MeasureDiscovery)
                {
                    // The "for you" shelf never recommends a liked song (or one the
                    // listener rejected). Scoring those in the target would punish the
                    // model for something it is not allowed to do.
                    relevant.ExceptWith(excluded);
                }

                if (relevant.Count > 0)
                {
                    // Cap the training history to the same most-recent 2,000 plays the
                    // production loader uses, relative to this session (not the whole
                    // log), so early sessions keep their own history.
                    var trainingSnapshot = CapTraining(snapshot, asOf);
                    var ranking = rankingOverride is not null
                        ? rankingOverride(trainingSnapshot, asOf, excluded).Take(k).ToArray()
                        : RecommendationCore
                            .Rank(
                                userId,
                                trainingSnapshot,
                                asOf,
                                new RecommendationFilters(),
                                k,
                                excluded,
                                settings.Core)
                            .Select(result => result.SongId)
                            .ToArray();

                    results.Add(new RollingOriginSessionResult(
                        startedAt,
                        relevant.Count,
                        EvaluationMetrics.RecallAtK(ranking, relevant, k),
                        EvaluationMetrics.NdcgAtK(ranking, relevant, k),
                        EvaluationMetrics.AveragePrecisionAtK(ranking, relevant, k)));
                }
            }

            playsBefore += session.Count;
        }

        return new RollingOriginReport(
            results.Count,
            results.Count > 0 ? results.Average(result => result.Recall) : 0,
            results.Count > 0 ? results.Average(result => result.Ndcg) : 0,
            results.Count > 0 ? results.Average(result => result.AveragePrecision) : 0,
            results);
    }

    private static IReadOnlySet<Guid> BuildExcluded(
        RecommendationSnapshot snapshot,
        Guid userId,
        DateTimeOffset asOf)
    {
        var excluded = new HashSet<Guid>();
        foreach (var like in snapshot.Likes)
        {
            if (like.UserId == userId && like.LikedAt < asOf)
            {
                excluded.Add(like.SongId);
            }
        }

        foreach (var row in snapshot.Feedback)
        {
            if (row.Kind == "less" && row.CreatedAt < asOf)
            {
                excluded.Add(row.SongId);
            }
        }

        return excluded;
    }

    private static RecommendationSnapshot CapTraining(
        RecommendationSnapshot snapshot,
        DateTimeOffset asOf)
    {
        var plays = snapshot.Plays
            .Where(play => play.PlayedAt <= asOf)
            .OrderByDescending(play => play.PlayedAt)
            .Take(TrainingPlayLimit)
            .ToList();
        return snapshot with { Plays = plays };
    }
}
