using Microsoft.EntityFrameworkCore;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Jesty.Music.Api.Services;

public sealed class LocalMusicScanner(
    MusicDbContext database,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<LocalMusicScanner> logger)
{
    private static readonly HashSet<string> SupportedExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".aac",
            ".flac",
            ".m4a",
            ".mp3",
            ".ogg",
            ".opus",
            ".wav"
        };

    public async Task<ScanResult> ScanAsync(
        CancellationToken cancellationToken = default)
    {
        var root = GetMusicRoot();
        if (!Directory.Exists(root))
        {
            // Creating the folder here turned an unmounted disk into an empty
            // library, and the next scan would delete every song and its likes.
            logger.LogWarning("Music root {Root} does not exist; skipping the scan.", root);
            return new ScanResult(0, 0, 0, 0);
        }

        var audioPaths = DiscoverAudioPaths(root, cancellationToken);
        var indexedSongs = await database.Songs.ToListAsync(cancellationToken);
        return await ScanPathsAsync(root, audioPaths, indexedSongs, cancellationToken);
    }

    public bool HasMusicRoot() => Directory.Exists(GetMusicRoot());

    public async Task<ScanResult> ScanIfCountChangedAsync(
        CancellationToken cancellationToken = default)
    {
        var root = GetMusicRoot();
        if (!Directory.Exists(root))
        {
            logger.LogWarning("Music root {Root} does not exist; skipping the scan.", root);
            return new ScanResult(0, 0, 0, 0);
        }

        var audioPaths = DiscoverAudioPaths(root, cancellationToken);
        var indexedSongs = await database.Songs.ToListAsync(cancellationToken);
        var indexedPathSet = indexedSongs
            .Select(song => song.FilePath)
            .ToHashSet(StringComparer.Ordinal);

        if (!audioPaths.Any(path => !indexedPathSet.Contains(path)))
        {
            var removedCount = await RemoveStaleSongsAsync(
                indexedSongs,
                audioPaths.ToHashSet(StringComparer.Ordinal),
                cancellationToken);
            if (removedCount > 0)
            {
                await database.SaveChangesAsync(cancellationToken);
            }

            return new ScanResult(audioPaths.Count, 0, 0, removedCount);
        }

        // The routine count check only needs metadata for files that are new or
        // changed on disk; re-reading tags for the whole library held the
        // library gate long enough to block saves and deletes.
        return await ScanPathsAsync(
            root,
            audioPaths,
            indexedSongs,
            cancellationToken,
            rereadMetadata: false);
    }

    private string GetMusicRoot()
    {
        var configuredRoot = configuration["Music:Root"] ?? "music";
        // Do not create it: a missing mount point must look missing, not empty.
        return Path.GetFullPath(configuredRoot, environment.ContentRootPath);
    }

    private static List<string> DiscoverAudioPaths(
        string root,
        CancellationToken cancellationToken)
    {
        var audioPaths = new List<string>();
        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var path in Directory.EnumerateFiles(root, "*", enumerationOptions))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SupportedExtensions.Contains(Path.GetExtension(path)))
            {
                audioPaths.Add(Path.GetFullPath(path));
            }
        }

        return audioPaths;
    }

    private async Task<ScanResult> ScanPathsAsync(
        string root,
        IReadOnlyCollection<string> audioPaths,
        IReadOnlyCollection<Song> indexedSongs,
        CancellationToken cancellationToken,
        bool rereadMetadata = true)
    {
        var discoveredCount = audioPaths.Count;
        var addedCount = 0;
        var updatedCount = 0;
        var songsByPath = indexedSongs.ToDictionary(
            song => song.FilePath,
            StringComparer.Ordinal);
        // A moved library folder changes every path. If a stale row's file name
        // appears exactly once under the new root, adopt that file instead of
        // deleting the row (which would cascade into likes and playlists).
        var currentPaths = audioPaths.ToHashSet(StringComparer.Ordinal);
        var staleByName = indexedSongs
            .Where(song => !currentPaths.Contains(song.FilePath))
            .GroupBy(song => Path.GetFileName(song.FilePath), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Key.Length > 0 && group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);

        foreach (var fullPath in audioPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(fullPath);
            var file = new FileInfo(fullPath);
            if (!songsByPath.TryGetValue(fullPath, out var song))
            {
                if (staleByName.Remove(Path.GetFileName(fullPath), out var moved))
                {
                    moved.FilePath = fullPath;
                    song = moved;
                    songsByPath.Add(fullPath, song);
                    updatedCount++;
                }
                else
                {
                    song = new Song
                    {
                        Id = Guid.NewGuid(),
                        FilePath = fullPath,
                        IndexedAt = DateTimeOffset.UtcNow
                    };
                    database.Songs.Add(song);
                    songsByPath.Add(fullPath, song);
                    addedCount++;
                }
            }
            else
            {
                if (!rereadMetadata && !FileChangedSinceIndexed(song, file))
                {
                    continue;
                }

                updatedCount++;
            }

            var fileName = Path.GetFileNameWithoutExtension(fullPath);
            var separator = fileName.IndexOf(" - ", StringComparison.Ordinal);
            var parsedArtist = separator > 0 ? fileName[..separator].Trim() : string.Empty;
            var parsedTitle = separator > 0
                ? fileName[(separator + 3)..].Trim()
                : string.Empty;
            var artist = parsedArtist.Length > 0 && parsedTitle.Length > 0
                ? parsedArtist
                : null;
            var title = artist is null ? fileName : parsedTitle;
            var directory = Path.GetDirectoryName(fullPath)!;
            var relativeDirectory = Path.GetRelativePath(root, directory);
            // Files placed without album metadata are filed under this
            // neutral folder name; it must not become an album called that.
            var album = relativeDirectory == "."
                || string.Equals(Path.GetFileName(directory), "Unknown Album", StringComparison.OrdinalIgnoreCase)
                ? null
                : Path.GetFileName(directory);
            var metadata = ReadAudioMetadata(fullPath);

            if (!song.MetadataEdited)
            {
                // Files often keep the uploader's title ("Artist - \"Song\" (Official
                // Video)") and artist ("Lil Baby Official"); the file column should
                // show the song, not the upload's packaging.
                var resolvedArtist = SongTitle.CleanArtist(metadata.Artist ?? artist);
                var resolvedTitle = SongTitle.CleanTitle(metadata.Title ?? title, resolvedArtist);
                song.Title = Limit(resolvedTitle, 300);
                song.Artist = string.IsNullOrWhiteSpace(resolvedArtist)
                    ? null
                    : Limit(resolvedArtist, 300);
                if (song.AlbumFromTags)
                {
                    // Once Deezer filled in the real album, a rescan of a file
                    // whose tag still says "Drive" (the playlist name) or whose
                    // folder is "Unknown Album" must not undo it.
                    var resolvedAlbum = metadata.Album ?? album;
                    song.Album = resolvedAlbum is null ? null : Limit(resolvedAlbum, 300);
                }
                if (metadata.Genre is not null)
                {
                    song.Genre = Limit(metadata.Genre, 100);
                    song.GenreFromTags = true;
                }
                else if (song.GenreFromTags)
                {
                    // Only clear a genre that came from tags; one filled in by the
                    // Deezer lookup must survive a rescan of an untagged file.
                    song.Genre = null;
                }
                song.Year = metadata.Year;
                // Keep an origin already detected by the artist lookup; a tag or a
                // Romanian genre hint fills it when the lookup has not run yet.
                song.Country = metadata.Country
                    ?? song.Country
                    ?? OriginFamilies.CountryForGenre(song.Genre);
            }

            song.Format = extension.TrimStart('.').ToLowerInvariant();
            song.DurationSeconds = metadata.DurationSeconds;
            song.SizeBytes = file.Length;
            song.ModifiedAt = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
        }

        var removedCount = await RemoveStaleSongsAsync(
            indexedSongs,
            audioPaths.ToHashSet(StringComparer.Ordinal),
            cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        return new ScanResult(discoveredCount, addedCount, updatedCount, removedCount);
    }

    private async Task<int> RemoveStaleSongsAsync(
        IReadOnlyCollection<Song> indexedSongs,
        HashSet<string> currentPaths,
        CancellationToken cancellationToken)
    {
        if (currentPaths.Count == 0 && indexedSongs.Count > 0)
        {
            // An empty folder is almost always an unmounted disk or a changed
            // Music:Root, not an intentional delete of the whole library.
            logger.LogWarning(
                "The music folder is empty; refusing to remove {Count} indexed songs.",
                indexedSongs.Count);
            return 0;
        }

        var staleSongs = indexedSongs
            .Where(song => !currentPaths.Contains(song.FilePath))
            .ToArray();
        if (staleSongs.Length == 0)
        {
            return 0;
        }

        // A detached disk is often re-created empty with a stray upload or two, so
        // almost every indexed song looks missing. Refuse a near-total wipe instead
        // of deleting the library (and its likes and playlist entries).
        if (indexedSongs.Count >= 20
            && staleSongs.Length >= (int)Math.Ceiling(indexedSongs.Count * 0.98)
            && currentPaths.Count <= Math.Max(1, indexedSongs.Count / 100))
        {
            logger.LogWarning(
                "Refusing to remove {Stale} of {Indexed} songs: only {Present} files are present, which usually means the disk was unmounted.",
                staleSongs.Length,
                indexedSongs.Count,
                currentPaths.Count);
            return 0;
        }

        var staleSongIds = staleSongs.Select(song => song.Id).ToArray();
        var stalePlaylistEntries = await database.PlaylistSongs
            .Where(track => staleSongIds.Contains(track.SongId))
            .ToArrayAsync(cancellationToken);
        var staleLikes = await database.LikedSongs
            .Where(like => staleSongIds.Contains(like.SongId))
            .ToArrayAsync(cancellationToken);
        database.PlaylistSongs.RemoveRange(stalePlaylistEntries);
        database.LikedSongs.RemoveRange(staleLikes);
        database.Songs.RemoveRange(staleSongs);
        return staleSongs.Length;
    }

    private static bool FileChangedSinceIndexed(Song song, FileInfo file)
    {
        if (song.SizeBytes != file.Length || song.ModifiedAt == default)
        {
            return true;
        }

        // Database timestamps keep less precision than the filesystem, so a
        // sub-second rounding difference must not look like a changed file.
        return Math.Abs((file.LastWriteTimeUtc - song.ModifiedAt.UtcDateTime).TotalSeconds) >= 1;
    }

    private static string Limit(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private sealed record AudioMetadata(
        int? DurationSeconds,
        string? Title,
        string? Artist,
        string? Album,
        string? Genre,
        int? Year,
        string? Country);

    private AudioMetadata ReadAudioMetadata(string path)
    {
        try
        {
            using var audioFile = TagLib.File.Create(path);
            var duration = audioFile.Properties.Duration.TotalSeconds;
            var tag = audioFile.Tag;
            var year = tag?.Year is > 0 and <= 3000 ? (int?)tag.Year : null;
            return new AudioMetadata(
                double.IsFinite(duration) && duration > 0 && duration <= int.MaxValue
                    ? (int)Math.Ceiling(duration)
                    : null,
                CleanTagValue(tag?.Title),
                CleanTagValue(tag?.Performers?.FirstOrDefault())
                    ?? CleanTagValue(tag?.AlbumArtists?.FirstOrDefault()),
                CleanTagValue(tag?.Album),
                GenreTags.Pick(tag?.Genres),
                year,
                OriginFamilies.NormalizeCountry(tag?.MusicBrainzReleaseCountry));
        }
        catch (Exception exception) when (
            exception is TagLib.CorruptFileException
                or TagLib.UnsupportedFormatException
                or IOException
                or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not read audio metadata from {AudioFile}.", path);
            return new AudioMetadata(null, null, null, null, null, null, null);
        }
    }

    private static string? CleanTagValue(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
