using System.Globalization;
using System.Runtime.InteropServices;

namespace Jesty.Music.Api.Services;

public readonly record struct GpuReading(
    string Name,
    double UsagePercent,
    double MemoryUsedMb,
    double MemoryTotalMb);

/// <summary>
/// Reads live GPU utilization from the local machine. The first source that
/// answers wins: NVML (NVIDIA's driver library, present in containers that
/// reserve a GPU), nvidia-smi, then AMD's DRM sysfs counters. A missing
/// library, utility or device simply means "no GPU", never an error.
/// </summary>
internal static class GpuProbe
{
    public static bool TryRead(out GpuReading reading) =>
        TryRead(previous: null, out reading);

    public static bool TryRead(GpuReading? previous, out GpuReading reading)
    {
        // On laptops with NVIDIA Runtime D3 (fine-grained), calling NVML or
        // nvidia-smi wakes a suspended GPU out of 0 W sleep. Reading sysfs
        // runtime_status does not wake the PCI device, so report 0% / 0 MB
        // while every NVIDIA GPU is suspended instead of breaking sleep.
        if (OperatingSystem.IsLinux() && IsNvidiaPciSuspended())
        {
            reading = new GpuReading(
                previous?.Name ?? "NVIDIA GPU (sleeping)",
                0,
                0,
                previous?.MemoryTotalMb ?? 0);
            return true;
        }

        if (TryReadNvml(out reading))
        {
            return true;
        }

        if (TryReadNvidiaSmi(out reading))
        {
            return true;
        }

        if (TryReadAmdSysfs(out reading))
        {
            return true;
        }

        reading = default;
        return false;
    }

    internal static bool IsNvidiaPciSuspended(string pciRoot = "/sys/bus/pci/devices")
    {
        try
        {
            if (!Directory.Exists(pciRoot))
            {
                return false;
            }

            var foundGpu = false;
            foreach (var device in Directory.EnumerateDirectories(pciRoot))
            {
                var vendor = ReadText(Path.Combine(device, "vendor"));
                if (!string.Equals(vendor, "0x10de", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // PCI class 0x03xxxx is Display controller (VGA / 3D); ignore
                // sibling HDMI audio functions (0x0403xx) on the same card.
                var pciClass = ReadText(Path.Combine(device, "class"));
                if (pciClass is null || !pciClass.StartsWith("0x03", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foundGpu = true;
                var status = ReadText(Path.Combine(device, "power", "runtime_status"));
                if (!string.Equals(status, "suspended", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return foundGpu;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParseNvidiaSmi(string output, out GpuReading reading)
    {
        reading = default;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var parts = line.Split(',').Select(part => part.Trim()).ToArray();
            if (parts.Length < 4)
            {
                continue;
            }

            // The name goes first and is the only free-form field; parse the
            // three numeric columns from the end so a comma in a name is safe.
            var name = string.Join(", ", parts[..^3]).Trim();
            if (!TryParseNumber(parts[^3], out var usage)
                || !TryParseNumber(parts[^2], out var used)
                || !TryParseNumber(parts[^1], out var total))
            {
                continue;
            }

            reading = new GpuReading(
                string.IsNullOrWhiteSpace(name) ? "NVIDIA GPU" : name,
                Math.Round(Math.Clamp(usage, 0, 100), 1),
                Math.Round(Math.Max(used, 0), 1),
                Math.Round(Math.Max(total, 0), 1));
            return true;
        }

        return false;
    }

    private static bool TryReadNvml(out GpuReading reading)
    {
        reading = default;
        if (!Nvml.TryLoad(out var nvml))
        {
            return false;
        }

        var count = nvml.GetDeviceCount();
        if (count is null or <= 0 || !nvml.TryGetHandle(0, out var device))
        {
            return false;
        }

        if (!nvml.TryGetUtilization(device, out var usage))
        {
            return false;
        }

        var memory = nvml.TryGetMemory(device, out var info) ? info : default;
        reading = new GpuReading(
            nvml.GetName(device) ?? "NVIDIA GPU",
            Math.Round(Math.Clamp(usage, 0, 100), 1),
            BytesToMegabytes(memory.Used),
            BytesToMegabytes(memory.Total));
        return true;
    }

    private static bool TryReadNvidiaSmi(out GpuReading reading)
    {
        reading = default;
        var output = SystemMetricsService.RunForOutput("nvidia-smi", [
            "--query-gpu=name,utilization.gpu,memory.used,memory.total",
            "--format=csv,noheader,nounits"
        ]);
        return output is not null && TryParseNvidiaSmi(output, out reading);
    }

    private static bool TryReadAmdSysfs(out GpuReading reading)
    {
        if (!OperatingSystem.IsLinux())
        {
            reading = default;
            return false;
        }

        return TryReadAmdSysfs("/sys/class/drm", out reading);
    }

    internal static bool TryReadAmdSysfs(string drmRoot, out GpuReading reading)
    {
        reading = default;
        try
        {
            var cards = Directory.EnumerateDirectories(drmRoot, "card*")
                .OrderBy(path => path, StringComparer.Ordinal);
            foreach (var card in cards)
            {
                var suffix = Path.GetFileName(card)[4..];
                if (suffix.Length == 0 || !suffix.All(char.IsAsciiDigit))
                {
                    continue;
                }

                var devicePath = Path.Combine(card, "device");
                var busy = ReadNumber(Path.Combine(devicePath, "gpu_busy_percent"));
                var used = ReadNumber(Path.Combine(devicePath, "mem_info_vram_used"));
                var total = ReadNumber(Path.Combine(devicePath, "mem_info_vram_total"));
                if (busy is null && used is null)
                {
                    continue;
                }

                var vendorId = ReadText(Path.Combine(devicePath, "vendor"));
                var product = ReadText(Path.Combine(devicePath, "product_name"));
                var vendor = vendorId switch
                {
                    "0x1002" => "AMD",
                    "0x8086" => "Intel",
                    _ => "GPU"
                };

                reading = new GpuReading(
                    product ?? (vendor == "AMD" ? "AMD GPU" : $"{vendor} GPU"),
                    Math.Round(Math.Clamp(busy ?? 0, 0, 100), 1),
                    used is null ? 0 : Math.Round(used.Value / 1024d / 1024d, 1),
                    total is null ? 0 : Math.Round(total.Value / 1024d / 1024d, 1));
                return true;
            }
        }
        catch
        {
            // sysfs may not expose DRM devices inside a container.
        }

        return false;
    }

    private static double BytesToMegabytes(ulong bytes) =>
        Math.Round(bytes / 1024d / 1024d, 1);

    private static double? ReadNumber(string path)
    {
        var text = ReadText(path);
        return text is not null && TryParseNumber(text, out var value) ? value : null;
    }

    private static string? ReadText(string path)
    {
        try
        {
            var text = File.ReadAllText(path).Trim();
            return text.Length > 0 ? text : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(
            text.Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out value);

    private static class Nvml
    {
        private static readonly object Gate = new();
        private static readonly string[] LibraryCandidates = OperatingSystem.IsWindows()
            ? ["nvml.dll"]
            :
            [
                "libnvidia-ml.so.1",
                "libnvidia-ml.so",
                "/usr/lib/x86_64-linux-gnu/libnvidia-ml.so.1",
                "/usr/lib64/libnvidia-ml.so.1"
            ];

        private static Api? instance;

        public static bool TryLoad(out Api api)
        {
            lock (Gate)
            {
                // Failures are retried on the next probe so a driver that comes
                // up after the server can still be picked up without a restart.
                instance ??= Api.Create();
                api = instance!;
                return api is not null;
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int InitDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int GetCountDelegate(out uint count);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int GetHandleDelegate(uint index, out IntPtr device);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int GetNameDelegate(IntPtr device, IntPtr name, uint length);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int GetUtilizationDelegate(IntPtr device, out Utilization utilization);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate int GetMemoryDelegate(IntPtr device, out MemoryInfo memory);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Utilization
        {
            public uint Gpu;
            public uint Memory;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MemoryInfo
        {
            public ulong Total;
            public ulong Free;
            public ulong Used;
        }

        internal sealed class Api(
            GetCountDelegate getCount,
            GetHandleDelegate getHandle,
            GetNameDelegate getName,
            GetUtilizationDelegate getUtilization,
            GetMemoryDelegate getMemory)
        {
            public static Api? Create()
            {
                foreach (var candidate in LibraryCandidates)
                {
                    if (!NativeLibrary.TryLoad(candidate, out var library))
                    {
                        continue;
                    }

                    var init = Bind<InitDelegate>(library, "nvmlInit_v2", "nvmlInit");
                    var getCount = Bind<GetCountDelegate>(library, "nvmlDeviceGetCount_v2", "nvmlDeviceGetCount");
                    var getHandle = Bind<GetHandleDelegate>(library, "nvmlDeviceGetHandleByIndex_v2", "nvmlDeviceGetHandleByIndex");
                    var getName = Bind<GetNameDelegate>(library, "nvmlDeviceGetName");
                    var getUtilization = Bind<GetUtilizationDelegate>(library, "nvmlDeviceGetUtilizationRates");
                    var getMemory = Bind<GetMemoryDelegate>(library, "nvmlDeviceGetMemoryInfo");
                    if (init is null
                        || getCount is null
                        || getHandle is null
                        || getName is null
                        || getUtilization is null
                        || getMemory is null)
                    {
                        continue;
                    }

                    if (init() != 0)
                    {
                        continue;
                    }

                    return new Api(getCount, getHandle, getName, getUtilization, getMemory);
                }

                return null;
            }

            public int? GetDeviceCount() =>
                getCount(out var count) == 0 ? (int)Math.Min(count, int.MaxValue) : null;

            public bool TryGetHandle(uint index, out IntPtr device) =>
                getHandle(index, out device) == 0 && device != IntPtr.Zero;

            public bool TryGetUtilization(IntPtr device, out double percent)
            {
                if (getUtilization(device, out var utilization) == 0)
                {
                    percent = utilization.Gpu;
                    return true;
                }

                percent = 0;
                return false;
            }

            public bool TryGetMemory(IntPtr device, out MemoryInfo memory) =>
                getMemory(device, out memory) == 0;

            public string? GetName(IntPtr device)
            {
                const int capacity = 128;
                var buffer = Marshal.AllocHGlobal(capacity);
                try
                {
                    if (getName(device, buffer, capacity) != 0)
                    {
                        return null;
                    }

                    var name = Marshal.PtrToStringUTF8(buffer);
                    return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            private static T? Bind<T>(IntPtr library, params string[] names) where T : Delegate
            {
                foreach (var name in names)
                {
                    if (NativeLibrary.TryGetExport(library, name, out var address))
                    {
                        try
                        {
                            return Marshal.GetDelegateForFunctionPointer<T>(address);
                        }
                        catch
                        {
                            // Wrong signature for this driver build; try the next alias.
                        }
                    }
                }

                return null;
            }
        }
    }
}
