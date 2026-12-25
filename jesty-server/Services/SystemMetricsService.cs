using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Jesty.Music.Api.Services;

public sealed record MetricSample(
    DateTimeOffset Timestamp,
    double CpuPercent,
    double WorkingSetMb,
    int Threads);

public sealed record SystemMemoryInfo(double TotalMb, double AvailableMb);

public sealed record LoadAverage(double? One, double? Five, double? Fifteen);

public sealed record DiskUsage(string Path, double TotalGb, double FreeGb);

/// <summary>
/// Samples CPU and memory for the API process every couple of seconds so the
/// admin dashboard can draw a graph without waiting for history to build up.
/// Linux-only extras (system memory, load average) are read from /proc and are
/// simply omitted on other platforms.
/// </summary>
public sealed class SystemMetricsService : BackgroundService
{
    private const int MaxSamples = 150;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly Queue<MetricSample> samples = new();
    private readonly ILogger<SystemMetricsService> logger;

    public SystemMetricsService(ILogger<SystemMetricsService> logger)
    {
        this.logger = logger;
    }

    public IReadOnlyList<MetricSample> Snapshot()
    {
        lock (samples)
        {
            return samples.ToArray();
        }
    }

    public static SystemMemoryInfo? ReadSystemMemory()
    {
        var values = ReadProcFile("/proc/meminfo");
        if (values is not null
            && values.TryGetValue("MemTotal", out var total)
            && values.TryGetValue("MemAvailable", out var available))
        {
            return new SystemMemoryInfo(
                Math.Round(total / 1024d, 1),
                Math.Round(available / 1024d, 1));
        }

        return OperatingSystem.IsMacOS() ? ReadMacSystemMemory() : null;
    }

    public static LoadAverage ReadLoadAverage()
    {
        try
        {
            var text = File.ReadAllText("/proc/loadavg");
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return new LoadAverage(
                Parse(parts.ElementAtOrDefault(0)),
                Parse(parts.ElementAtOrDefault(1)),
                Parse(parts.ElementAtOrDefault(2)));
        }
        catch
        {
            return ReadLibcLoadAverage();
        }
    }

    public static DiskUsage? ReadDisk(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var drive = FindDrive(fullPath);
            if (drive is null || !drive.IsReady)
            {
                return null;
            }

            return new DiskUsage(
                drive.Name,
                Math.Round(drive.TotalSize / 1024d / 1024d / 1024d, 1),
                Math.Round(drive.AvailableFreeSpace / 1024d / 1024d / 1024d, 1));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// On Windows a drive is a path root; on Unix <see cref="Path.GetPathRoot"/>
    /// always returns "/", so the mounted filesystem holding the path has to be
    /// found by picking the longest mount point that prefixes it.
    /// </summary>
    private static DriveInfo? FindDrive(string fullPath)
    {
        if (OperatingSystem.IsWindows())
        {
            var root = Path.GetPathRoot(fullPath);
            return string.IsNullOrWhiteSpace(root) ? null : new DriveInfo(root);
        }

        DriveInfo? best = null;
        foreach (var candidate in DriveInfo.GetDrives())
        {
            var name = candidate.Name;
            var trimmed = name.TrimEnd('/');
            var prefixes = fullPath.Equals(trimmed, StringComparison.Ordinal)
                || fullPath.StartsWith(trimmed + "/", StringComparison.Ordinal);
            if (prefixes && (best is null || name.Length > best.Name.Length))
            {
                best = candidate;
            }
        }

        // Every path is under "/", so a root fallback always works.
        return best ?? new DriveInfo("/");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var process = Process.GetCurrentProcess();
        var previousCpu = process.TotalProcessorTime;
        var previousAt = Stopwatch.GetTimestamp();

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

            try
            {
                process.Refresh();
                var now = Stopwatch.GetTimestamp();
                var cpu = process.TotalProcessorTime;
                var elapsed = (now - previousAt) / (double)Stopwatch.Frequency;
                var used = (cpu - previousCpu).TotalSeconds;
                var percent = elapsed > 0
                    ? Math.Clamp(used / elapsed / Environment.ProcessorCount * 100d, 0, 100)
                    : 0;

                previousCpu = cpu;
                previousAt = now;

                var sample = new MetricSample(
                    DateTimeOffset.UtcNow,
                    Math.Round(percent, 1),
                    Math.Round(process.WorkingSet64 / 1024d / 1024d, 1),
                    process.Threads.Count);

                lock (samples)
                {
                    samples.Enqueue(sample);
                    while (samples.Count > MaxSamples)
                    {
                        samples.Dequeue();
                    }
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Could not sample system metrics.");
            }
        }
    }

    private static Dictionary<string, double>? ReadProcFile(string path)
    {
        try
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines(path))
            {
                var separator = line.IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }

                var key = line[..separator];
                var remainder = line[(separator + 1)..].Trim()
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (remainder.Length > 0
                    && double.TryParse(remainder[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    values[key] = value;
                }
            }

            return values.Count > 0 ? values : null;
        }
        catch
        {
            return null;
        }
    }

    private static readonly object MacMemoryGate = new();
    private static SystemMemoryInfo? macMemory;
    private static DateTimeOffset macMemoryAt;

    private static SystemMemoryInfo? ReadMacSystemMemory()
    {
        lock (MacMemoryGate)
        {
            if (macMemory is not null
                && DateTimeOffset.UtcNow - macMemoryAt < TimeSpan.FromSeconds(10))
            {
                return macMemory;
            }
        }

        var totalText = RunForOutput("sysctl", ["-n", "hw.memsize"]);
        var vmStat = RunForOutput("vm_stat", []);
        if (!long.TryParse(totalText?.Trim(), out var totalBytes) || vmStat is null)
        {
            return null;
        }

        var pageSize = ReadPageSize(vmStat);
        var free = ReadPages(vmStat, "Pages free");
        if (pageSize is null || free is null)
        {
            return null;
        }

        // Inactive and speculative pages are reclaimable, so count them as
        // available the same way Linux's MemAvailable does.
        var reusable = free.Value
            + (ReadPages(vmStat, "Pages inactive") ?? 0)
            + (ReadPages(vmStat, "Pages speculative") ?? 0);
        var info = new SystemMemoryInfo(
            Math.Round(totalBytes / 1024d / 1024d, 1),
            Math.Round(reusable * pageSize.Value / 1024d / 1024d, 1));

        lock (MacMemoryGate)
        {
            macMemory = info;
            macMemoryAt = DateTimeOffset.UtcNow;
        }

        return info;
    }

    private static long? ReadPageSize(string vmStat)
    {
        const string marker = "page size of ";
        var index = vmStat.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var start = index + marker.Length;
        var end = start;
        while (end < vmStat.Length && char.IsAsciiDigit(vmStat[end]))
        {
            end++;
        }

        return long.TryParse(vmStat[start..end], out var pageSize) ? pageSize : null;
    }

    private static long? ReadPages(string vmStat, string label)
    {
        var index = vmStat.IndexOf(label + ":", StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var start = index + label.Length + 1;
        while (start < vmStat.Length && char.IsWhiteSpace(vmStat[start]))
        {
            start++;
        }

        var end = start;
        while (end < vmStat.Length && char.IsAsciiDigit(vmStat[end]))
        {
            end++;
        }

        return long.TryParse(vmStat[start..end], out var pages) ? pages : null;
    }

    internal static string? RunForOutput(string fileName, string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(3000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Already gone.
                }

                return null;
            }

            return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : null;
        }
        catch
        {
            return null;
        }
    }

    [DllImport("libc", EntryPoint = "getloadavg")]
    private static extern int GetLoadAverage([Out] double[] averages, int count);

    private static LoadAverage ReadLibcLoadAverage()
    {
        if (OperatingSystem.IsWindows())
        {
            return new LoadAverage(null, null, null);
        }

        try
        {
            var values = new double[3];
            if (GetLoadAverage(values, values.Length) == values.Length)
            {
                return new LoadAverage(
                    Math.Round(values[0], 2),
                    Math.Round(values[1], 2),
                    Math.Round(values[2], 2));
            }
        }
        catch
        {
            // libc without getloadavg.
        }

        return new LoadAverage(null, null, null);
    }

    private static double? Parse(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
}
