using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

public sealed class LocalMusicDeleter(
    MusicDbContext database,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<LocalMusicDeleter> logger)
{
    public async Task<bool> DeleteAsync(Guid songId, CancellationToken cancellationToken = default)
    {
        await LibrarySync.Gate.WaitAsync(cancellationToken);
        try
        {
            return await DeleteLockedAsync(songId, cancellationToken);
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
    }

    private async Task<bool> DeleteLockedAsync(Guid songId, CancellationToken cancellationToken)
    {
        var song = await database.Songs
            .SingleOrDefaultAsync(item => item.Id == songId, cancellationToken);
        if (song is null)
        {
            return false;
        }

        var configuredRoot = configuration["Music:Root"] ?? "music";
        var musicRoot = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(configuredRoot, environment.ContentRootPath));
        var filePath = Path.GetFullPath(song.FilePath);
        if (!IsSafeMusicFilePath(musicRoot, filePath))
        {
            throw new InvalidOperationException("The song file is outside the configured music folder.");
        }

        string? pendingDeletePath = null;
        if (File.Exists(filePath))
        {
            pendingDeletePath = Path.Combine(
                Path.GetDirectoryName(filePath)!,
                $".{Path.GetFileName(filePath)}.{Guid.NewGuid():N}.deleting");
            MoveWithRetry(filePath, pendingDeletePath);
        }

        try
        {
            database.Songs.Remove(song);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            if (pendingDeletePath is not null && File.Exists(pendingDeletePath))
            {
                try
                {
                    MoveWithRetry(pendingDeletePath, filePath);
                }
                catch (IOException restoreException)
                {
                    logger.LogCritical(
                        restoreException,
                        "Could not restore audio file {AudioFile} after its library entry failed to delete.",
                        filePath);
                    throw new IOException(
                        $"The library entry could not be deleted and the audio file could not be restored: {filePath}",
                        restoreException);
                }
            }

            throw;
        }

        if (pendingDeletePath is not null)
        {
            try
            {
                DeleteWithRetry(pendingDeletePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogError(exception, "Could not permanently delete audio file {AudioFile}.", pendingDeletePath);
                throw new IOException(
                    $"The song was removed from the library, but its audio file could not be permanently deleted: {pendingDeletePath}",
                    exception);
            }
        }

        RemoveEmptyParentDirectories(musicRoot, Path.GetDirectoryName(filePath)!);
        return true;
    }

    // A metadata lookup or a tag read can hold the file briefly. On Windows a
    // sharing violation would otherwise fail the whole delete, so retry a few
    // times before giving up.
    private static void MoveWithRetry(string source, string destination)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(source, destination);
                return;
            }
            catch (Exception exception) when (
                (exception is IOException or UnauthorizedAccessException)
                && attempt < 4)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    private static void DeleteWithRetry(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (Exception exception) when (
                (exception is IOException or UnauthorizedAccessException)
                && attempt < 4)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
        }
    }

    private static bool IsSafeMusicFilePath(string musicRoot, string filePath)
    {
        var relativePath = Path.GetRelativePath(musicRoot, filePath);
        if (Path.IsPathRooted(relativePath)
            || relativePath is "." or ".."
            || relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
            || relativePath.StartsWith($"..{Path.AltDirectorySeparatorChar}", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = relativePath.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        var directory = musicRoot;
        foreach (var segment in segments[..^1])
        {
            directory = Path.Combine(directory, segment);
            if (Directory.Exists(directory)
                && (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }
        }

        if (File.Exists(filePath)
            && (File.GetAttributes(filePath) & FileAttributes.ReparsePoint) != 0)
        {
            return false;
        }

        return segments.Length > 0;
    }

    private static void RemoveEmptyParentDirectories(string musicRoot, string directory)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        while (!string.Equals(directory, musicRoot, comparison)
            && IsSafeMusicFilePath(musicRoot, Path.Combine(directory, "placeholder")))
        {
            if (!Directory.Exists(directory) || Directory.EnumerateFileSystemEntries(directory).Any())
            {
                return;
            }

            Directory.Delete(directory);
            directory = Path.GetDirectoryName(directory)!;
        }
    }
}
