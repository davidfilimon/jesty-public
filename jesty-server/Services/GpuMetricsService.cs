namespace Jesty.Music.Api.Services;

public sealed record GpuMetricSample(
    DateTimeOffset Timestamp,
    double UsagePercent,
    double MemoryUsedMb);

public sealed record GpuMetricsData(
    bool Available,
    string? Name,
    double UsagePercent,
    double MemoryUsedMb,
    double MemoryTotalMb,
    IReadOnlyList<GpuMetricSample> Samples);

/// <summary>
/// Samples the local GPU every couple of seconds so the admin dashboard can
/// draw live utilization and VRAM graphs. When no GPU source is available the
/// snapshot reports <see cref="GpuMetricsData.Available"/> as false and the UI
/// hides the charts; detection is retried occasionally in case a device or
/// driver library appears later.
/// </summary>
public sealed class GpuMetricsService : BackgroundService
{
    private const int MaxSamples = 150;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(15);

    private readonly Queue<GpuMetricSample> samples = new();
    private readonly ILogger<GpuMetricsService> logger;

    private GpuReading? current;
    private DateTimeOffset nextProbeAt;
    private int consecutiveFailures;
    private bool warnedUnavailable;

    public GpuMetricsService(ILogger<GpuMetricsService> logger)
    {
        this.logger = logger;
    }

    public GpuMetricsData Snapshot()
    {
        lock (samples)
        {
            var latest = samples.LastOrDefault();
            return new GpuMetricsData(
                current is not null,
                current?.Name,
                latest?.UsagePercent ?? 0,
                latest?.MemoryUsedMb ?? 0,
                current?.MemoryTotalMb ?? 0,
                samples.ToArray());
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (DateTimeOffset.UtcNow < nextProbeAt)
            {
                continue;
            }

            try
            {
                if (!GpuProbe.TryRead(current, out var reading))
                {
                    MarkUnavailable();
                    continue;
                }

                var sample = new GpuMetricSample(
                    DateTimeOffset.UtcNow,
                    Math.Round(reading.UsagePercent, 1),
                    Math.Round(reading.MemoryUsedMb, 1));
                lock (samples)
                {
                    current = reading;
                    consecutiveFailures = 0;
                    samples.Enqueue(sample);
                    while (samples.Count > MaxSamples)
                    {
                        samples.Dequeue();
                    }
                }

                if (warnedUnavailable)
                {
                    warnedUnavailable = false;
                    logger.LogInformation("GPU metrics available again: {Name}.", reading.Name);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Could not sample GPU metrics.");
            }
        }
    }

    private void MarkUnavailable()
    {
        lock (samples)
        {
            consecutiveFailures++;
            if (consecutiveFailures < 3 && current is not null)
            {
                return;
            }

            current = null;
            samples.Clear();
            nextProbeAt = DateTimeOffset.UtcNow + RetryInterval;
        }

        if (!warnedUnavailable)
        {
            warnedUnavailable = true;
            logger.LogInformation(
                "No GPU metrics source detected; the admin dashboard will hide the GPU graphs.");
        }
    }
}
