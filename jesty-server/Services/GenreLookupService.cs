using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Fills in a genre for songs that have none (or only a placeholder such as
/// "Music"). Deezer's public search needs no API key and returns the album's
/// genre, so a personal library becomes filterable without tagging every file by
/// hand. One background job at a time keeps the service polite.
/// </summary>
public sealed class GenreLookupService(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    SongFileOrganizer organizer,
    ILogger<GenreLookupService> logger,
    ArtistOriginLookupService? origins = null)
{
    private const string HttpClientName = "deezer";
    private static readonly TimeSpan FinishedDisplayWindow = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CoverMissLifetime = TimeSpan.FromHours(6);
    private const int MatchLimit = 40;
    /// <summary>Recent tracks may still be climbing Deezer's chart, so their rank is refreshed.</summary>
    private const int PopularityRefreshWindowDays = 180;

    private readonly object _gate = new();
    private readonly ConcurrentDictionary<Guid, Lazy<Task<string?>>> coverLookups = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> coverMisses = new();
    private Job? _current;
    private bool _pending;

    public GenreLookupStatus? GetCurrent()
    {
        lock (_gate)
        {
            if (_current is null)
            {
                return null;
            }

            var snapshot = _current.Snapshot();
            if (!snapshot.Running
                && snapshot.FinishedAt is { } finishedAt
                && DateTimeOffset.UtcNow - finishedAt > FinishedDisplayWindow)
            {
                _current = null;
                return null;
            }

            return snapshot;
        }
    }

    public bool TryStart(out GenreLookupStatus? status, out string? error)
    {
        lock (_gate)
        {
            if (_current is { Running: true })
            {
                status = _current.Snapshot();
                error = "A genre lookup is already running.";
                return false;
            }

            _pending = false;
            var job = new Job(DateTimeOffset.UtcNow);
            _current = job;
            status = job.Snapshot();
            error = null;
            _ = Task.Run(() => RunAsync(job));
            return true;
        }
    }

    /// <summary>
    /// Runs the lookup after an import. Like the analyser, a request that arrives
    /// while a run is busy starts one more run when it finishes.
    /// </summary>
    public void RequestRun()
    {
        lock (_gate)
        {
            if (_current is { Running: true })
            {
                _pending = true;
                return;
            }

            _pending = false;
            var job = new Job(DateTimeOffset.UtcNow);
            _current = job;
            _ = Task.Run(() => RunAsync(job));
        }
    }

    private async Task RunAsync(Job job)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
            var allSongs = await database.Songs.ToListAsync();

            var client = httpClientFactory.CreateClient(HttpClientName);
            var delay = TimeSpan.FromMilliseconds(Math.Clamp(
                configuration.GetValue("Genres:DelayMilliseconds", 250),
                0,
                5_000));
            // Songs Deezer already answered for (a match or a miss) are not asked
            // about again until this window passes. Without it every import
            // re-queried the same songs that Deezer cannot find.
            var retryDays = configuration.GetValue("Genres:RetryDays", 30);
            var lookupCutoff = retryDays > 0
                ? DateTimeOffset.UtcNow.AddDays(-retryDays)
                : (DateTimeOffset?)null;

            // Deezer localises its genre names to the server's country. The
            // canonical English list keeps the Home filter readable; the second
            // map translates names stored by older runs.
            var (englishNames, localizedToEnglish) = await LoadGenreNamesAsync(client, delay);
            var renamed = 0;
            foreach (var song in allSongs)
            {
                if (song.GenreFromTags || string.IsNullOrWhiteSpace(song.Genre))
                {
                    continue;
                }

                var trimmed = song.Genre.Trim();
                if (localizedToEnglish.TryGetValue(trimmed, out var english)
                    && !string.Equals(trimmed, english, StringComparison.Ordinal))
                {
                    song.Genre = english.Length > 100 ? english[..100] : english;
                    song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                    renamed++;
                }
            }

            var playlistNames = await LoadPlaylistNamesAsync(database);
            // Songs with a stored cover never need the Deezer artwork again. The
            // rest are checked against the file's own picture, so a purchased track
            // whose album and genre already come from its tags still gets a cover.
            var storedCoverIds = (await database.SongCovers
                .Select(cover => cover.SongId)
                .ToListAsync())
                .ToHashSet();
            var candidates = new List<Candidate>();
            foreach (var song in allSongs)
            {
                if (string.IsNullOrWhiteSpace(song.Title) && string.IsNullOrWhiteSpace(song.Artist))
                {
                    continue;
                }

                var genreMissing = string.IsNullOrWhiteSpace(song.Genre)
                    || GenreTags.IsPlaceholder(song.Genre);
                // A playlist name is never an album: older libraries wrote it into
                // the album column when the track carried no album metadata. A
                // song edited by hand keeps whatever the user typed.
                var albumSuspect = !song.MetadataEdited
                    && (string.IsNullOrWhiteSpace(song.Album)
                        || GenreTags.IsPlaceholder(song.Album)
                        || IsPlaylistAlbum(song, playlistNames));
                var lookupDue = song.MetadataLookupAt is null
                    || (lookupCutoff is { } cutoff && song.MetadataLookupAt < cutoff);
                // Deezer's rank rides along with the same search, so existing
                // libraries get a one-time popularity backfill without an extra
                // request once their metadata has already been resolved.
                var popularityStale = song.PopularityLookupAt is null
                    || (lookupCutoff is { } popularityCutoff
                        && song.PopularityLookupAt < popularityCutoff);
                // A song with no rank is retried forever; a known rank is only
                // refreshed while the track is recent, so future hits can climb.
                var popularityDue = song.ExternalPopularity is null
                    ? popularityStale
                    : popularityStale
                        && song.IndexedAt >= DateTimeOffset.UtcNow.AddDays(-PopularityRefreshWindowDays);
                // Opening every file is the expensive part, so it only happens when
                // Deezer was not asked recently about this song.
                var coverMissing = lookupDue
                    && !storedCoverIds.Contains(song.Id)
                    && !HasEmbeddedArt(song.FilePath);
                if (((genreMissing || albumSuspect || coverMissing) && lookupDue)
                    || popularityDue)
                {
                    candidates.Add(new Candidate(
                        song,
                        genreMissing,
                        albumSuspect,
                        coverMissing,
                        popularityDue));
                    continue;
                }

                // Upload-packaged titles keep the artist prefix and markers, and
                // uploader names leak an "Official" suffix into the artist. Both
                // are fixed locally, without asking Deezer.
                if (!song.MetadataEdited && NeedsTitleCleanup(song))
                {
                    candidates.Add(new Candidate(
                        song,
                        GenreMissing: false,
                        AlbumSuspect: false,
                        CoverMissing: false));
                }
            }

            candidates = candidates
                .OrderBy(candidate => candidate.Song.Title, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var genreCandidates = candidates.Count(candidate => candidate.GenreMissing);
            var originGroups = new List<(string Artist, List<Song> Songs)>();
            if (origins is not null)
            {
                foreach (var group in allSongs
                    .Where(song => !string.IsNullOrWhiteSpace(song.Artist))
                    .GroupBy(
                        song => SongTitle.CleanArtist(song.Artist).Trim().ToLowerInvariant(),
                        StringComparer.Ordinal))
                {
                    if (group.Key.Length == 0
                        || group.All(song => !string.IsNullOrWhiteSpace(song.Country)))
                    {
                        continue;
                    }

                    originGroups.Add((
                        SongTitle.CleanArtist(group.First().Artist),
                        group.ToList()));
                }
            }

            lock (_gate)
            {
                job.Total = candidates.Count + originGroups.Count;
            }

            var tagged = 0;
            var albums = 0;
            var covers = 0;
            var tidied = 0;
            var moved = 0;
            var cleared = 0;
            var originsTagged = 0;
            var unsaved = renamed;
            var processed = 0;
            var unreachable = 0;
            var coverCache = new Dictionary<string, StoredCover?>(StringComparer.Ordinal);

            foreach (var candidate in candidates)
            {
                var song = candidate.Song;
                var originalTitle = song.Title;
                // A song that only lacks artwork or popularity keeps the title and
                // artist it came with; the local tidy-up is for upload-packaged titles.
                var lookupOnly = (candidate.CoverMissing || candidate.PopularityMissing)
                    && !candidate.GenreMissing
                    && !candidate.AlbumSuspect;
                var artist = SongTitle.CleanArtist(song.Artist);
                var title = SongTitle.CleanTitle(song.Title, artist);
                var titleChanged = false;
                if (!lookupOnly && (!string.Equals(title, song.Title, StringComparison.Ordinal)
                    || !string.Equals(artist, song.Artist ?? string.Empty, StringComparison.Ordinal)))
                {
                    song.Title = title.Length > 300 ? title[..300] : title;
                    song.Artist = artist.Length == 0
                        ? null
                        : artist.Length > 300 ? artist[..300] : artist;
                    song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                    titleChanged = true;
                    tidied++;
                    unsaved++;
                }

                var genreFound = false;
                var albumFound = false;
                var coverFound = false;
                var songMoved = false;
                processed++;
                if (candidate.GenreMissing
                    || candidate.AlbumSuspect
                    || candidate.CoverMissing
                    || candidate.PopularityMissing)
                {
                    var (genre, albumTitle, coverUrl, match, networkFailed) = await LookupAsync(
                        client,
                        song,
                        delay,
                        englishNames);
                    if (!networkFailed)
                    {
                        // A completed answer (found or not) is remembered, so the
                        // next import does not ask about this song again.
                        var lookedUpAt = DateTimeOffset.UtcNow;
                        song.MetadataLookupAt = lookedUpAt;
                        song.PopularityLookupAt = lookedUpAt;
                        unsaved++;
                    }

                    if (match?.Popularity is { } popularity
                        && popularity > 0
                        && song.ExternalPopularity != popularity)
                    {
                        song.ExternalPopularity = popularity;
                        song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                        unsaved++;
                    }
                    unreachable = networkFailed ? unreachable + 1 : 0;
                    if (unreachable >= 5)
                    {
                        throw new InvalidOperationException(
                            "Deezer could not be reached. Check the server's internet connection and try again.");
                    }

                    if (match is { FromTitlePrefix: true }
                        && (candidate.AlbumSuspect || candidate.GenreMissing)
                        && AdoptFoundMetadata(song, match))
                    {
                        titleChanged = true;
                        tidied++;
                        unsaved++;
                    }
                    if (candidate.GenreMissing && genre is not null)
                    {
                        song.Genre = genre.Length > 100 ? genre[..100] : genre;
                        song.GenreFromTags = false;
                        song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                        genreFound = true;
                        tagged++;
                        unsaved++;
                    }

                    if (candidate.AlbumSuspect && !string.IsNullOrWhiteSpace(albumTitle))
                    {
                        song.Album = albumTitle.Length > 300 ? albumTitle[..300] : albumTitle;
                        song.AlbumFromTags = false;
                        song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                        albumFound = true;
                        albums++;
                        unsaved++;

                        // A playlist folder ("Drive") or "Unknown Album" hides the
                        // real album on disk; the file follows the library.
                        if (await MoveIntoAlbumFolderAsync(database, song, playlistNames))
                        {
                            songMoved = true;
                            moved++;
                            // The move helper persisted every pending change with it.
                            unsaved = 0;
                        }
                    }
                    else if (candidate.AlbumSuspect
                        && IsPlaylistAlbum(song, playlistNames)
                        && !string.IsNullOrWhiteSpace(song.Album))
                    {
                        // Nothing matched, but the playlist name was never an album;
                        // leaving it there is worse than leaving the album empty.
                        song.Album = null;
                        song.AlbumFromTags = false;
                        song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                        cleared++;
                        unsaved++;
                    }

                    if ((candidate.AlbumSuspect || candidate.CoverMissing)
                        && !string.IsNullOrWhiteSpace(coverUrl))
                    {
                        if (!coverCache.TryGetValue(coverUrl, out var stored))
                        {
                            stored = await DownloadCoverAsync(client, coverUrl, delay);
                            coverCache[coverUrl] = stored;
                        }

                        if (stored is not null)
                        {
                            var existingCover = await database.SongCovers.FindAsync(song.Id);
                            if (existingCover is null)
                            {
                                database.SongCovers.Add(new SongCover
                                {
                                    SongId = song.Id,
                                    ContentType = stored.ContentType,
                                    Data = stored.Data,
                                    UpdatedAt = DateTimeOffset.UtcNow
                                });
                            }
                            else
                            {
                                existingCover.ContentType = stored.ContentType;
                                existingCover.Data = stored.Data;
                                existingCover.UpdatedAt = DateTimeOffset.UtcNow;
                            }

                            var sourceUrl = NormalizeDeezerCoverUrl(coverUrl);
                            if (sourceUrl is not null
                                && !string.Equals(song.CoverSourceUrl, sourceUrl, StringComparison.Ordinal))
                            {
                                song.CoverSourceUrl = sourceUrl;
                            }

                            song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                            covers++;
                            coverFound = true;
                            unsaved++;
                        }
                    }
                }

                if (titleChanged || genreFound || albumFound || coverFound || songMoved)
                {
                    lock (_gate)
                    {
                        // Only the latest results are worth showing; a long run
                        // would otherwise keep hundreds of rows in memory.
                        if (job.Matches.Count >= MatchLimit)
                        {
                            job.Matches.RemoveAt(0);
                        }

                        job.Matches.Add(new GenreMatch(
                            song.Id,
                            song.Title,
                            song.Artist,
                            albumFound ? song.Album : null,
                            genreFound ? song.Genre : null,
                            coverFound,
                            songMoved,
                            titleChanged ? originalTitle : null));
                    }
                }

                lock (_gate)
                {
                    job.Processed = processed;
                    job.Tagged = tagged;
                }

                // Save in batches so a restart keeps most of the work.
                if (unsaved >= 10)
                {
                    await SaveChangesUnderGateAsync(database);
                    unsaved = 0;
                }
            }

            // Albums filled by an earlier run never pass through the lookup again,
            // so their files would stay in the old playlist folder. Once the work
            // is done, every looked-up album gets the disk layout the imports use.
            foreach (var song in allSongs)
            {
                if (song.MetadataEdited
                    || song.AlbumFromTags
                    || string.IsNullOrWhiteSpace(song.Album)
                    || GenreTags.IsPlaceholder(song.Album)
                    || IsPlaylistAlbum(song, playlistNames))
                {
                    continue;
                }

                if (await MoveIntoAlbumFolderAsync(database, song, playlistNames, anyFolder: true))
                {
                    moved++;
                    unsaved = 0;
                }
            }

            if (origins is not null)
            {
                foreach (var (artist, songs) in originGroups)
                {
                    var known = songs
                        .Select(song => OriginFamilies.NormalizeCountry(song.Country)
                            ?? OriginFamilies.CountryForGenre(song.Genre))
                        .FirstOrDefault(country => country is not null);
                    var country = known
                        ?? await origins.LookupCountryAsync(artist);
                    if (country is not null)
                    {
                        foreach (var song in songs.Where(song => string.IsNullOrWhiteSpace(song.Country)))
                        {
                            song.Country = country;
                            song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                            originsTagged++;
                            unsaved++;
                        }
                    }

                    processed++;
                    lock (_gate)
                    {
                        job.Processed = processed;
                    }

                    if (unsaved >= 10)
                    {
                        await SaveChangesUnderGateAsync(database);
                        unsaved = 0;
                    }
                }
            }

            if (unsaved > 0)
            {
                await SaveChangesUnderGateAsync(database);
            }

            SetFinished(
                job,
                message: BuildMessage(
                    tagged,
                    genreCandidates,
                    renamed,
                    albums,
                    covers,
                    tidied,
                    moved,
                    cleared,
                    originsTagged));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Genre lookup failed.");
            SetFinished(job, message: exception.Message);
        }
        finally
        {
            Job? next;
            lock (_gate)
            {
                next = _pending ? new Job(DateTimeOffset.UtcNow) : null;
                _pending = false;
                if (next is not null)
                {
                    _current = next;
                }
            }

            if (next is not null)
            {
                _ = Task.Run(() => RunAsync(next));
            }
        }
    }

    /// <summary>
    /// File moves and database writes share the library gate with scans, imports
    /// and deletes, but each lookup waits on Deezer for seconds. Holding the gate
    /// for the whole job starved every other operation (and clients waited on
    /// their opening scan until the lookup finished), so it is taken only around
    /// the short write sections.
    /// </summary>
    private static async Task SaveChangesUnderGateAsync(MusicDbContext database)
    {
        await LibrarySync.Gate.WaitAsync();
        try
        {
            await SaveChangesAsync(database);
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
    }

    private async Task<bool> MoveIntoAlbumFolderAsync(
        MusicDbContext database,
        Song song,
        Dictionary<Guid, HashSet<string>> playlistNames,
        bool anyFolder = false)
    {
        if (string.IsNullOrWhiteSpace(song.Album))
        {
            return false;
        }

        var songPlaylists = playlistNames.TryGetValue(song.Id, out var foundPlaylists)
            ? foundPlaylists
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await LibrarySync.Gate.WaitAsync();
        try
        {
            // A delete, a manual edit or a scan may have changed the row while the
            // lookup was waiting on the network. Do not move a file for a song
            // that is gone or that the user has edited in the meantime.
            var tracked = database.ChangeTracker.Entries<Song>()
                .FirstOrDefault(entry => entry.Entity.Id == song.Id);
            var originalPath = tracked is null || tracked.State == EntityState.Detached
                ? song.FilePath
                : tracked.Property(item => item.FilePath).OriginalValue;
            var current = await database.Songs
                .AsNoTracking()
                .Where(item => item.Id == song.Id)
                .Select(item => new { item.MetadataEdited, item.FilePath })
                .SingleOrDefaultAsync();
            if (current is null)
            {
                DetachPendingSongChanges(database, song.Id);
                return false;
            }

            if (current.MetadataEdited
                || !string.Equals(current.FilePath, originalPath, StringComparison.Ordinal))
            {
                DetachPendingSongChanges(database, song.Id);
                return false;
            }

            var moveSource = song.FilePath;
            if (!organizer.MoveIntoAlbumFolder(song, song.Album, songPlaylists, anyFolder))
            {
                return false;
            }

            try
            {
                // Persist the new path immediately; if the write fails, put the
                // file back so the database and the disk never disagree.
                await SaveChangesAsync(database);
                return true;
            }
            catch
            {
                organizer.MoveBack(song, moveSource);
                throw;
            }
        }
        finally
        {
            LibrarySync.Gate.Release();
        }
    }

    private static async Task SaveChangesAsync(MusicDbContext database)
    {
        // A song (or its cover row) can be deleted or edited by the user while
        // this job waits on the network. Drop those stale tracked changes
        // instead of failing the run or overwriting the user's edit.
        var referencedIds = database.ChangeTracker.Entries<Song>()
            .Where(entry => entry.State is EntityState.Modified or EntityState.Added)
            .Select(entry => entry.Entity.Id)
            .Concat(database.ChangeTracker.Entries<SongCover>()
                .Where(entry => entry.State is EntityState.Modified or EntityState.Added)
                .Select(entry => entry.Entity.SongId))
            .Distinct()
            .ToList();
        if (referencedIds.Count > 0)
        {
            var currentRows = await database.Songs
                .AsNoTracking()
                .Where(song => referencedIds.Contains(song.Id))
                .Select(song => new { song.Id, song.MetadataEdited, song.FilePath })
                .ToListAsync();
            var existingIds = currentRows.Select(row => row.Id).ToHashSet();
            var discardIds = referencedIds
                .Where(id => !existingIds.Contains(id))
                .ToHashSet();
            foreach (var row in currentRows)
            {
                var tracked = database.ChangeTracker.Entries<Song>()
                    .FirstOrDefault(entry => entry.Entity.Id == row.Id);
                if (tracked is null || tracked.State == EntityState.Detached)
                {
                    continue;
                }

                var originalEdited = tracked.Property(item => item.MetadataEdited).OriginalValue;
                var originalPath = tracked.Property(item => item.FilePath).OriginalValue;
                var editedDuringRun = row.MetadataEdited && !originalEdited;
                var pathChangedOutside = !string.Equals(
                    row.FilePath,
                    originalPath,
                    StringComparison.Ordinal);
                if (editedDuringRun || pathChangedOutside)
                {
                    discardIds.Add(row.Id);
                }
            }

            foreach (var songId in discardIds)
            {
                DetachPendingSongChanges(database, songId);
            }
        }

        await database.SaveChangesAsync();
    }

    private static void DetachPendingSongChanges(MusicDbContext database, Guid songId)
    {
        foreach (var entry in database.ChangeTracker.Entries<Song>()
            .Where(entry => entry.State is EntityState.Modified or EntityState.Added
                && entry.Entity.Id == songId)
            .ToList())
        {
            entry.State = EntityState.Detached;
        }

        foreach (var entry in database.ChangeTracker.Entries<SongCover>()
            .Where(entry => entry.State is EntityState.Modified or EntityState.Added
                && entry.Entity.SongId == songId)
            .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private async Task<(string? Genre, string? AlbumTitle, string? CoverUrl, DeezerMatch? Match, bool NetworkFailed)> LookupAsync(
        HttpClient client,
        Song song,
        TimeSpan delay,
        IReadOnlyDictionary<long, string> englishNames)
    {
        try
        {
            foreach (var query in BuildQueries(song))
            {
                var match = await FindAlbumIdAsync(client, query, song, delay);
                if (match is null)
                {
                    continue;
                }

                var details = await ReadAlbumAsync(client, match.AlbumId, delay, englishNames);
                if (details is { } album)
                {
                    return (album.Genre, album.Title, album.CoverUrl, match, false);
                }
            }

            return (null, null, null, null, false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogInformation(
                exception,
                "Deezer lookup failed for {Artist} - {Title}.",
                song.Artist,
                song.Title);
            return (null, null, null, null, true);
        }
        catch (JsonException exception)
        {
            logger.LogInformation(
                exception,
                "Deezer returned an unreadable answer for {Artist} - {Title}.",
                song.Artist,
                song.Title);
            return (null, null, null, null, false);
        }
    }

    /// <summary>
    /// Resolves a public https album-cover URL for a song (used by Discord Rich
    /// Presence, whose media proxy cannot reach a private server). Returns null
    /// when Deezer has no match and remembers misses briefly so replays do not
    /// hammer the API.
    /// </summary>
    public Task<string?> ResolveCoverUrlAsync(Guid songId, CancellationToken cancellationToken)
    {
        var lazy = coverLookups.GetOrAdd(
            songId,
            id => new Lazy<Task<string?>>(() => ResolveCoverUrlCoreAsync(id)));
        var task = lazy.Value;
        _ = task.ContinueWith(
            completed =>
            {
                if (coverLookups.TryGetValue(songId, out var current)
                    && ReferenceEquals(current, lazy))
                {
                    coverLookups.TryRemove(songId, out var removed);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return task.WaitAsync(cancellationToken);
    }

    private async Task<string?> ResolveCoverUrlCoreAsync(Guid songId)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
            var song = await database.Songs
                .AsNoTracking()
                .SingleOrDefaultAsync(item => item.Id == songId);
            if (song is null)
            {
                return null;
            }

            if (NormalizeDeezerCoverUrl(song.CoverSourceUrl) is { } known)
            {
                return known;
            }

            if (coverMisses.TryGetValue(songId, out var missedAt)
                && DateTimeOffset.UtcNow - missedAt < CoverMissLifetime)
            {
                return null;
            }

            var client = httpClientFactory.CreateClient(HttpClientName);
            var delay = TimeSpan.FromMilliseconds(Math.Clamp(
                configuration.GetValue("Genres:DelayMilliseconds", 250),
                0,
                5_000));
            var (coverUrl, networkFailed) = await LookupCoverUrlAsync(client, song, delay);
            if (coverUrl is null)
            {
                if (!networkFailed)
                {
                    coverMisses[songId] = DateTimeOffset.UtcNow;
                }

                return null;
            }

            coverMisses.TryRemove(songId, out _);
            try
            {
                await LibrarySync.Gate.WaitAsync();
                try
                {
                    using var writeScope = scopeFactory.CreateScope();
                    var writeDatabase = writeScope.ServiceProvider.GetRequiredService<MusicDbContext>();
                    var storedSong = await writeDatabase.Songs
                        .SingleOrDefaultAsync(item => item.Id == songId);
                    if (storedSong is not null
                        && string.IsNullOrWhiteSpace(storedSong.CoverSourceUrl))
                    {
                        storedSong.CoverSourceUrl = coverUrl;
                        storedSong.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                        await writeDatabase.SaveChangesAsync();
                    }
                }
                finally
                {
                    LibrarySync.Gate.Release();
                }
            }
            catch (Exception exception)
            {
                logger.LogInformation(
                    exception,
                    "Could not remember the cover URL for song {SongId}.",
                    songId);
            }

            return coverUrl;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogInformation(
                exception,
                "Could not resolve the cover URL for song {SongId}.",
                songId);
            return null;
        }
    }

    private async Task<(string? CoverUrl, bool NetworkFailed)> LookupCoverUrlAsync(
        HttpClient client,
        Song song,
        TimeSpan delay)
    {
        try
        {
            foreach (var query in BuildQueries(song))
            {
                var match = await FindAlbumIdAsync(client, query, song, delay);
                if (match is null)
                {
                    continue;
                }

                var album = await GetJsonAsync<DeezerAlbum>(client, $"/album/{match.AlbumId}");
                await Task.Delay(delay);
                var cover = NormalizeDeezerCoverUrl(album?.CoverXl)
                    ?? NormalizeDeezerCoverUrl(album?.CoverBig);
                if (cover is not null)
                {
                    return (cover, false);
                }
            }

            return (null, false);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogInformation(
                exception,
                "Deezer cover lookup failed for {Artist} - {Title}.",
                song.Artist,
                song.Title);
            return (null, true);
        }
        catch (JsonException exception)
        {
            logger.LogInformation(
                exception,
                "Deezer returned an unreadable cover answer for {Artist} - {Title}.",
                song.Artist,
                song.Title);
            return (null, false);
        }
    }

    private static string? NormalizeDeezerCoverUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim();
        if (trimmed.Length > 500
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme is not "https"
            || !IsDeezerImageHost(uri))
        {
            return null;
        }

        return trimmed;
    }

    private static IEnumerable<string> BuildQueries(Song song)
    {
        var artist = song.Artist?.Trim();
        var titles = SongTitle.Candidates(song.Title, artist);
        var cleaned = titles.Count > 1 ? titles[^1] : titles.FirstOrDefault();
        var raw = titles.FirstOrDefault();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(cleaned))
        {
            var query = $"{artist} {cleaned}";
            if (seen.Add(query))
            {
                yield return query;
            }
        }

        // The raw title usually repeats the artist; searching it alone still
        // helps when the cleaned one is empty or differs too much.
        if (!string.IsNullOrWhiteSpace(raw)
            && !string.Equals(raw, cleaned, StringComparison.OrdinalIgnoreCase)
            && seen.Add(raw))
        {
            yield return raw;
        }

        if (!string.IsNullOrWhiteSpace(cleaned) && seen.Add(cleaned))
        {
            yield return cleaned;
        }

        if (!string.IsNullOrWhiteSpace(artist) && !IsBogusArtist(artist) && seen.Add(artist))
        {
            yield return artist;
        }
    }

    private static bool IsBogusArtist(string artist) =>
        artist.Equals("unknown", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("unknown artist", StringComparison.OrdinalIgnoreCase)
        || artist.Equals("various artists", StringComparison.OrdinalIgnoreCase);

    private async Task<DeezerMatch?> FindAlbumIdAsync(
        HttpClient client,
        string query,
        Song song,
        TimeSpan delay)
    {
        var search = await GetJsonAsync<DeezerSearch>(
            client,
            $"/search?q={Uri.EscapeDataString(query)}&limit=5");
        await Task.Delay(delay);

        // Uploads often put the real artist in the title ("Chief Keef - Love
        // Sosa" under the uploader "DGainz"), so a prefix in front of the dash is
        // an artist worth matching too.
        var (prefixArtist, rest) = SongTitle.SplitArtistPrefix(song.Title);
        var titles = new List<string> { SongTitle.CleanTitle(song.Title, song.Artist) };
        if (prefixArtist is not null)
        {
            var stripped = SongTitle.CleanTitle(rest, prefixArtist);
            if (!string.IsNullOrWhiteSpace(stripped))
            {
                titles.Add(stripped);
            }
        }

        var wantedArtist = SongTitle.CleanArtist(song.Artist);
        var wantedIsBogus = string.IsNullOrWhiteSpace(wantedArtist)
            || IsBogusArtist(wantedArtist.Trim());

        // A search for a parody or a cover happily returns the original track, so
        // both the title and the artist have to match before its album is used.
        foreach (var track in search?.Data ?? [])
        {
            if (track.Album?.Id is not { } albumId
                || !titles.Any(title => TitleMatches(track.Title, title)))
            {
                continue;
            }

            var foundArtist = SongTitle.CleanArtist(track.Artist?.Name);
            var popularity = track.Rank is > 0 ? Math.Min(track.Rank.Value, 1_000_000) : (int?)null;
            if (wantedIsBogus)
            {
                return new DeezerMatch(
                    albumId, track.Artist?.Name, track.Title, true, popularity);
            }

            if (ArtistMatches(foundArtist, wantedArtist))
            {
                return new DeezerMatch(
                    albumId, track.Artist?.Name, track.Title, false, popularity);
            }

            if (prefixArtist is not null && ArtistMatches(foundArtist, prefixArtist))
            {
                return new DeezerMatch(
                    albumId, track.Artist?.Name, track.Title, true, popularity);
            }
        }

        return null;
    }

    private static bool AdoptFoundMetadata(Song song, DeezerMatch match)
    {
        var artist = SongTitle.CleanArtist(match.Artist);
        if (string.IsNullOrWhiteSpace(artist))
        {
            return false;
        }

        var title = SongTitle.CleanTitle(
            string.IsNullOrWhiteSpace(match.Title) ? song.Title : match.Title,
            artist);
        if (title.Length == 0)
        {
            title = song.Title;
        }

        var changed = !string.Equals(artist, song.Artist, StringComparison.Ordinal)
            || !string.Equals(title, song.Title, StringComparison.Ordinal);
        song.Artist = artist.Length > 300 ? artist[..300] : artist;
        song.Title = title.Length > 300 ? title[..300] : title;
        if (changed)
        {
            song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
        }
        return changed;
    }

    private static bool TitleMatches(string? foundTitle, string? wantedTitle)
    {
        var left = NormalizeText(foundTitle);
        var right = NormalizeText(wantedTitle);
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        // "Superhero (Heroes & Villains)" and a found "Superhero" are the same
        // song; a parody that only shares a few letters is not.
        return string.Equals(left, right, StringComparison.Ordinal)
            || left.Contains(right, StringComparison.Ordinal)
            || right.Contains(left, StringComparison.Ordinal);
    }

    private static bool ArtistMatches(string? foundArtist, string? wantedArtist)
    {
        if (string.IsNullOrWhiteSpace(wantedArtist) || IsBogusArtist(wantedArtist.Trim()))
        {
            // Nothing reliable to compare against, so the title decides.
            return true;
        }

        var left = NormalizeText(foundArtist);
        var right = NormalizeText(wantedArtist);
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        // "Metro Boomin" and "Metro Boomin, Future" are the same act for this
        // purpose; "Lil Zaiu Vert" and "Lil Uzi Vert" are not.
        var leftWords = left.Split(' ').ToHashSet(StringComparer.Ordinal);
        var rightWords = right.Split(' ').ToHashSet(StringComparer.Ordinal);
        return leftWords.IsSubsetOf(rightWords) || rightWords.IsSubsetOf(leftWords);
    }

    private static string NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = Regex.Split(value, @"\s+(?:feat\.?|ft\.?|featuring)\s+", RegexOptions.IgnoreCase)[0];
        text = Regex.Replace(text, @"[\(\)\[\]]", " ");
        text = Regex.Replace(text, @"[^\p{L}\p{N}]+", " ");
        return Regex.Replace(text.Trim().ToLowerInvariant(), @"\s+", " ");
    }

    private async Task<AlbumDetails?> ReadAlbumAsync(
        HttpClient client,
        long albumId,
        TimeSpan delay,
        IReadOnlyDictionary<long, string> englishNames)
    {
        var album = await GetJsonAsync<DeezerAlbum>(client, $"/album/{albumId}");
        await Task.Delay(delay);
        if (album is null)
        {
            return null;
        }

        string? genre = null;
        var entry = album.Genres?.Data?.FirstOrDefault();
        if (entry is not null)
        {
            if (entry.Id > 0 && englishNames.TryGetValue(entry.Id, out var english))
            {
                genre = english;
            }
            else
            {
                var name = entry.Name?.Trim();
                genre = string.IsNullOrWhiteSpace(name) ? null : name;
            }
        }

        if (genre is null && album.GenreId is int genreId and > 0)
        {
            if (englishNames.TryGetValue(genreId, out var english))
            {
                genre = english;
            }
            else
            {
                var fallback = await GetJsonAsync<DeezerGenre>(client, $"/genre/{genreId}");
                await Task.Delay(delay);
                var name = fallback?.Name?.Trim();
                genre = string.IsNullOrWhiteSpace(name) ? null : name;
            }
        }

        var title = album.Title?.Trim();
        var cover = album.CoverXl?.Trim();
        if (string.IsNullOrWhiteSpace(cover))
        {
            cover = album.CoverBig?.Trim();
        }

        return new AlbumDetails(
            genre,
            string.IsNullOrWhiteSpace(title) ? null : title,
            string.IsNullOrWhiteSpace(cover) ? null : cover);
    }

    private async Task<StoredCover?> DownloadCoverAsync(
        HttpClient client,
        string url,
        TimeSpan delay)
    {
        const int MaxCoverBytes = 2_000_000;

        // The URL comes from Deezer, but only Deezer's own image CDN is a valid
        // cover host; refuse anything else so a bad payload can't hit the network.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var coverUri)
            || coverUri.Scheme is not "https"
            || !IsDeezerImageHost(coverUri))
        {
            return null;
        }

        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            await Task.Delay(delay);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var contentType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant()
                ?? "image/jpeg";
            if (contentType is not ("image/jpeg" or "image/png" or "image/webp"))
            {
                return null;
            }

            if (response.Content.Headers.ContentLength is { } declaredLength
                && declaredLength > MaxCoverBytes)
            {
                return null;
            }

            // Read at most one byte past the limit so a missing Content-Length
            // can't make the server buffer an unbounded body in memory.
            await using var stream = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[MaxCoverBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length
                && (read = await stream.ReadAsync(buffer.AsMemory(total))) > 0)
            {
                total += read;
            }

            return total is 0 or > MaxCoverBytes ? null : new StoredCover(contentType, buffer[..total]);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            logger.LogInformation(exception, "Could not download an album cover from Deezer.");
            return null;
        }
    }

    private static bool IsDeezerImageHost(Uri uri) =>
        uri.Host.Equals("dzcdn.net", StringComparison.OrdinalIgnoreCase)
        || uri.Host.EndsWith(".dzcdn.net", StringComparison.OrdinalIgnoreCase);

    private static async Task<Dictionary<Guid, HashSet<string>>> LoadPlaylistNamesAsync(MusicDbContext database)
    {
        var rows = await database.PlaylistSongs
            .AsNoTracking()
            .Join(
                database.Playlists.AsNoTracking(),
                entry => entry.PlaylistId,
                playlist => playlist.Id,
                (entry, playlist) => new { entry.SongId, playlist.Name })
            .ToListAsync();
        return rows
            .GroupBy(row => row.SongId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(row => row.Name.Trim())
                    .Where(name => name.Length > 0)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True when the file carries its own picture. A purchased track often has no
    /// embedded art (the store keeps the cover), so without this check the album
    /// cover would never be fetched for a song whose tags are otherwise complete.
    /// </summary>
    private static bool HasEmbeddedArt(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            using var audioFile = TagLib.File.Create(path);
            return audioFile.Tag.Pictures.Any(picture => picture.Data.Data.Length > 0);
        }
        catch (Exception exception) when (
            exception is TagLib.CorruptFileException
                or TagLib.UnsupportedFormatException
                or IOException
                or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsPlaylistAlbum(Song song, Dictionary<Guid, HashSet<string>> playlistNames) =>
        !string.IsNullOrWhiteSpace(song.Album)
        && playlistNames.TryGetValue(song.Id, out var names)
        && names.Contains(song.Album.Trim());

    /// <summary>
    /// Loads Deezer's genre list twice: once in the server's locale and once in
    /// English. The English names are the canonical labels, and the second map
    /// translates the names older runs stored ("Dans" → "Dance").
    /// </summary>
    private async Task<(Dictionary<long, string> English, Dictionary<string, string> Localized)> LoadGenreNamesAsync(
        HttpClient client,
        TimeSpan delay)
    {
        try
        {
            var localized = await GetJsonAsync<DeezerGenreList>(client, "/genre");
            await Task.Delay(delay);
            using var request = new HttpRequestMessage(HttpMethod.Get, "/genre");
            request.Headers.AcceptLanguage.ParseAdd("en");
            using var response = await client.SendAsync(request);
            var english = new Dictionary<long, string>();
            if (response.IsSuccessStatusCode)
            {
                var payload = await response.Content.ReadFromJsonAsync<DeezerGenreList>();
                foreach (var genre in payload?.Data ?? [])
                {
                    if (genre.Id > 0 && !string.IsNullOrWhiteSpace(genre.Name))
                    {
                        english[genre.Id] = genre.Name.Trim();
                    }
                }
            }

            var localizedToEnglish = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var genre in localized?.Data ?? [])
            {
                var name = genre.Name?.Trim();
                if (genre.Id > 0
                    && !string.IsNullOrWhiteSpace(name)
                    && english.TryGetValue(genre.Id, out var englishName)
                    && !string.Equals(name, englishName, StringComparison.Ordinal))
                {
                    localizedToEnglish[name] = englishName;
                }
            }

            return (english, localizedToEnglish);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogInformation(exception, "Could not load the Deezer genre names.");
            return ([], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        }
    }

    private static bool NeedsTitleCleanup(Song song)
    {
        var artist = SongTitle.CleanArtist(song.Artist);
        var title = SongTitle.CleanTitle(song.Title, artist);
        return !string.Equals(title, song.Title, StringComparison.Ordinal)
            || !string.Equals(artist, song.Artist ?? string.Empty, StringComparison.Ordinal);
    }

    private static string BuildMessage(
        int tagged,
        int missing,
        int renamed,
        int albums,
        int covers,
        int tidied,
        int moved,
        int cleared,
        int origins = 0)
    {
        var parts = new List<string>();
        if (missing > 0)
        {
            parts.Add($"Found a genre for {tagged} of {missing} song{(missing == 1 ? string.Empty : "s")}.");
        }

        if (albums > 0)
        {
            parts.Add($"Fixed {albums} album name{(albums == 1 ? string.Empty : "s")}.");
        }

        if (covers > 0)
        {
            parts.Add($"Added {covers} album cover{(covers == 1 ? string.Empty : "s")}.");
        }

        if (moved > 0)
        {
            parts.Add($"Moved {moved} song{(moved == 1 ? string.Empty : "s")} into the album folder.");
        }

        if (cleared > 0)
        {
            parts.Add($"Cleared {cleared} wrong album name{(cleared == 1 ? string.Empty : "s")}.");
        }

        if (renamed > 0)
        {
            parts.Add($"Translated {renamed} genre name{(renamed == 1 ? string.Empty : "s")} to English.");
        }

        if (tidied > 0)
        {
            parts.Add($"Cleaned up {tidied} title{(tidied == 1 ? string.Empty : "s")}.");
        }

        if (origins > 0)
        {
            parts.Add($"Detected the origin for {origins} song{(origins == 1 ? string.Empty : "s")}.");
        }

        return parts.Count == 0
            ? "Every song already has a genre, an album and a clean title."
            : string.Join(' ', parts);
    }

    private async Task<T?> GetJsonAsync<T>(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            logger.LogInformation("Deezer rate limited a genre lookup.");
            await Task.Delay(TimeSpan.FromSeconds(1));
            // A rate limit is transient: surface it so the song is retried later
            // instead of being remembered as "no metadata found" for 30 days.
            throw new HttpRequestException("Deezer rate limited the genre lookup.");
        }

        if ((int)response.StatusCode >= 500)
        {
            logger.LogInformation(
                "Deezer returned HTTP {Status} for a genre lookup.",
                (int)response.StatusCode);
            throw new HttpRequestException($"Deezer returned HTTP {(int)response.StatusCode}.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (IsQuotaExhausted(body))
            {
                logger.LogInformation(
                    "Deezer quota is exhausted; genre lookups will resume once it resets.");
                throw new HttpRequestException("Deezer quota exhausted.");
            }

            return default;
        }

        // Deezer sometimes reports the quota error with HTTP 200 and an error body,
        // so the check has to run on successful responses too.
        var payload = await response.Content.ReadAsStringAsync();
        if (IsQuotaExhausted(payload))
        {
            logger.LogInformation(
                "Deezer quota is exhausted; genre lookups will resume once it resets.");
            throw new HttpRequestException("Deezer quota exhausted.");
        }

        return string.IsNullOrWhiteSpace(payload)
            ? default
            : JsonSerializer.Deserialize<T>(payload, WebJsonOptions);
    }

    private static readonly JsonSerializerOptions WebJsonOptions =
        new(JsonSerializerDefaults.Web);

    private static bool IsQuotaExhausted(string body)
    {
        if (!body.Contains("\"code\"", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("error", out var error)
                && error.TryGetProperty("code", out var code)
                && code.ValueKind == JsonValueKind.Number
                && code.TryGetInt32(out var value)
                && value == 4;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void SetFinished(Job job, string? message)
    {
        lock (_gate)
        {
            job.Running = false;
            job.FinishedAt = DateTimeOffset.UtcNow;
            job.Message = message ?? $"Found a genre for {job.Tagged} songs.";
        }
    }

    private sealed class Job(DateTimeOffset startedAt)
    {
        public DateTimeOffset StartedAt { get; } = startedAt;
        public bool Running { get; set; } = true;
        public int Processed { get; set; }
        public int Total { get; set; }
        public int Tagged { get; set; }
        public string? Message { get; set; }
        public DateTimeOffset? FinishedAt { get; set; }
        public List<GenreMatch> Matches { get; } = [];

        public GenreLookupStatus Snapshot() => new(
            Running,
            Processed,
            Total,
            Tagged,
            Message,
            StartedAt,
            FinishedAt,
            Matches.ToArray());
    }

    private sealed record DeezerMatch(
        long AlbumId,
        string? Artist,
        string? Title,
        bool FromTitlePrefix,
        int? Popularity);

    private sealed class DeezerSearch
    {
        public DeezerTrack[]? Data { get; init; }
    }

    private sealed class DeezerTrack
    {
        public string? Title { get; init; }
        public DeezerArtist? Artist { get; init; }
        public DeezerAlbumRef? Album { get; init; }
        public int? Rank { get; init; }
    }

    private sealed class DeezerArtist
    {
        public string? Name { get; init; }
    }

    private sealed class DeezerAlbumRef
    {
        public long? Id { get; init; }
    }

    private sealed class DeezerAlbum
    {
        public string? Title { get; init; }
        public DeezerGenreList? Genres { get; init; }
        [JsonPropertyName("genre_id")]
        public int? GenreId { get; init; }
        [JsonPropertyName("cover_xl")]
        public string? CoverXl { get; init; }
        [JsonPropertyName("cover_big")]
        public string? CoverBig { get; init; }
    }

    private sealed record AlbumDetails(string? Genre, string? Title, string? CoverUrl);

    private sealed record StoredCover(string ContentType, byte[] Data);

    private sealed record Candidate(
        Song Song,
        bool GenreMissing,
        bool AlbumSuspect,
        bool CoverMissing,
        bool PopularityMissing = false);

    private sealed class DeezerGenreList
    {
        public DeezerGenre[]? Data { get; init; }
    }

    private sealed class DeezerGenre
    {
        public long Id { get; init; }
        public string? Name { get; init; }
    }
}
