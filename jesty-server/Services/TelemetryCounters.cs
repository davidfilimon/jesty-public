namespace Jesty.Music.Api.Services;

public sealed record MinuteCounts(DateTimeOffset Minute, int Count, int Errors);

public sealed record RequestsSummary(
    long Total,
    long Errors,
    long ClientErrors,
    int LastMinute,
    MinuteCounts[] Series);

/// <summary>
/// In-memory request counters for the dashboard. Kept separate from MongoDB so
/// the graphs keep working when log storage is offline.
/// </summary>
public sealed class TelemetryCounters
{
    private const int SeriesMinutes = 30;

    private readonly object gate = new();
    private readonly Dictionary<DateTimeOffset, (int Count, int Errors)> minutes = new();
    private long total;
    private long errors;
    private long clientErrors;

    public void Record(int statusCode)
    {
        var minute = CurrentMinute();
        lock (gate)
        {
            total++;
            // 4xx responses are client behaviour (expired tokens, missing
            // avatars, probing). Only 5xx means the server itself failed, so
            // that is what the dashboard reports as "errors".
            var isServerError = statusCode >= 500;
            var isClientError = statusCode is >= 400 and < 500;
            if (isServerError)
            {
                errors++;
            }

            if (isClientError)
            {
                clientErrors++;
            }

            minutes.TryGetValue(minute, out var bucket);
            minutes[minute] = (bucket.Count + 1, bucket.Errors + (isServerError ? 1 : 0));

            var cutoff = minute.AddMinutes(-SeriesMinutes);
            foreach (var stale in minutes.Keys.Where(key => key < cutoff).ToArray())
            {
                minutes.Remove(stale);
            }
        }
    }

    public RequestsSummary Snapshot()
    {
        var now = CurrentMinute();
        lock (gate)
        {
            var series = new MinuteCounts[SeriesMinutes];
            for (var index = 0; index < SeriesMinutes; index++)
            {
                var minute = now.AddMinutes(index - (SeriesMinutes - 1));
                minutes.TryGetValue(minute, out var bucket);
                series[index] = new MinuteCounts(minute, bucket.Count, bucket.Errors);
            }

            var lastMinute = series[^1].Count;
            return new RequestsSummary(total, errors, clientErrors, lastMinute, series);
        }
    }

    private static DateTimeOffset CurrentMinute()
    {
        var now = DateTimeOffset.UtcNow;
        return new DateTimeOffset(
            now.Year,
            now.Month,
            now.Day,
            now.Hour,
            now.Minute,
            0,
            TimeSpan.Zero);
    }
}
