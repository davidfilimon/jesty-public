using System.Globalization;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

var cli = Cli.Parse(args);
if (cli.IsHelp)
{
    Console.WriteLine(Cli.HelpText);
    return 0;
}

if (cli.Ablation is not ("none" or "content" or "recency" or "diversity" or "popularity" or "all"))
{
    Console.Error.WriteLine(
        $"Unknown --ablation '{cli.Ablation}'. Use none, content, recency, diversity, popularity or all.");
    return 2;
}

if (cli.ContentMode is not ("additive" or "discovery"))
{
    Console.Error.WriteLine($"Unknown --content-mode '{cli.ContentMode}'. Use additive or discovery.");
    return 2;
}

if (cli.Measure is not ("discovery" or "all"))
{
    Console.Error.WriteLine($"Unknown --measure '{cli.Measure}'. Use discovery or all.");
    return 2;
}

EvaluationData data;
string source;
if (cli.Input is not null)
{
    data = JsonSerializer.Deserialize<EvaluationData>(
        await File.ReadAllTextAsync(cli.Input), JsonOptions.Value)
        ?? throw new InvalidOperationException($"Could not read the snapshot at {cli.Input}.");
    source = Path.GetFullPath(cli.Input);
}
else if (cli.Connection is not null)
{
    data = await EvaluationData.LoadFromPostgresAsync(cli.Connection);
    source = "PostgreSQL (read-only transaction)";
}
else
{
    Console.Error.WriteLine(
        "Pass --input <snapshot.json> or --connection <postgres connection string>.");
    return 2;
}

if (cli.Export is not null)
{
    var exportPath = Path.GetFullPath(cli.Export);
    Directory.CreateDirectory(Path.GetDirectoryName(exportPath)!);
    await File.WriteAllTextAsync(exportPath, JsonSerializer.Serialize(data, JsonOptions.Value));
    Console.WriteLine($"Wrote snapshot to {exportPath}");
    return 0;
}

var users = data.Users
    .Where(user => cli.User is null
        || user.Username.Equals(cli.User, StringComparison.OrdinalIgnoreCase)
        || user.Id.ToString().Equals(cli.User, StringComparison.OrdinalIgnoreCase))
    .OrderBy(user => user.Username, StringComparer.OrdinalIgnoreCase)
    .ToList();
if (users.Count == 0)
{
    Console.Error.WriteLine(cli.User is null
        ? "The snapshot has no users."
        : $"No user matches '{cli.User}'.");
    return 2;
}

var coreVariants = cli.Ablation == "all"
    ? new[] { "none", "content", "recency", "diversity", "popularity" }
    : new[] { cli.Ablation };

var results = new List<VariantResult>(coreVariants.Length);
foreach (var variant in coreVariants)
{
    var core = new RecommendationOptions(
        UseContent: variant != "content",
        UseRecency: variant != "recency",
        UseDiversity: variant != "diversity",
        UseExternalPopularity: variant != "popularity",
        ContentOnlyForDiscovery: cli.ContentMode == "discovery");
    var rollingOptions = new RollingOriginOptions(
        K: cli.K,
        MinTrainPlays: cli.MinHistory,
        CompletedOnly: cli.CompletedOnly,
        Core: core,
        MeasureDiscovery: cli.Measure == "discovery");

    var rows = users
        .Select(user =>
        {
            var snapshot = data.SnapshotFor(user.Id);
            var plays = data.Plays
                .Where(play => play.UserId == user.Id)
                .Select(play => new ListeningPlay(
                    play.SongId, play.PlayedAt, play.SessionId, play.Completed, play.Skipped))
                .ToList();
            return (User: user, Report: RollingOrigin.Evaluate(user.Id, snapshot, plays, rollingOptions));
        })
        .ToList();

    results.Add(new VariantResult(variant, rows));
}

// Baselines, so the table shows what the deployed model has to beat. They rank
// the same catalogue and are scored on the very same target sessions.
var baselineOptions = new RollingOriginOptions(
    K: cli.K,
    MinTrainPlays: cli.MinHistory,
    CompletedOnly: cli.CompletedOnly,
    MeasureDiscovery: cli.Measure == "discovery");
var globalPlays = data.Plays;
var baselines = new (string Name, Func<RecommendationSnapshot, DateTimeOffset, IReadOnlySet<Guid>, IReadOnlyList<Guid>> Rank)[]
{
    // Prefix baseline variants so they never collide with the ablation names
    // ("popularity" and "recency" are both ablations and baselines).
    // Popularity is global: it counts every listener's plays, not just this one's.
    ("baseline-popularity", (snapshot, asOf, excluded) =>
        Baselines.Popularity(snapshot, asOf, excluded, globalPlays)),
    ("baseline-recency", Baselines.Recency),
    ("baseline-random", Baselines.Random)
};
foreach (var baseline in baselines)
{
    var rows = users
        .Select(user =>
        {
            var snapshot = data.SnapshotFor(user.Id);
            var plays = data.Plays
                .Where(play => play.UserId == user.Id)
                .Select(play => new ListeningPlay(
                    play.SongId, play.PlayedAt, play.SessionId, play.Completed, play.Skipped))
                .ToList();
            return (User: user, Report: RollingOrigin.Evaluate(
                user.Id, snapshot, plays, baselineOptions, baseline.Rank));
        })
        .ToList();
    results.Add(new VariantResult(baseline.Name, rows));
}

var markdown = Render.Markdown(source, cli, results);
var target = Path.GetFullPath(cli.Out);
Directory.CreateDirectory(Path.GetDirectoryName(target)!);
await File.WriteAllTextAsync(target, markdown);
Console.WriteLine(markdown);
Console.WriteLine($"Wrote {target}");

if (cli.Csv is not null)
{
    var csvTarget = Path.GetFullPath(cli.Csv);
    Directory.CreateDirectory(Path.GetDirectoryName(csvTarget)!);
    await File.WriteAllTextAsync(csvTarget, Render.Csv(cli, results));
    Console.WriteLine($"Wrote {csvTarget}");
}

return 0;

internal sealed record VariantResult(
    string Variant,
    List<(EvaluationUser User, RollingOriginReport Report)> Rows);

internal sealed record EvaluationPlay(
    Guid UserId,
    Guid SongId,
    DateTimeOffset PlayedAt,
    Guid? SessionId,
    bool? Completed,
    bool? Skipped,
    int? ListenedSeconds,
    int? DurationSeconds);

internal sealed record EvaluationFeedback(
    Guid UserId,
    Guid SongId,
    string Kind,
    DateTimeOffset CreatedAt);

internal sealed record EvaluationUser(Guid Id, string Username);

/// <summary>
/// The exported snapshot holds every table a ranking needs, with user ids kept on
/// plays and feedback so one export can be evaluated per user without touching
/// the database again.
/// </summary>
internal sealed record EvaluationData(
    List<RecommendationSong> Songs,
    List<RecommendationLike> Likes,
    List<RecommendationPlaylistEntry> PlaylistEntries,
    List<EvaluationPlay> Plays,
    List<EvaluationFeedback> Feedback,
    List<RecommendationFeatures> Features,
    List<EvaluationUser> Users)
{
    public RecommendationSnapshot SnapshotFor(Guid userId) => new(
        Songs,
        Likes,
        PlaylistEntries,
        // Every play carries how much was heard; the ranker turns a quick skip into
        // a negative signal, so the evaluator no longer filters it out beforehand.
        Plays.Where(play => play.UserId == userId)
            .Select(play => new RecommendationPlay(
                play.SongId,
                play.PlayedAt,
                play.SessionId,
                play.ListenedSeconds,
                play.Completed,
                play.Skipped,
                play.DurationSeconds))
            .ToList(),
        Feedback.Where(row => row.UserId == userId)
            .Select(row => new RecommendationFeedbackEntry(row.SongId, row.Kind, row.CreatedAt))
            .ToList(),
        Features.ToDictionary(feature => feature.SongId));

    public static async Task<EvaluationData> LoadFromPostgresAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<MusicDbContext>()
            .UseNpgsql(connection)
            .Options;
        await using var database = new MusicDbContext(options);
        // REPEATABLE READ gives every table the same snapshot even while imports
        // are writing, and READ ONLY guarantees the runner never touches the log.
        await using var transaction = await database.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead);
        await database.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");

        var users = await database.Users
            .AsNoTracking()
            .Select(user => new EvaluationUser(user.Id, user.Username))
            .ToListAsync();
        var songs = await database.Songs
            .AsNoTracking()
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
            .ToListAsync();
        var likes = await database.LikedSongs
            .AsNoTracking()
            .Select(like => new RecommendationLike(like.UserId, like.SongId, like.LikedAt))
            .ToListAsync();
        var entries = await database.PlaylistSongs
            .AsNoTracking()
            .Select(entry => new RecommendationPlaylistEntry(
                entry.PlaylistId, entry.Playlist.UserId, entry.SongId, entry.AddedAt))
            .ToListAsync();
        var plays = await database.PlayEvents
            .AsNoTracking()
            .Select(play => new EvaluationPlay(
                play.UserId,
                play.SongId,
                play.PlayedAt,
                play.SessionId,
                play.Completed,
                play.Skipped,
                play.ListenedSeconds,
                play.DurationSeconds))
            .ToListAsync();
        var feedback = await database.RecommendationFeedback
            .AsNoTracking()
            .Select(row => new EvaluationFeedback(row.UserId, row.SongId, row.Kind, row.CreatedAt))
            .ToListAsync();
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
            .ToListAsync();

        await transaction.RollbackAsync();
        return new EvaluationData(songs, likes, entries, plays, feedback, features, users);
    }
}

/// <summary>Simple history-only rankings that the recommender has to beat.</summary>
internal static class Baselines
{
    public static IReadOnlyList<Guid> Popularity(
        RecommendationSnapshot snapshot,
        DateTimeOffset asOf,
        IReadOnlySet<Guid> excluded,
        IEnumerable<EvaluationPlay> globalPlays)
    {
        // Global play counts across every listener, not just the evaluated one.
        var counts = new Dictionary<Guid, int>();
        foreach (var play in globalPlays)
        {
            if (play.PlayedAt <= asOf)
            {
                counts[play.SongId] = counts.GetValueOrDefault(play.SongId) + 1;
            }
        }

        return snapshot.Songs
            .Where(song => song.IndexedAt <= asOf && !excluded.Contains(song.Id))
            .OrderByDescending(song => counts.GetValueOrDefault(song.Id))
            .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(song => song.Id)
            .Select(song => song.Id)
            .ToArray();
    }

    public static IReadOnlyList<Guid> Recency(
        RecommendationSnapshot snapshot,
        DateTimeOffset asOf,
        IReadOnlySet<Guid> excluded)
    {
        var lastPlayed = new Dictionary<Guid, DateTimeOffset>();
        foreach (var play in snapshot.Plays.Where(play => play.PlayedAt <= asOf))
        {
            if (!lastPlayed.TryGetValue(play.SongId, out var previous) || play.PlayedAt > previous)
            {
                lastPlayed[play.SongId] = play.PlayedAt;
            }
        }

        return snapshot.Songs
            .Where(song => song.IndexedAt <= asOf && !excluded.Contains(song.Id))
            .OrderByDescending(song => lastPlayed.TryGetValue(song.Id, out var played)
                ? played
                : DateTimeOffset.MinValue)
            .ThenByDescending(song => song.IndexedAt)
            .ThenBy(song => song.Id)
            .Select(song => song.Id)
            .ToArray();
    }

    public static IReadOnlyList<Guid> Random(
        RecommendationSnapshot snapshot,
        DateTimeOffset asOf,
        IReadOnlySet<Guid> excluded)
    {
        var salt = asOf.UtcTicks;
        return snapshot.Songs
            .Where(song => song.IndexedAt <= asOf && !excluded.Contains(song.Id))
            .OrderBy(song => StableHash(song.Id, salt))
            .Select(song => song.Id)
            .ToArray();
    }

    private static ulong StableHash(Guid id, long salt)
    {
        const ulong offset = 14_695_981_039_346_656_037UL;
        const ulong prime = 1_099_511_628_211UL;
        var hash = offset;
        foreach (var value in id.ToByteArray())
        {
            hash = (hash ^ value) * prime;
        }

        for (var shift = 0; shift < 64; shift += 8)
        {
            hash = (hash ^ (byte)(salt >> shift)) * prime;
        }

        return hash;
    }
}

internal static class Render
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static string F(double value) => value.ToString("F4", Invariant);

    private static double Mean(IReadOnlyList<double> values) =>
        values.Count == 0 ? 0 : values.Average();

    private static double Std(IReadOnlyList<double> values)
    {
        if (values.Count < 2)
        {
            return 0;
        }

        var mean = values.Average();
        var variance = values.Sum(value => (value - mean) * (value - mean)) / (values.Count - 1);
        return Math.Sqrt(variance);
    }

    private static string Cell(IReadOnlyList<double> values) =>
        $"{F(Mean(values))} ± {F(Std(values))}";

    private static string Label(string variant) => variant switch
    {
        "none" => "Full model",
        "content" => "Without content",
        "recency" => "Without recency",
        "diversity" => "Without diversity",
        "popularity" => "Without external popularity",
        "baseline-popularity" => "Popularity baseline",
        "baseline-recency" => "Recency baseline",
        "baseline-random" => "Random baseline",
        _ => variant,
    };

    private static string Target(Cli cli) => cli.CompletedOnly ? "completed" : "skipped != true";

    public static string Markdown(string source, Cli cli, IReadOnlyList<VariantResult> results)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Online rolling-origin evaluation");
        builder.AppendLine();
        builder.AppendLine($"- source: `{source}`");
        builder.AppendLine(
            $"- k = {cli.K}, min history = {cli.MinHistory} plays, target = {Target(cli)}");
        builder.AppendLine(results.Count == 1
            ? $"- ablation: {results[0].Variant}"
            : $"- ablation: all ({string.Join(", ", results.Select(result => result.Variant))})");
        builder.AppendLine($"- content: {cli.ContentMode}");
        builder.AppendLine($"- measure: {cli.Measure}");
        builder.AppendLine($"- users = {results[0].Rows.Count}");

        foreach (var result in results)
        {
            builder.AppendLine();
            if (results.Count > 1)
            {
                builder.AppendLine($"## {Label(result.Variant)}");
                builder.AppendLine();
            }

            builder.AppendLine(
                $"- scored sessions = {result.Rows.Sum(row => row.Report.Sessions)}");
            builder.AppendLine();
            AppendTable(builder, cli.K, result.Rows);
        }

        return builder.ToString();
    }

    private static void AppendTable(
        StringBuilder builder,
        int k,
        IReadOnlyList<(EvaluationUser User, RollingOriginReport Report)> rows)
    {
        builder.AppendLine($"| user | sessions | recall@{k} | nDCG@{k} | MAP@{k} |");
        builder.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        foreach (var (user, report) in rows)
        {
            builder.AppendLine(
                $"| {user.Username} | {report.Sessions} "
                + $"| {Cell(report.Results.Select(result => result.Recall).ToList())} "
                + $"| {Cell(report.Results.Select(result => result.Ndcg).ToList())} "
                + $"| {Cell(report.Results.Select(result => result.AveragePrecision).ToList())} |");
        }

        if (rows.Count > 1)
        {
            // Macro-average: each user with at least one scored session weighs the
            // same, so a heavy listener cannot dominate the reported mean.
            var scored = rows.Where(row => row.Report.Sessions > 0).ToList();
            var total = scored.Sum(row => row.Report.Sessions);
            builder.AppendLine(
                $"| **all** | {total} "
                + $"| {Cell(scored.Select(row => row.Report.Recall).ToList())} "
                + $"| {Cell(scored.Select(row => row.Report.Ndcg).ToList())} "
                + $"| {Cell(scored.Select(row => row.Report.AveragePrecision).ToList())} |");
        }
    }

    public static string Csv(Cli cli, IReadOnlyList<VariantResult> results)
    {
        var builder = new StringBuilder();
        builder.AppendLine(
            "variant,user,sessions,recall_mean,recall_std,ndcg_mean,ndcg_std,map_mean,map_std,"
            + "k,min_history,target,measure,content_mode");
        foreach (var result in results)
        {
            foreach (var (user, report) in result.Rows)
            {
                AppendCsvRow(
                    builder, cli, result.Variant, user.Username, report.Sessions, report.Results);
            }

            if (result.Rows.Count > 1)
            {
                // Macro-average across users with at least one scored session,
                // matching the Markdown "all" row.
                var scored = result.Rows.Where(row => row.Report.Sessions > 0).ToList();
                var perUser = scored
                    .Select(row => new RollingOriginSessionResult(
                        DateTimeOffset.MinValue,
                        0,
                        row.Report.Recall,
                        row.Report.Ndcg,
                        row.Report.AveragePrecision))
                    .ToList();
                AppendCsvRow(
                    builder,
                    cli,
                    result.Variant,
                    "all",
                    scored.Sum(row => row.Report.Sessions),
                    perUser);
            }
        }

        return builder.ToString();
    }

    private static void AppendCsvRow(
        StringBuilder builder,
        Cli cli,
        string variant,
        string user,
        int sessions,
        IReadOnlyList<RollingOriginSessionResult> results)
    {
        var recall = results.Select(result => result.Recall).ToList();
        var ndcg = results.Select(result => result.Ndcg).ToList();
        var map = results.Select(result => result.AveragePrecision).ToList();
        builder.AppendLine(string.Join(
            ',',
            Escape(variant),
            Escape(user),
            sessions.ToString(Invariant),
            F(Mean(recall)),
            F(Std(recall)),
            F(Mean(ndcg)),
            F(Std(ndcg)),
            F(Mean(map)),
            F(Std(map)),
            cli.K.ToString(Invariant),
            cli.MinHistory.ToString(Invariant),
            Escape(Target(cli)),
            Escape(cli.Measure),
            Escape(cli.ContentMode)));
    }

    private static string Escape(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
}

internal sealed record Cli(
    string? Connection,
    string? Input,
    string? Export,
    string? Csv,
    string Out,
    string? User,
    int K,
    int MinHistory,
    bool CompletedOnly,
    string Ablation,
    string ContentMode,
    string Measure,
    bool IsHelp)
{
    public const string HelpText = """
        Jesty online evaluation (rolling origin).

          dotnet run --project tools/evaluate/runner -- --connection "Host=...;Database=jesty;..." --out results/online.md
          dotnet run --project tools/evaluate/runner -- --connection ... --export snapshot.json
          dotnet run --project tools/evaluate/runner -- --input snapshot.json --ablation content
          dotnet run --project tools/evaluate/runner -- --input snapshot.json --ablation all --csv results/online.csv

        Options:
          --connection <cs>     PostgreSQL connection string (or JESTY_DB).
          --input <file>        Evaluate a previously exported snapshot instead.
          --export <file>       Write the loaded data to a JSON snapshot and exit.
          --out <file>          Markdown result file (default results/online.md).
          --csv <file>          Also write the same numbers as CSV (one row per user).
          --user <name|id>      Evaluate one user instead of everyone.
          --k <n>               Ranking cut-off (default 10).
          --min-history <n>     Plays required before a session is scored (default 10).
          --target completed    Score only Completed == true (default), or "any"
                                to treat skipped != true as relevant.
          --ablation content    Switch one part off: content | recency | diversity | popularity.
          --ablation all        Report the full model and every ablation together.
          --content-mode discovery
                                Let content only introduce songs no collaborative
                                signal reached, instead of boosting every candidate.
          --measure discovery   Score only songs the shelf could recommend (default),
                                or "all" to keep liked and rejected songs in the
                                target as well.

        Every run also reports popularity, recency and random baselines, scored on
        the same target sessions, so the tables show what the model has to beat.
        """;

    public static Cli Parse(string[] args)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument is "-h" or "-?")
            {
                values["help"] = null;
                continue;
            }

            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            string? value = null;
            if (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[++index];
            }

            values[argument[2..]] = value;
        }

        return new Cli(
            Connection: values.GetValueOrDefault("connection")
                ?? Environment.GetEnvironmentVariable("JESTY_DB"),
            Input: values.GetValueOrDefault("input"),
            Export: values.GetValueOrDefault("export"),
            Csv: values.GetValueOrDefault("csv"),
            Out: values.GetValueOrDefault("out") ?? Path.Combine("results", "online.md"),
            User: values.GetValueOrDefault("user"),
            K: ParseInt(values.GetValueOrDefault("k"), 10),
            MinHistory: ParseInt(values.GetValueOrDefault("min-history"), 10),
            CompletedOnly: !string.Equals(
                values.GetValueOrDefault("target"), "any", StringComparison.OrdinalIgnoreCase),
            Ablation: (values.GetValueOrDefault("ablation") ?? "none").ToLowerInvariant(),
            ContentMode: (values.GetValueOrDefault("content-mode") ?? "additive").ToLowerInvariant(),
            Measure: (values.GetValueOrDefault("measure") ?? "discovery").ToLowerInvariant(),
            IsHelp: values.ContainsKey("help") || values.ContainsKey("h"));
    }

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, out var parsed) && parsed > 0 ? parsed : fallback;
}

internal static class JsonOptions
{
    public static readonly JsonSerializerOptions Value = new() { WriteIndented = true };
}
