using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class GpuProbeTests
{
    [Fact]
    public void ParsesNvidiaSmiCsv()
    {
        const string output = "NVIDIA GeForce RTX 3060, 23, 1536, 12288\n";

        Assert.True(GpuProbe.TryParseNvidiaSmi(output, out var reading));
        Assert.Equal("NVIDIA GeForce RTX 3060", reading.Name);
        Assert.Equal(23, reading.UsagePercent);
        Assert.Equal(1536, reading.MemoryUsedMb);
        Assert.Equal(12288, reading.MemoryTotalMb);
    }

    [Fact]
    public void SkipsUnusableNvidiaSmiRows()
    {
        const string output = """
            NVIDIA GeForce RTX 3060, [N/A], 1536, 12288
            NVIDIA GeForce RTX 4090, 41.5, 2048, 24564
            """;

        Assert.True(GpuProbe.TryParseNvidiaSmi(output, out var reading));
        Assert.Equal("NVIDIA GeForce RTX 4090", reading.Name);
        Assert.Equal(41.5, reading.UsagePercent);
        Assert.Equal(2048, reading.MemoryUsedMb);
    }

    [Fact]
    public void KeepsCommasInsideTheGpuName()
    {
        const string output = "NVIDIA A100, 40GB, 12, 1024, 40960";

        Assert.True(GpuProbe.TryParseNvidiaSmi(output, out var reading));
        Assert.Equal("NVIDIA A100, 40GB", reading.Name);
        Assert.Equal(12, reading.UsagePercent);
        Assert.Equal(1024, reading.MemoryUsedMb);
        Assert.Equal(40960, reading.MemoryTotalMb);
    }

    [Fact]
    public void ClampsNvidiaSmiUtilization()
    {
        const string output = "NVIDIA GPU, 150, 100, 1000";

        Assert.True(GpuProbe.TryParseNvidiaSmi(output, out var reading));
        Assert.Equal(100, reading.UsagePercent);
    }

    [Fact]
    public void RejectsMalformedNvidiaSmiOutput()
    {
        Assert.False(GpuProbe.TryParseNvidiaSmi("", out _));
        Assert.False(GpuProbe.TryParseNvidiaSmi("NVIDIA GPU, 10, 20", out _));
        Assert.False(GpuProbe.TryParseNvidiaSmi("NVIDIA GPU, n/a, n/a, n/a", out _));
    }

    [Fact]
    public void ReadsAmdSysfsCounters()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-drm-{Guid.NewGuid():N}");
        var device = Path.Combine(root, "card0", "device");
        Directory.CreateDirectory(device);
        try
        {
            File.WriteAllText(Path.Combine(device, "gpu_busy_percent"), "37\n");
            File.WriteAllText(Path.Combine(device, "mem_info_vram_used"), (512L * 1024 * 1024).ToString());
            File.WriteAllText(Path.Combine(device, "mem_info_vram_total"), (8L * 1024 * 1024 * 1024).ToString());
            File.WriteAllText(Path.Combine(device, "vendor"), "0x1002\n");

            Assert.True(GpuProbe.TryReadAmdSysfs(root, out var reading));
            Assert.Equal("AMD GPU", reading.Name);
            Assert.Equal(37, reading.UsagePercent);
            Assert.Equal(512, reading.MemoryUsedMb);
            Assert.Equal(8192, reading.MemoryTotalMb);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void IgnoresConnectorEntriesInDrm()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-drm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "card0-DP-1", "device"));
        try
        {
            File.WriteAllText(
                Path.Combine(root, "card0-DP-1", "device", "gpu_busy_percent"),
                "50");

            Assert.False(GpuProbe.TryReadAmdSysfs(root, out _));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DetectsSuspendedNvidiaPciGpuWithoutWakingIt()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-pci-{Guid.NewGuid():N}");
        var gpu = Path.Combine(root, "0000:01:00.0");
        var audio = Path.Combine(root, "0000:01:00.1");
        Directory.CreateDirectory(Path.Combine(gpu, "power"));
        Directory.CreateDirectory(Path.Combine(audio, "power"));
        try
        {
            File.WriteAllText(Path.Combine(gpu, "vendor"), "0x10de\n");
            File.WriteAllText(Path.Combine(gpu, "class"), "0x030200\n");
            File.WriteAllText(Path.Combine(gpu, "power", "runtime_status"), "suspended\n");
            // Sibling HDMI audio function staying active must not mask the GPU state.
            File.WriteAllText(Path.Combine(audio, "vendor"), "0x10de\n");
            File.WriteAllText(Path.Combine(audio, "class"), "0x040300\n");
            File.WriteAllText(Path.Combine(audio, "power", "runtime_status"), "active\n");

            Assert.True(GpuProbe.IsNvidiaPciSuspended(root));

            File.WriteAllText(Path.Combine(gpu, "power", "runtime_status"), "active\n");
            Assert.False(GpuProbe.IsNvidiaPciSuspended(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void IgnoresNonDisplayNvidiaPciDevices()
    {
        var root = Path.Combine(Path.GetTempPath(), $"jesty-pci-{Guid.NewGuid():N}");
        var audio = Path.Combine(root, "0000:01:00.1");
        Directory.CreateDirectory(Path.Combine(audio, "power"));
        try
        {
            File.WriteAllText(Path.Combine(audio, "vendor"), "0x10de\n");
            File.WriteAllText(Path.Combine(audio, "class"), "0x040300\n");
            File.WriteAllText(Path.Combine(audio, "power", "runtime_status"), "suspended\n");

            Assert.False(GpuProbe.IsNvidiaPciSuspended(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
