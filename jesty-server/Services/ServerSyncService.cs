using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Pulls the library of another Jesty server. Playlists are never copied: only
/// the songs travel.
///
/// The admin stores a peer's URL and the key that peer issued; every request
/// carries that key in <c>X-Jesty-Sync-Key</c>. Songs the local library does not
/// have are copied over the same LAN/internet link, which is cheaper than fetching
/// them from outside again. A song whose title and artist already exist locally is
/// mapped to the local copy instead of being downloaded again.
/// </summary>
public sealed class ServerSyncService(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IHostEnvironment environment,
    ISyncDiskSpace diskSpace,
    ILogger<ServerSyncService> logger,
    AudioAnalysisService? analysis = null,
    GenreLookupService? genres = null)
{
    public const string KeyHeader = "X-Jesty-Sync-Key";

    // A peer is admin-configured, but a compromised or buggy one must not be able
    // to exhaust the disk or memory of the machine pulling from it.
    private const long MaxManifestBytes = 16 * 1024 * 1024;
    private const int MaxManifestSongs = 100_000;
    private const long MaxSongBytes = 2L * 1024 * 1024 * 1024;
    /// <summary>The sync refuses to start when the target volume has less than this left.</summary>
    private const long RequiredHeadroomBytes = 512L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedPlaylistCoverTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png",
        "image/jpeg",
        "image/webp",
        "image/gif"
    };

    public static string? NormalizePlaylistCoverContentType(string? contentType)
    {
        var normalized = contentType?.Trim().ToLowerInvariant();
        return normalized is not null
            && normalized.Length <= 64
            && AllowedPlaylistCoverTypes.Contains(normalized)
                ? normalized
                : null;
    }

    /// <summary>Extensions the scanner imports; a peer may only land these.</summary>
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".aac", ".flac", ".m4a", ".mp3", ".ogg", ".opus", ".wav"
    };
    private readonly object _gate = new();
    private Job? _current;
    private CancellationTokenSource? _cancellation;

    public SyncStatus? GetCurrent()
    {
        lock (_gate)
        {
            return _current?.Snapshot();
        }
    }

    public bool TryStart(Guid peerId, out SyncStatus? status, out string? error)
    {
        lock (_gate)
        {
            if (_current is { Running: true })
            {
                status = _current.Snapshot();
                error = "A sync is already running.";
                return false;
            }

            var job = new Job(peerId, DateTimeOffset.UtcNow);
            var cancellation = new CancellationTokenSource();
            _current = job;
            _cancellation = cancellation;
            status = job.Snapshot();
            error = null;
            _ = Task.Run(() => RunAsync(job, cancellation.Token));
            return true;
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _cancellation?.Cancel();
        }
    }

    /// <summary>
    /// Estimates what pulling a peer would cost without changing anything, so the
    /// panel can show the required space and refuse a sync that would not fit.
    /// </summary>
    public async Task<SyncPlan?> PlanAsync(
        Guid peerId,
        CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
        var peer = await database.ServerPeers
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == peerId, cancellationToken);
        if (peer is null)
        {
            return null;
        }

        using var client = httpClientFactory.CreateClient(nameof(ServerSyncService));
        client.Timeout = TimeSpan.FromMinutes(2);

        SyncMatch match;
        try
        {
            match = await LoadMatchAsync(database, peer, client, cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Could not read the manifest from {Peer}.", peer.BaseUrl);
            return new SyncPlan(
                peer.Id,
                peer.Name,
                0,
                0,
                0,
                false,
                0,
                0,
                "Could not reach the server, so no space estimate is available.");
        }

        var required = SumSizes(match.Pending);
        var withHeadroom = required + RequiredHeadroomBytes;
        var root = LibraryLocation.CurrentRoot(configuration, environment);
        var available = diskSpace.AvailableBytes(root);
        var canStart = withHeadroom <= available;
        return new SyncPlan(
            peer.Id,
            peer.Name,
            required,
            withHeadroom,
            available,
            canStart,
            match.Pending.Count,
            match.Duplicates.Count,
            canStart
                ? null
                : $"Not enough free space: this sync needs {FormatSize(withHeadroom)} but only {FormatSize(available)} is available.");
    }

    /// <summary>Removes a peer and everything learned from it.</summary>
    public static async Task<bool> RemovePeerAsync(
        MusicDbContext database,
        Guid peerId,
        CancellationToken cancellationToken)
    {
        var peer = await database.ServerPeers.SingleOrDefaultAsync(
            item => item.Id == peerId,
            cancellationToken);
        if (peer is null)
        {
            return false;
        }

        database.ServerPeers.Remove(peer);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Copies a shared playlist into the listener's own library. Tracks the peer
    /// did not send (or that have no local match) are left out, so the copy is
    /// always playable.
    /// </summary>
    public async Task<SharedPlaylistImportResult?> ImportSharedPlaylistAsync(
        Guid sharedPlaylistId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();

        var shared = await database.SharedPlaylists
            .AsNoTracking()
            .Include(playlist => playlist.Songs)
            .ThenInclude(track => track.PeerSong)
            .SingleOrDefaultAsync(playlist => playlist.Id == sharedPlaylistId, cancellationToken);
        if (shared is null)
        {
            return null;
        }

        var imported = await database.SharedPlaylistImports
            .SingleOrDefaultAsync(
                item => item.SharedPlaylistId == sharedPlaylistId && item.UserId == userId,
                cancellationToken);
        if (imported is not null)
        {
            var existing = await database.Playlists
                .SingleOrDefaultAsync(playlist => playlist.Id == imported.LocalPlaylistId, cancellationToken);
            if (existing is not null)
            {
                var coverType = NormalizePlaylistCoverContentType(shared.CoverContentType);
                if (existing.CoverData is null
                    && shared.CoverData is not null
                    && coverType is not null)
                {
                    existing.CoverContentType = coverType;
                    existing.CoverData = shared.CoverData;
                    await database.SaveChangesAsync(cancellationToken);
                }

                var count = await database.PlaylistSongs
                    .CountAsync(track => track.PlaylistId == existing.Id, cancellationToken);
                return new SharedPlaylistImportResult(existing.Id, existing.Name, count);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var name = shared.Name.Trim();
        if (name.Length == 0)
        {
            name = "Shared playlist";
        }

        var importedCoverType = NormalizePlaylistCoverContentType(shared.CoverContentType);
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name.Length > 100 ? name[..100] : name,
            CreatedAt = now,
            UpdatedAt = now,
            CoverContentType = importedCoverType,
            CoverData = importedCoverType is null ? null : shared.CoverData,
            IsPublic = true
        };
        database.Playlists.Add(playlist);

        var seen = new HashSet<Guid>();
        var position = 1;
        foreach (var track in shared.Songs.OrderBy(track => track.Position))
        {
            if (track.PeerSong?.LocalSongId is not { } songId || !seen.Add(songId))
            {
                continue;
            }

            database.PlaylistSongs.Add(new PlaylistSong
            {
                Id = Guid.NewGuid(),
                PlaylistId = playlist.Id,
                SongId = songId,
                Position = position++,
                AddedAt = now
            });
        }

        if (imported is null)
        {
            database.SharedPlaylistImports.Add(new SharedPlaylistImport
            {
                Id = Guid.NewGuid(),
                SharedPlaylistId = sharedPlaylistId,
                UserId = userId,
                LocalPlaylistId = playlist.Id,
                ImportedAt = now
            });
        }
        else
        {
            imported.LocalPlaylistId = playlist.Id;
            imported.ImportedAt = now;
        }

        // Adding it is the opposite of "not for me": drop the old dismissal so a
        // later re-sync does not skip it silently.
        var dismissal = await database.SharedPlaylistDismissals
            .SingleOrDefaultAsync(
                item => item.SharedPlaylistId == sharedPlaylistId && item.UserId == userId,
                cancellationToken);
        if (dismissal is not null)
        {
            database.SharedPlaylistDismissals.Remove(dismissal);
        }

        await database.SaveChangesAsync(cancellationToken);
        return new SharedPlaylistImportResult(playlist.Id, playlist.Name, position - 1);
    }

    private async Task<SyncMatch> LoadMatchAsync(
        MusicDbContext database,
        ServerPeer peer,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var manifest = await FetchManifestAsync(client, peer, cancellationToken);
        var songs = await database.Songs.ToListAsync(cancellationToken);
        // A fresh server has nothing to collide with, so the dedupe index is
        // skipped entirely and the copy is only limited by the disk.
        var duplicates = songs.Count == 0
            ? new DuplicateIndex(
                new Dictionary<string, List<Song>>(StringComparer.Ordinal),
                new Dictionary<string, List<Song>>(StringComparer.Ordinal))
            : BuildDuplicateIndex(songs);
        var mappings = await database.PeerSongs
            .Where(song => song.PeerId == peer.Id)
            .ToListAsync(cancellationToken);
        var mappingsByRemote = mappings.ToDictionary(song => song.RemoteSongId);

        var remoteSongs = manifest.Songs
            .Where(song => !string.IsNullOrWhiteSpace(song.Title))
            .ToList();
        var pending = new List<SyncManifestSong>();
        var duplicateMatches = new List<(SyncManifestSong Song, Song Match)>();
        foreach (var song in remoteSongs)
        {
            var mapped = mappingsByRemote.GetValueOrDefault(song.Id);
            // A row with a local link was pulled or matched before. If that local
            // song later disappeared the listener deleted it (or a rescan dropped
            // it), so a fresh sync must not resurrect it. Only unexpected rows
            // without a local link are retried below.
            if (mapped?.LocalSongId is not null)
            {
                continue;
            }

            if (FindDuplicate(duplicates, song) is { } match)
            {
                duplicateMatches.Add((song, match));
                continue;
            }

            pending.Add(song);
        }

        return new SyncMatch(manifest, remoteSongs.Count, pending, duplicateMatches, mappingsByRemote);
    }

    private static long SumSizes(IEnumerable<SyncManifestSong> songs)
    {
        long total = 0;
        foreach (var song in songs)
        {
            if (song.SizeBytes <= 0)
            {
                continue;
            }

            total = total > long.MaxValue - song.SizeBytes
                ? long.MaxValue
                : total + song.SizeBytes;
        }

        return total;
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value.ToString("0.#", CultureInfo.InvariantCulture)} {units[unit]}";
    }

    private sealed record SyncMatch(
        SyncManifest Manifest,
        int RemoteCount,
        List<SyncManifestSong> Pending,
        List<(SyncManifestSong Song, Song Match)> Duplicates,
        Dictionary<Guid, PeerSong> MappingsByRemote);

    private async Task RunAsync(Job job, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
        var scanner = scope.ServiceProvider.GetRequiredService<LocalMusicScanner>();
        var downloaded = new Dictionary<Guid, string>();
        Dictionary<Guid, PeerSong>? mappingsByRemote = null;
        try
        {
            var peer = await database.ServerPeers
                .SingleOrDefaultAsync(item => item.Id == job.PeerId, cancellationToken);
            if (peer is null)
            {
                Finish(job, "That server is no longer configured.");
                return;
            }

            lock (_gate)
            {
                job.PeerName = peer.Name;
            }

            using var client = httpClientFactory.CreateClient(nameof(ServerSyncService));
            client.Timeout = TimeSpan.FromMinutes(10);

            SyncMatch match;
            try
            {
                match = await LoadMatchAsync(database, peer, client, cancellationToken);
            }
            catch (Exception exception) when (
                exception is HttpRequestException or JsonException or TaskCanceledException)
            {
                logger.LogWarning(exception, "Could not read the manifest from {Peer}.", peer.BaseUrl);
                await RecordFailureAsync(database, peer, "Could not reach the server.", cancellationToken);
                Finish(job, "Could not reach the server.");
                return;
            }

            if (match.Manifest.ServerName is { Length: > 0 } serverName)
            {
                lock (_gate)
                {
                    job.PeerName = serverName;
                }
            }

            // Keep the duplicate mappings the old pass wrote, so shared playlists
            // still point at the local copy.
            mappingsByRemote = match.MappingsByRemote;
            foreach (var (song, local) in match.Duplicates)
            {
                var mapped = mappingsByRemote.TryGetValue(song.Id, out var existing)
                    ? existing
                    : AddMapping(database, mappingsByRemote, peer.Id, song);
                mapped.LocalSongId = local.Id;
            }

            lock (_gate)
            {
                job.Total = match.RemoteCount;
                job.Processed = match.RemoteCount - match.Pending.Count;
                // Everything not pending is already here: either pulled before or
                // matched to a local copy by title and artist.
                job.Skipped = match.RemoteCount - match.Pending.Count;
            }

            var root = LibraryLocation.CurrentRoot(configuration, environment);

            // Refuse to start when the target volume cannot hold the estimate.
            var required = SumSizes(match.Pending);
            var withHeadroom = required + RequiredHeadroomBytes;
            var available = diskSpace.AvailableBytes(root);
            if (withHeadroom > available)
            {
                await PersistMappingsAsync(database);
                Finish(
                    job,
                    $"Not enough free space: this sync needs {FormatSize(withHeadroom)} but only {FormatSize(available)} is available.");
                return;
            }
            foreach (var song in match.Pending)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (diskSpace.AvailableBytes(root) < RequiredHeadroomBytes)
                {
                    // Index the files already copied so the next pass recognises them
                    // instead of leaving orphaned audio files and downloading them
                    // again with a numeric suffix.
                    await TryIndexDownloadedAsync(database, scanner, downloaded, mappingsByRemote);
                    Finish(
                        job,
                        "The disk filled up before the sync finished. Free some space and try again.");
                    return;
                }

                lock (_gate)
                {
                    job.CurrentTitle = song.Title;
                }

                try
                {
                    var target = await DownloadAsync(client, peer, song, root, cancellationToken);
                    if (target is null)
                    {
                        lock (_gate)
                        {
                            job.Failed++;
                            job.Processed++;
                        }

                        continue;
                    }

                    var mapping = mappingsByRemote.TryGetValue(song.Id, out var existing)
                        ? existing
                        : AddMapping(database, mappingsByRemote, peer.Id, song);
                    downloaded[mapping.Id] = target;
                    lock (_gate)
                    {
                        job.Downloaded++;
                        job.Processed++;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(exception, "Could not save {Title} from {Peer}.", song.Title, peer.BaseUrl);
                    lock (_gate)
                    {
                        job.Failed++;
                        job.Processed++;
                    }
                }
            }

            await IndexDownloadedAsync(database, scanner, downloaded, mappingsByRemote, cancellationToken);

            await database.SaveChangesAsync(cancellationToken);

            peer.LastSyncAt = DateTimeOffset.UtcNow;
            peer.LastSyncError = null;
            await database.SaveChangesAsync(cancellationToken);

            Finish(
                job,
                job.Failed > 0
                    ? $"Copied {job.Downloaded} new tracks, kept {job.Skipped} already in the library, {job.Failed} could not be copied."
                    : $"Copied {job.Downloaded} new tracks, kept {job.Skipped} already in the library.");
        }
        catch (OperationCanceledException)
        {
            await TryIndexDownloadedAsync(database, scanner, downloaded, mappingsByRemote);
            Finish(job, "The sync was cancelled.");
        }
        catch (Exception exception)
        {
            await PersistMappingsAsync(database);
            logger.LogWarning(exception, "Sync with the peer failed.");
            Finish(job, "The sync failed. Check the server log for the reason.");
        }
    }

    /// <summary>
    /// Saves the mapping rows, indexes the copied files and links each mapping to
    /// its local song. Best-effort variant for the paths where the sync is stopping
    /// early (disk full or cancelled).
    /// </summary>
    private async Task TryIndexDownloadedAsync(
        MusicDbContext database,
        LocalMusicScanner scanner,
        Dictionary<Guid, string> downloaded,
        Dictionary<Guid, PeerSong>? mappingsByRemote)
    {
        if (downloaded.Count == 0 || mappingsByRemote is null)
        {
            await PersistMappingsAsync(database);
            return;
        }

        try
        {
            await IndexDownloadedAsync(
                database,
                scanner,
                downloaded,
                mappingsByRemote,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Could not index the files copied before the sync stopped.");
            await PersistMappingsAsync(database);
        }
    }

    private async Task IndexDownloadedAsync(
        MusicDbContext database,
        LocalMusicScanner scanner,
        Dictionary<Guid, string> downloaded,
        Dictionary<Guid, PeerSong> mappingsByRemote,
        CancellationToken cancellationToken)
    {
        if (downloaded.Count == 0)
        {
            return;
        }

        await database.SaveChangesAsync(CancellationToken.None);
        // Index the new files before anything points at their paths.
        ScanResult scanResult;
        await LibrarySync.Gate.WaitAsync(cancellationToken);
        try
        {
            scanResult = await scanner.ScanAsync(CancellationToken.None);
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
        // Synced tracks get the same audio features and metadata lookup as an upload.
        LibraryScanFollowUp.Request(scanResult, analysis, genres);

        var indexed = await database.Songs
            .AsNoTracking()
            .ToListAsync(CancellationToken.None);
        var byPath = indexed.ToDictionary(song => song.FilePath, StringComparer.Ordinal);
        foreach (var mapping in mappingsByRemote.Values)
        {
            if (downloaded.TryGetValue(mapping.Id, out var path)
                && byPath.TryGetValue(path, out var song))
            {
                mapping.LocalSongId = song.Id;
            }
        }

        await PersistMappingsAsync(database);
    }

    private async Task PersistMappingsAsync(MusicDbContext database)
    {
        try
        {
            await database.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not persist sync mappings after the sync stopped.");
        }
    }

    private async Task<SyncManifest> FetchManifestAsync(
        HttpClient client,
        ServerPeer peer,
        CancellationToken cancellationToken)
    {
        using var request = PeerRequest(HttpMethod.Get, PeerUri(peer, "api/sync/manifest"), peer);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized
            or System.Net.HttpStatusCode.Forbidden)
        {
            throw new HttpRequestException("The peer rejected the sync key.");
        }

        response.EnsureSuccessStatusCode();
        var bytes = await ReadBoundedAsync(response.Content, MaxManifestBytes, cancellationToken);
        var manifest = JsonSerializer.Deserialize<SyncManifest>(bytes, JsonOptions)
            ?? new SyncManifest(null, []);
        if (manifest.Songs.Count > MaxManifestSongs)
        {
            throw new InvalidOperationException("The peer sent too many songs.");
        }

        return manifest;
    }

    private static async Task<byte[]> ReadBoundedAsync(
        HttpContent content,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new InvalidOperationException("The peer sent a response that is too large.");
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException("The peer sent a response that is too large.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private async Task<string?> DownloadAsync(
        HttpClient client,
        ServerPeer peer,
        SyncManifestSong song,
        string root,
        CancellationToken cancellationToken)
    {
        using var request = PeerRequest(
            HttpMethod.Get,
            PeerUri(peer, $"api/sync/songs/{song.Id}/file"),
            peer);
        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogInformation(
                "The peer did not send {Title} ({Status}).",
                song.Title,
                (int)response.StatusCode);
            return null;
        }

        if (response.Content.Headers.ContentLength is { } announced
            && announced > MaxSongBytes)
        {
            logger.LogInformation("The peer announced an invalid size for {Title}.", song.Title);
            return null;
        }

        var fileName = RemoteFileName(response, song);
        var folder = string.IsNullOrWhiteSpace(song.Album)
            || string.Equals(song.Album, "Unknown Album", StringComparison.OrdinalIgnoreCase)
            ? root
            : Path.Combine(root, SongFileOrganizer.SafeFolderName(song.Album));
        Directory.CreateDirectory(folder);

        var name = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);

        // Download into a private .part file and publish it only once the whole
        // body arrived. Cancelling or losing the connection then leaves no partial
        // track in the library folder for the scanner to import.
        var temporary = Path.Combine(folder, $".jesty-sync-{Guid.NewGuid():N}.part");
        try
        {
            await using (var output = new FileStream(
                temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                var chunk = new byte[81920];
                long total = 0;
                int read;
                while ((read = await stream.ReadAsync(chunk, 0, chunk.Length, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > MaxSongBytes)
                    {
                        throw new InvalidOperationException(
                            "The peer sent a file that is too large.");
                    }

                    await output.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
                }
            }
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }

        var header = new byte[12];
        var headerLength = 0;
        await using (var probe = File.OpenRead(temporary))
        {
            while (headerLength < header.Length)
            {
                var read = await probe.ReadAsync(
                    header.AsMemory(headerLength, header.Length - headerLength),
                    cancellationToken);
                if (read == 0)
                {
                    break;
                }

                headerLength += read;
            }
        }

        if (headerLength == 0
            || !MediaSignatures.AudioMatches(extension, header.AsSpan(0, headerLength)))
        {
            TryDelete(temporary);
            logger.LogInformation(
                "Ignored {Title} from {Peer}: the file does not look like {Format} audio.",
                song.Title,
                peer.BaseUrl,
                extension);
            return null;
        }

        for (var suffix = 0; suffix < 1_000; suffix++)
        {
            var candidateName = suffix == 0 ? fileName : $"{name} ({suffix}){extension}";
            var target = Path.Combine(folder, candidateName);
            if (File.Exists(target))
            {
                continue;
            }

            try
            {
                File.Move(temporary, target);
                // The scanner imports whatever the tags say; the peer's own metadata is
                // trusted enough that a file without usable tags should keep its name.
                return target;
            }
            catch (IOException) when (File.Exists(target))
            {
                // Another sync grabbed this name first; try the next suffix with
                // the file we already downloaded.
            }
        }

        TryDelete(temporary);
        return null;
    }

    private static string RemoteFileName(HttpResponseMessage response, SyncManifestSong song)
    {
        var fromHeader = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName;
        var name = fromHeader?.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(name))
        {
            name = Path.GetFileName(name.Replace('\\', '/'));
            // Trust a header name only when it ends in an audio extension, so a
            // peer cannot drop an arbitrary file into the library by naming it.
            if (!string.IsNullOrWhiteSpace(name) && AudioExtensions.Contains(Path.GetExtension(name)))
            {
                return name;
            }
        }

        var extension = string.IsNullOrWhiteSpace(song.Format)
            ? "audio"
            : song.Format.Trim().TrimStart('.').ToLowerInvariant();
        if (!AudioExtensions.Contains($".{extension}"))
        {
            extension = "audio";
        }

        var title = song.Title.Trim();
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            title = title.Replace(invalid, '-');
        }

        return $"{title}.{extension}";
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best effort: a leftover .part is ignored by the scanner.
        }
    }

    private static PeerSong AddMapping(
        MusicDbContext database,
        Dictionary<Guid, PeerSong> mappings,
        Guid peerId,
        SyncManifestSong song)
    {
        var mapping = new PeerSong
        {
            Id = Guid.NewGuid(),
            PeerId = peerId,
            RemoteSongId = song.Id,
            Title = song.Title.Length > 300 ? song.Title[..300] : song.Title,
            Artist = song.Artist is { Length: > 300 } artist ? artist[..300] : song.Artist,
            Album = song.Album is { Length: > 300 } album ? album[..300] : song.Album
        };
        database.PeerSongs.Add(mapping);
        mappings[song.Id] = mapping;
        return mapping;
    }

    private sealed record DuplicateIndex(
        Dictionary<string, List<Song>> ByName,
        Dictionary<string, List<Song>> ByAudio);

    private static DuplicateIndex BuildDuplicateIndex(IEnumerable<Song> songs)
    {
        var byName = new Dictionary<string, List<Song>>(StringComparer.Ordinal);
        var byAudio = new Dictionary<string, List<Song>>(StringComparer.Ordinal);
        foreach (var song in songs)
        {
            var key = DuplicateKey(song.Title, song.Artist);
            if (key.Length > 1)
            {
                AddCandidate(byName, key, song);
            }

            // The audio fingerprint survives a local title/artist edit, so a
            // re-tagged copy on another server is still recognised as the same track.
            if (song.SizeBytes > 0 && !string.IsNullOrWhiteSpace(song.Format))
            {
                AddCandidate(byAudio, AudioKey(song.SizeBytes, song.Format), song);
            }
        }

        return new DuplicateIndex(byName, byAudio);
    }

    private static void AddCandidate(Dictionary<string, List<Song>> index, string key, Song song)
    {
        if (!index.TryGetValue(key, out var candidates))
        {
            candidates = [];
            index[key] = candidates;
        }

        candidates.Add(song);
    }

    /// <summary>
    /// Same title and artist is not enough on its own: a live version, a remix or
    /// a radio edit can share both. Durations that differ by more than a few
    /// seconds are treated as different recordings; a missing duration on either
    /// side keeps the old, safer behaviour and counts as a duplicate.
    /// </summary>
    private static Song? FindDuplicate(DuplicateIndex index, SyncManifestSong remote)
    {
        if (index.ByName.TryGetValue(DuplicateKey(remote.Title, remote.Artist), out var candidates))
        {
            foreach (var candidate in candidates)
            {
                if (remote.DurationSeconds is not { } remoteDuration
                    || candidate.DurationSeconds is not { } localDuration)
                {
                    return candidate;
                }

                if (Math.Abs(remoteDuration - localDuration) <= DuplicateDurationSeconds)
                {
                    return candidate;
                }
            }

            return null;
        }

        if (remote.SizeBytes <= 0 || string.IsNullOrWhiteSpace(remote.Format))
        {
            return null;
        }

        if (!index.ByAudio.TryGetValue(AudioKey(remote.SizeBytes, remote.Format), out var audioCandidates))
        {
            return null;
        }

        foreach (var candidate in audioCandidates)
        {
            // Size and format alone can collide between different files; require
            // both durations so only the same recording matches after a rename.
            if (remote.DurationSeconds is not { } remoteDuration
                || candidate.DurationSeconds is not { } localDuration)
            {
                continue;
            }

            if (Math.Abs(remoteDuration - localDuration) <= DuplicateDurationSeconds)
            {
                return candidate;
            }
        }

        return null;
    }

    private const int DuplicateDurationSeconds = 4;

    private static string AudioKey(long sizeBytes, string? format) =>
        $"{sizeBytes}|{Normalize(format)}";

    private static string DuplicateKey(string title, string? artist) =>
        $"{Normalize(title)}|{Normalize(artist)}";

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        // "Ș" and "S" are the same song; the same text typed by different tags
        // must not create two keys.
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }

    private static Uri PeerUri(ServerPeer peer, string path) =>
        new(new Uri(peer.BaseUrl.TrimEnd('/') + "/"), path);

    private static HttpRequestMessage PeerRequest(HttpMethod method, Uri uri, ServerPeer peer)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Add(KeyHeader, peer.SyncKey);
        return request;
    }

    private static async Task RecordFailureAsync(
        MusicDbContext database,
        ServerPeer peer,
        string message,
        CancellationToken cancellationToken)
    {
        peer.LastSyncError = message;
        await database.SaveChangesAsync(cancellationToken);
    }

    private void Finish(Job job, string message)
    {
        lock (_gate)
        {
            job.Running = false;
            job.CurrentTitle = null;
            job.FinishedAt = DateTimeOffset.UtcNow;
            job.Message = message;
        }
    }

    private sealed class Job(Guid peerId, DateTimeOffset startedAt)
    {
        public Guid PeerId { get; } = peerId;
        public string PeerName { get; set; } = string.Empty;
        public bool Running { get; set; } = true;
        public int Total { get; set; }
        public int Processed { get; set; }
        public int Downloaded { get; set; }
        public int Skipped { get; set; }
        public int Failed { get; set; }
        public string? CurrentTitle { get; set; }
        public string? Message { get; set; }
        public DateTimeOffset StartedAt { get; } = startedAt;
        public DateTimeOffset? FinishedAt { get; set; }

        public SyncStatus Snapshot() => new(
            Running,
            PeerId,
            PeerName,
            Total,
            Processed,
            Downloaded,
            Skipped,
            CurrentTitle,
            Message,
            StartedAt,
            FinishedAt);
    }
}
