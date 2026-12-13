namespace Jesty.Music.Api.Services;

/// <summary>Free bytes on the volume that holds a folder.</summary>
public interface ISyncDiskSpace
{
    long AvailableBytes(string path);
}

/// <summary>
/// Answers with the free space of the mount that contains the library. The
/// folder may not exist yet (a fresh sync creates it), so the lookup walks up to
/// the nearest existing directory first.
/// </summary>
public sealed class SystemSyncDiskSpace : ISyncDiskSpace
{
    /// <summary>
    /// The nearest existing directory for a path, with its final symlink resolved.
    /// The library root is often a symlink to an external disk on a Pi; without
    /// resolving it the drive lookup would land on the SD card instead of the SSD.
    /// </summary>
    public static string ResolveExistingPath(string path)
    {
        var full = Path.GetFullPath(path);
        while (!Directory.Exists(full))
        {
            var parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(parent) || parent == full)
            {
                break;
            }

            full = parent;
        }

        return Directory.ResolveLinkTarget(full, returnFinalTarget: true)?.FullName ?? full;
    }

    public long AvailableBytes(string path)
    {
        try
        {
            var full = ResolveExistingPath(path);

            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var drive = DriveInfo.GetDrives()
                .Where(candidate => candidate.IsReady)
                .Where(candidate =>
                {
                    var root = Path.TrimEndingDirectorySeparator(
                        candidate.RootDirectory.FullName);
                    // A root such as "/" or "C:\\" already ends with the separator.
                    var prefix = root.EndsWith(Path.DirectorySeparatorChar)
                        ? root
                        : root + Path.DirectorySeparatorChar;
                    return full.Equals(root, comparison)
                        || full.StartsWith(prefix, comparison);
                })
                .OrderByDescending(candidate => candidate.RootDirectory.FullName.Length)
                .FirstOrDefault();
            return drive?.AvailableFreeSpace ?? 0;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }
}
