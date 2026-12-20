using System.Text;
using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Older library scans used to file every track under the playlist name (or
/// "Unknown Album"), so a correct album name found later lived only in the
/// database while the file stayed in the wrong folder. When the lookup fills an
/// album for such a file, the song is moved into the album's folder so the disk
/// matches the library. Files the user filed themselves are never touched.
/// </summary>
public sealed class SongFileOrganizer(
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<SongFileOrganizer> logger)
{
    private const string UnknownAlbumFolder = "Unknown Album";

    /// <summary>
    /// Moves the file into <c>&lt;Music:Root&gt;/&lt;album&gt;</c> and updates the
    /// row, returning false when the folder already is the album, the name
    /// collides or the file is missing. <paramref name="anyFolder"/> also moves
    /// files out of folders the user created, which the reorganisation pass uses
    /// for albums the lookup filled in earlier.
    /// </summary>
    public bool MoveIntoAlbumFolder(
        Song song,
        string album,
        IEnumerable<string> playlistNames,
        bool anyFolder = false)
    {
        var source = song.FilePath;
        if (string.IsNullOrWhiteSpace(album) || string.IsNullOrWhiteSpace(source))
        {
            return false;
        }

        try
        {
            if (!File.Exists(source)
                || (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            var directory = Path.GetDirectoryName(source);
            if (directory is null)
            {
                return false;
            }

            var root = GetMusicRoot();
            if (ContainsReparsePoint(root, directory))
            {
                return false;
            }

            var folder = Path.GetFileName(directory);
            var albumFolder = SafeFolderName(album);
            if (albumFolder.Length == 0
                || string.Equals(folder, albumFolder, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var isInRoot = string.Equals(
                Path.TrimEndingDirectorySeparator(directory),
                root,
                StringComparison.OrdinalIgnoreCase);
            var isPlaceholder = string.Equals(folder, UnknownAlbumFolder, StringComparison.OrdinalIgnoreCase);
            var isPlaylistFolder = playlistNames.Any(name =>
                string.Equals(name.Trim(), folder, StringComparison.OrdinalIgnoreCase));
            if (!anyFolder && !isInRoot && !isPlaceholder && !isPlaylistFolder)
            {
                // The user keeps their own folder layout; only the leftovers of an
                // older library layout (and loose files) are reorganised.
                return false;
            }

            var targetDirectory = Path.Combine(root, albumFolder);
            var target = Path.Combine(targetDirectory, Path.GetFileName(source));
            if (string.Equals(target, source, StringComparison.Ordinal))
            {
                return false;
            }

            if (ContainsReparsePoint(root, targetDirectory))
            {
                return false;
            }

            if (Directory.Exists(targetDirectory)
                && (File.GetAttributes(targetDirectory) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            if (File.Exists(target))
            {
                logger.LogInformation("Left {Path} in place: {Target} already exists.", source, target);
                return false;
            }

            Directory.CreateDirectory(targetDirectory);
            if ((File.GetAttributes(targetDirectory) & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            File.Move(source, target);
            song.FilePath = target;
            logger.LogInformation("Moved {Path} into {Target}.", source, target);
            return true;
        }
        catch (Exception exception) when (
            exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or ArgumentException)
        {
            logger.LogWarning(exception, "Could not move {Path} into its album folder.", source);
            return false;
        }
    }

    /// <summary>
    /// A file the pass moved, so the caller can put it back when the database
    /// write that records the new path fails.
    /// </summary>
    public sealed record MovedLooseFile(Song Song, string OriginalPath);

    /// <summary>
    /// Files the tracks that sit loose in the library root (or in
    /// "Unknown Album") into the folder named after their album. The rescan
    /// calls it because an album that came from the file's own tags never goes
    /// through the Deezer lookup, so without this pass an uploaded file with a
    /// good tag album would stay in the root forever. Folders the user created
    /// are left alone: <see cref="MoveIntoAlbumFolder"/> only moves out of the
    /// root and the neutral folder while <c>anyFolder</c> is false.
    /// </summary>
    public IReadOnlyList<MovedLooseFile> FileLooseSongs(IEnumerable<Song> songs)
    {
        var filed = new List<MovedLooseFile>();
        foreach (var song in songs)
        {
            if (string.IsNullOrWhiteSpace(song.Album) || GenreTags.IsPlaceholder(song.Album))
            {
                continue;
            }

            var originalPath = song.FilePath;
            if (MoveIntoAlbumFolder(song, song.Album, []))
            {
                filed.Add(new MovedLooseFile(song, originalPath));
            }
        }

        return filed;
    }

    /// <summary>
    /// Undoes a move when the database write that records it fails, so the row and
    /// the file on disk never point at different paths.
    /// </summary>
    public void MoveBack(Song song, string originalPath)
    {
        var moved = song.FilePath;
        if (string.IsNullOrWhiteSpace(moved)
            || string.IsNullOrWhiteSpace(originalPath)
            || string.Equals(moved, originalPath, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            if (File.Exists(moved) && !File.Exists(originalPath))
            {
                var directory = Path.GetDirectoryName(originalPath);
                if (directory is not null)
                {
                    Directory.CreateDirectory(directory);
                }

                File.Move(moved, originalPath);
            }

            song.FilePath = originalPath;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            logger.LogWarning(exception, "Could not move {Path} back to {Original}.", moved, originalPath);
        }
    }

    private string GetMusicRoot()
    {
        var configuredRoot = configuration["Music:Root"] ?? "music";
        return Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(configuredRoot, environment.ContentRootPath));
    }

    private static bool ContainsReparsePoint(string root, string directory)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!current.Equals(fullRoot, StringComparison.Ordinal)
            && !current.StartsWith($"{fullRoot}{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            return true;
        }

        while (current.Length >= fullRoot.Length
            && current.StartsWith(fullRoot, StringComparison.Ordinal))
        {
            if (Directory.Exists(current)
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            if (current.Equals(fullRoot, StringComparison.Ordinal))
            {
                break;
            }

            current = Path.GetDirectoryName(current) ?? fullRoot;
        }

        return false;
    }

    public static string SafeFolderName(string album)
    {
        // Only characters this platform refuses: on Linux and macOS a '>' is a
        // perfectly good folder character, and replacing it made the folder differ
        // from the album for no reason.
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(album.Length);
        foreach (var character in album.Trim())
        {
            builder.Append(invalid.Contains(character) ? '-' : character);
        }

        var name = builder.ToString().Trim().TrimEnd('.');
        return name is "." or ".." ? string.Empty : name;
    }

}
