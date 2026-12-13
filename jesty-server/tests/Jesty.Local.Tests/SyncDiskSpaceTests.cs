using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class SyncDiskSpaceTests
{
    [Fact]
    public void ReportsFreeSpaceForATempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"jesty-space-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            Assert.True(new SystemSyncDiskSpace().AvailableBytes(folder) > 0);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void WalksUpToAnExistingParentForANewLibraryFolder()
    {
        var parent = Path.Combine(Path.GetTempPath(), $"jesty-space-{Guid.NewGuid():N}");
        Directory.CreateDirectory(parent);
        try
        {
            // The sync creates the library folder itself; the probe must still find
            // the volume of the nearest directory that exists.
            var missing = Path.Combine(parent, "music", "new");
            Assert.True(new SystemSyncDiskSpace().AvailableBytes(missing) > 0);
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void ResolvesASymlinkedLibraryFolderToItsTarget()
    {
        var parent = Path.Combine(Path.GetTempPath(), $"jesty-space-{Guid.NewGuid():N}");
        var target = Path.Combine(parent, "ssd", "music");
        var link = Path.Combine(parent, "music");
        Directory.CreateDirectory(target);
        try
        {
            try
            {
                Directory.CreateSymbolicLink(link, target);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Some environments do not allow creating symlinks; nothing to test here.
                return;
            }

            Assert.Equal(
                SystemSyncDiskSpace.ResolveExistingPath(target),
                SystemSyncDiskSpace.ResolveExistingPath(link));
            Assert.True(new SystemSyncDiskSpace().AvailableBytes(link) > 0);
        }
        finally
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }

            if (Directory.Exists(parent))
            {
                Directory.Delete(parent, recursive: true);
            }
        }
    }
}
