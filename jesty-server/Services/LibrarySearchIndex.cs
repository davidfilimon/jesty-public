using System.Collections.Concurrent;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Ranked search served from a lazily rebuilt in-memory snapshot of the library.
/// The snapshot is only rebuilt when the library version changes, so a keystroke
/// scans a few arrays in memory instead of running a full table scan with
/// <c>jesty_search_normalize ... LIKE</c> on every column of every song, twice
/// (count + page) as the SQL search used to.
/// </summary>
public sealed class LibrarySearchIndex
{
    private static readonly TimeSpan DefaultVersionCheckInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan AffinityLifetime = TimeSpan.FromSeconds(60);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly IConfiguration configuration;
    private readonly IHostEnvironment environment;
    private readonly TimeProvider timeProvider;
    private readonly TimeSpan versionCheckInterval;
    private readonly SemaphoreSlim rebuildLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, CachedAffinity> affinityCache = new();
    private volatile LibrarySearchSnapshot? snapshot;
    private Task<LibrarySearchSnapshot>? rebuildTask;
    private long invalidationSequence;

    public LibrarySearchIndex(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        IHostEnvironment environment,
        TimeProvider timeProvider,
        TimeSpan? versionCheckInterval = null)
    {
        this.scopeFactory = scopeFactory;
        this.configuration = configuration;
        this.environment = environment;
        this.timeProvider = timeProvider;
        this.versionCheckInterval = versionCheckInterval ?? DefaultVersionCheckInterval;
    }

    /// <summary>Forces the next search to consider the library changed.</summary>
    public void Invalidate()
    {
        snapshot = null;
        affinityCache.Clear();
        Interlocked.Increment(ref invalidationSequence);
    }

    /// <summary>
    /// Drops the cached likes/plays of one listener after they like, unlike or
    /// play something, so the ranking boost follows the action right away.
    /// </summary>
    public void InvalidateUser(Guid userId)
    {
        affinityCache.TryRemove(userId, out _);
    }

    public async Task<LibrarySearchSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var current = snapshot;
        var now = timeProvider.GetUtcNow();
        if (current is not null && now - current.CheckedAt < versionCheckInterval)
        {
            return current;
        }

        Task<LibrarySearchSnapshot> task;
        await rebuildLock.WaitAsync(cancellationToken);
        try
        {
            current = snapshot;
            now = timeProvider.GetUtcNow();
            if (current is not null && now - current.CheckedAt < versionCheckInterval)
            {
                return current;
            }

            if (rebuildTask is null || rebuildTask.IsCompleted)
            {
                // The rebuild belongs to the server, not to one request: a client
                // that cancels while typing must not abort the library read
                // halfway and force the next keystroke to start over.
                rebuildTask = Task.Run(RebuildAsync, CancellationToken.None);
            }

            task = rebuildTask;
        }
        finally
        {
            rebuildLock.Release();
        }

        return await task.WaitAsync(cancellationToken);
    }

    private async Task<LibrarySearchSnapshot> RebuildAsync()
    {
        while (true)
        {
            var sequence = Volatile.Read(ref invalidationSequence);
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
            // Resolved every time: the admin can move the library folder at
            // runtime and the snapshot's relative paths follow that root.
            var root = CurrentLibraryRoot();
            var version = $"{root ?? string.Empty}|{await ComputeVersionAsync(database, CancellationToken.None)}";
            var current = snapshot;
            if (current is not null && current.Version == version)
            {
                if (sequence != Volatile.Read(ref invalidationSequence))
                {
                    continue;
                }

                var refreshed = current.Touched(timeProvider.GetUtcNow());
                snapshot = refreshed;
                return refreshed;
            }

            var built = await LibrarySearchSnapshot.BuildAsync(
                database,
                version,
                root,
                timeProvider.GetUtcNow(),
                CancellationToken.None);
            if (sequence != Volatile.Read(ref invalidationSequence))
            {
                // The library changed (or the root moved) while this snapshot was
                // being read; build again instead of publishing stale data.
                continue;
            }

            snapshot = built;
            affinityCache.Clear();
            return built;
        }
    }

    private string? CurrentLibraryRoot()
    {
        var root = LibraryLocation.CurrentRoot(configuration, environment)?.Trim();
        return string.IsNullOrEmpty(root) ? null : Path.TrimEndingDirectorySeparator(root);
    }

    /// <summary>
    /// Every song this listener liked, read fresh so a liked-only search never
    /// misses likes past the affinity window and follows a like/unlike at once.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> GetLikedSongIdsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
        var ids = await database.LikedSongs
            .AsNoTracking()
            .Where(like => like.UserId == userId)
            .Select(like => like.SongId)
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    /// <summary>
    /// What this listener already likes and plays, so their favourite artists
    /// lead the results for short queries. Cached briefly per user so typing
    /// never waits on the play history.
    /// </summary>
    public async Task<UserAffinity> GetAffinityAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var current = await GetSnapshotAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        if (affinityCache.TryGetValue(userId, out var cached)
            && cached.Version == current.Version
            && now - cached.CachedAt < AffinityLifetime)
        {
            return cached.Affinity;
        }

        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
        var affinity = await BuildAffinityAsync(database, userId, cancellationToken);
        affinityCache[userId] = new CachedAffinity(current.Version, now, affinity);
        return affinity;
    }

    private static async Task<UserAffinity> BuildAffinityAsync(
        MusicDbContext database,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var affinity = new UserAffinity();
        // The recent likes are enough for a boost, and the played artists are
        // counted on top of them.
        var liked = await (
            from like in database.LikedSongs.AsNoTracking()
            join song in database.Songs.AsNoTracking() on like.SongId equals song.Id
            where like.UserId == userId
            orderby like.LikedAt descending
            select new { song.Id, song.Artist }).Take(500).ToListAsync(cancellationToken);
        foreach (var row in liked)
        {
            affinity.LikedSongIds.Add(row.Id);
            AddArtistWeight(affinity, row.Artist, 3);
        }

        var recent = await (
            from play in database.PlayEvents.AsNoTracking()
            join song in database.Songs.AsNoTracking() on play.SongId equals song.Id
            where play.UserId == userId
            orderby play.PlayedAt descending
            select new { song.Artist }).Take(200).ToListAsync(cancellationToken);
        foreach (var row in recent)
        {
            AddArtistWeight(affinity, row.Artist, 1);
        }

        return affinity;
    }

    private static void AddArtistWeight(UserAffinity affinity, string? artist, int weight)
    {
        var lead = LibraryQueryService.PrimaryArtist(artist);
        if (lead.Length == 0)
        {
            return;
        }

        var key = MusicDbContext.SearchNormalize(lead);
        if (key.Length == 0)
        {
            return;
        }

        affinity.ArtistWeights[key] = Math.Min(12, affinity.ArtistWeights.GetValueOrDefault(key) + weight);
    }

    private static async Task<string> ComputeVersionAsync(
        MusicDbContext database,
        CancellationToken cancellationToken)
    {
        // Same shape as LibraryQueryService's library version, so the snapshot
        // follows imports, rescans and metadata edits on the next check.
        var count = await database.Songs.CountAsync(cancellationToken);
        if (count == 0)
        {
            return "0";
        }

        var latestIndexed = await database.Songs.MaxAsync(song => song.IndexedAt, cancellationToken);
        var latestModified = await database.Songs.MaxAsync(song => song.ModifiedAt, cancellationToken);
        var latestMetadataEdit = await database.Songs.MaxAsync(song => song.MetadataUpdatedAt, cancellationToken);
        return $"{count}-{latestIndexed.UtcTicks}-{latestModified.UtcTicks}-{latestMetadataEdit?.UtcTicks ?? 0}";
    }

    private sealed record CachedAffinity(string Version, DateTimeOffset CachedAt, UserAffinity Affinity);
}

/// <summary>A ranked song match that has not been loaded from the database yet.</summary>
public sealed record RankedSong(
    Guid Id,
    int Score,
    long Popularity,
    string? PrimaryArtistNorm,
    string Title,
    bool Fuzzy = false);

public sealed record SongMatches(RankedSong[] Candidates, int TotalMatches);

public sealed record RankedArtist(ArtistSearchResult Result, int Score);

public sealed record RankedAlbum(AlbumSearchResult Result, int Score);

/// <summary>
/// Immutable snapshot of the library for search. Entries keep the normalized
/// text (title, artist, album, genre, format, relative file path without its
/// extension) plus the popularity and lead artist, so a query needs no SQL at all.
/// </summary>
public sealed class LibrarySearchSnapshot
{
    private const long ExactTier = 1_000_000_000_000L;

    private readonly SongEntry[] songs;
    private readonly ArtistEntry[] artists;
    private readonly AlbumEntry[] albums;

    private LibrarySearchSnapshot(
        string version,
        DateTimeOffset checkedAt,
        SongEntry[] songs,
        ArtistEntry[] artists,
        AlbumEntry[] albums)
    {
        Version = version;
        CheckedAt = checkedAt;
        this.songs = songs;
        this.artists = artists;
        this.albums = albums;
    }

    public string Version { get; }
    public DateTimeOffset CheckedAt { get; }
    public int SongCount => songs.Length;

    internal LibrarySearchSnapshot Touched(DateTimeOffset now) =>
        new(Version, now, songs, artists, albums);

    /// <summary>
    /// Returns the best <paramref name="limit"/> songs for the query and how many
    /// songs matched in total (so the client knows there is more without a
    /// COUNT(*) query). Exact substring matches always come first; a second pass
    /// with one typo per long query word only runs when the exact pass found
    /// fewer than <paramref name="exactSufficient"/> songs.
    /// </summary>
    public SongMatches SearchSongs(
        string normalizedQuery,
        string[] tokens,
        int limit,
        IReadOnlySet<Guid>? allowedIds,
        int exactSufficient,
        UserAffinity? affinity)
    {
        if (limit <= 0 || tokens.Length == 0)
        {
            return new SongMatches([], 0);
        }

        var heap = new PriorityQueue<RankedSong, long>();
        var total = 0;
        var fuzzyAllowed = tokens.Any(IsFuzzyCandidate);
        HashSet<Guid>? matched = fuzzyAllowed ? [] : null;

        foreach (var song in songs)
        {
            if (allowedIds is not null && !allowedIds.Contains(song.Id))
            {
                continue;
            }

            var score = ScoreSong(song, normalizedQuery, tokens);
            if (score <= 0)
            {
                continue;
            }

            total++;
            matched?.Add(song.Id);
            Offer(heap, song, score + Boost(song, affinity), limit, fuzzy: false);
        }

        if (fuzzyAllowed && total < Math.Max(exactSufficient, 1))
        {
            foreach (var song in songs)
            {
                if (matched is not null && matched.Contains(song.Id))
                {
                    continue;
                }

                if (allowedIds is not null && !allowedIds.Contains(song.Id))
                {
                    continue;
                }

                var score = ScoreSongFuzzy(song, normalizedQuery, tokens);
                if (score <= 0)
                {
                    continue;
                }

                total++;
                Offer(heap, song, score + Boost(song, affinity), limit, fuzzy: true);
            }
        }

        var candidates = heap.UnorderedItems
            .Select(item => item.Element)
            .ToArray();
        return new SongMatches(candidates, total);
    }

    public RankedArtist[] SearchArtists(string normalizedQuery, string[] tokens, int limit)
    {
        if (normalizedQuery.Length < 2 || limit <= 0)
        {
            return [];
        }

        var results = new List<RankedArtist>();
        foreach (var artist in artists)
        {
            var score = MatchName(artist.Norm, normalizedQuery, tokens);
            if (score <= 0)
            {
                continue;
            }

            results.Add(new RankedArtist(
                new ArtistSearchResult(artist.Name, artist.SongCount, artist.CoverSongId, Popularity: artist.Popularity),
                score));
        }

        return results
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Result.SongCount)
            .ThenByDescending(item => item.Result.Popularity)
            .ThenBy(item => item.Result.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToArray();
    }

    public RankedAlbum[] SearchAlbums(string normalizedQuery, string[] tokens, int limit)
    {
        if (normalizedQuery.Length < 2 || limit <= 0)
        {
            return [];
        }

        var results = new List<RankedAlbum>();
        foreach (var album in albums)
        {
            var score = MatchName(album.Norm, normalizedQuery, tokens);
            if (score <= 0)
            {
                continue;
            }

            results.Add(new RankedAlbum(
                new AlbumSearchResult(album.Name, album.Artist, album.SongCount, album.CoverSongId, album.Popularity),
                score));
        }

        return results
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Result.SongCount)
            .ThenByDescending(item => item.Result.Popularity)
            .ThenBy(item => item.Result.Name, StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToArray();
    }

    /// <summary>Deezer's track rank (0–1,000,000) as a small tie-break boost.</summary>
    internal static int PopularityBoost(long popularity) =>
        (int)Math.Min(10, Math.Max(0, popularity) / 100_000);

    internal static async Task<LibrarySearchSnapshot> BuildAsync(
        MusicDbContext database,
        string version,
        string? libraryRoot,
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        var rows = await database.Songs
            .AsNoTracking()
            .Select(song => new
            {
                song.Id,
                song.Title,
                song.Artist,
                song.Album,
                song.Genre,
                song.Format,
                song.FilePath,
                song.ExternalPopularity,
                song.CoverSourceUrl
            })
            .ToListAsync(cancellationToken);

        var songs = new List<SongEntry>(rows.Count);
        var artists = new Dictionary<string, ArtistAccumulator>(StringComparer.Ordinal);
        var albums = new Dictionary<string, AlbumAccumulator>(StringComparer.Ordinal);
        var prefix = libraryRoot is null ? null : libraryRoot + Path.DirectorySeparatorChar;
        foreach (var row in rows)
        {
            var titleNorm = MusicDbContext.SearchNormalize(row.Title);
            var artistNorm = MusicDbContext.SearchNormalize(row.Artist);
            var albumNorm = MusicDbContext.SearchNormalize(row.Album);
            var genreNorm = MusicDbContext.SearchNormalize(row.Genre);
            var formatNorm = MusicDbContext.SearchNormalize(row.Format);
            // Without the extension: "mp3"/"flac" would otherwise match every
            // song in the library for queries like "mp" or "fl".
            var pathNorm = MusicDbContext.SearchNormalize(
                WithoutExtension(RelativePath(row.FilePath, libraryRoot, prefix)));
            var lead = LibraryQueryService.PrimaryArtist(row.Artist);
            var leadNorm = lead.Length == 0 ? null : MusicDbContext.SearchNormalize(lead);
            var albumName = string.IsNullOrWhiteSpace(row.Album) ? null : row.Album.Trim();
            var popularity = Math.Max(0, row.ExternalPopularity ?? 0);
            var hasArt = !string.IsNullOrWhiteSpace(row.CoverSourceUrl);

            songs.Add(new SongEntry(
                row.Id,
                row.Title,
                titleNorm,
                artistNorm,
                albumNorm,
                genreNorm,
                formatNorm,
                pathNorm,
                leadNorm,
                popularity));

            if (leadNorm is { Length: > 0 })
            {
                if (artists.TryGetValue(leadNorm, out var artist))
                {
                    artist.Add(row.Id, hasArt, popularity);
                }
                else
                {
                    artists[leadNorm] = new ArtistAccumulator(lead, leadNorm, row.Id, hasArt, popularity);
                }
            }

            if (albumName is not null && albumNorm.Length > 0)
            {
                var key = albumNorm + "\u0001" + (leadNorm ?? string.Empty);
                if (albums.TryGetValue(key, out var album))
                {
                    album.Add(row.Id, hasArt, popularity);
                }
                else
                {
                    albums[key] = new AlbumAccumulator(
                        albumName,
                        albumNorm,
                        lead.Length == 0 ? null : lead,
                        row.Id,
                        hasArt,
                        popularity);
                }
            }
        }

        return new LibrarySearchSnapshot(
            version,
            checkedAt,
            songs.ToArray(),
            artists.Values.Select(artist => artist.ToEntry()).ToArray(),
            albums.Values.Select(album => album.ToEntry()).ToArray());
    }

    private static string RelativePath(string filePath, string? libraryRoot, string? prefix)
    {
        if (libraryRoot is null || prefix is null)
        {
            return filePath;
        }

        // Match only below the library root, like the SQL search: a common folder
        // name such as "Music" must not make every song match the query. A path
        // outside the root (for example a stale row after a folder move, or a
        // different drive-letter case on Windows) contributes nothing rather
        // than its absolute path.
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return filePath.StartsWith(prefix, comparison)
            ? filePath[prefix.Length..]
            : string.Empty;
    }

    private static string WithoutExtension(string path)
    {
        var separator = path.LastIndexOfAny(['/', '\\']);
        var dot = path.LastIndexOf('.');
        return dot > separator ? path[..dot] : path;
    }

    private static bool IsFuzzyCandidate(string token) => token.Length >= 4;

    private static int ScoreSong(SongEntry song, string normalizedQuery, string[] tokens)
    {
        var score = 0;
        foreach (var token in tokens)
        {
            var best = TokenScore(song, normalizedQuery, token);
            if (best == 0)
            {
                return 0;
            }

            score += best;
        }

        return score;
    }

    private static int ScoreSongFuzzy(SongEntry song, string normalizedQuery, string[] tokens)
    {
        var score = 0;
        foreach (var token in tokens)
        {
            var best = TokenScore(song, normalizedQuery, token);
            if (best == 0 && IsFuzzyCandidate(token))
            {
                if (AnyWordClose(song.TitleNorm, token))
                {
                    best = 12;
                }
                else if (AnyWordClose(song.ArtistNorm, token))
                {
                    best = 11;
                }
                else if (AnyWordClose(song.AlbumNorm, token))
                {
                    best = 8;
                }
            }

            if (best == 0)
            {
                return 0;
            }

            score += best;
        }

        return score;
    }

    private static int TokenScore(SongEntry song, string normalizedQuery, string token)
    {
        var best = 0;
        if (song.TitleNorm.Contains(token, StringComparison.Ordinal))
        {
            best = Math.Max(best, song.TitleNorm == normalizedQuery
                ? 120
                : song.TitleNorm.StartsWith(token, StringComparison.Ordinal)
                    ? 70
                    : WordPrefix(song.TitleNorm, token) ? 50 : 35);
        }

        if (song.ArtistNorm.Contains(token, StringComparison.Ordinal))
        {
            best = Math.Max(best, song.ArtistNorm == token || song.ArtistNorm == normalizedQuery
                ? 60
                : song.ArtistNorm.StartsWith(token, StringComparison.Ordinal)
                    ? 50
                    : WordPrefix(song.ArtistNorm, token) ? 40 : 25);
        }

        if (song.AlbumNorm.Contains(token, StringComparison.Ordinal))
        {
            best = Math.Max(best, WordPrefix(song.AlbumNorm, token) ? 20 : 15);
        }

        if (song.GenreNorm.Contains(token, StringComparison.Ordinal))
        {
            best = Math.Max(best, 8);
        }

        if (song.FormatNorm == token)
        {
            best = Math.Max(best, 5);
        }

        // The file path is a last resort: a folder name should never outrank a
        // real title or artist match.
        if (song.PathNorm.Contains(token, StringComparison.Ordinal))
        {
            best = Math.Max(best, 3);
        }

        return best;
    }

    private static int MatchName(string nameNorm, string normalizedQuery, string[] tokens)
    {
        if (nameNorm.Length == 0)
        {
            return 0;
        }

        if (nameNorm == normalizedQuery)
        {
            return 100;
        }

        if (nameNorm.StartsWith(normalizedQuery, StringComparison.Ordinal))
        {
            return 80;
        }

        if (nameNorm.Contains(normalizedQuery, StringComparison.Ordinal))
        {
            return 60;
        }

        // Every query word must appear somewhere in the name (word prefix or
        // substring), with one typo allowed for long words.
        var score = 40;
        foreach (var token in tokens)
        {
            if (nameNorm.Contains(token, StringComparison.Ordinal))
            {
                score += WordPrefix(nameNorm, token) ? 6 : 2;
                continue;
            }

            if (IsFuzzyCandidate(token) && AnyWordClose(nameNorm, token))
            {
                score += 1;
                continue;
            }

            return 0;
        }

        return score;
    }

    private static int Boost(SongEntry song, UserAffinity? affinity)
    {
        var boost = PopularityBoost(song.Popularity);
        if (affinity is null)
        {
            return boost;
        }

        if (affinity.LikedSongIds.Contains(song.Id))
        {
            boost += 6;
        }

        if (song.PrimaryArtistNorm is { Length: > 0 } artist
            && affinity.ArtistWeights.TryGetValue(artist, out var weight))
        {
            boost += Math.Min(10, weight);
        }

        return boost;
    }

    private static bool WordPrefix(string field, string token) =>
        field.StartsWith(token, StringComparison.Ordinal)
        || field.Contains(" " + token, StringComparison.Ordinal);

    private static bool AnyWordClose(string field, string token)
    {
        if (field.Length == 0)
        {
            return false;
        }

        var span = field.AsSpan();
        var start = 0;
        while (start < span.Length)
        {
            var end = start;
            while (end < span.Length && span[end] != ' ')
            {
                end++;
            }

            if (IsWithinOneEdit(span[start..end], token.AsSpan()))
            {
                return true;
            }

            start = end + 1;
        }

        return false;
    }

    /// <summary>
    /// True when the two words differ by at most one insertion, deletion,
    /// substitution or adjacent transposition ("kendrik" → "kendrick",
    /// "traivs" → "travis").
    /// </summary>
    public static bool IsWithinOneEdit(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        var leftLength = left.Length;
        var rightLength = right.Length;
        if (Math.Abs(leftLength - rightLength) > 1)
        {
            return false;
        }

        var prefix = 0;
        var shared = Math.Min(leftLength, rightLength);
        while (prefix < shared && left[prefix] == right[prefix])
        {
            prefix++;
        }

        if (prefix == leftLength && prefix == rightLength)
        {
            return true;
        }

        if (leftLength == rightLength)
        {
            // One substitution.
            if (left[(prefix + 1)..].SequenceEqual(right[(prefix + 1)..]))
            {
                return true;
            }

            // One adjacent transposition.
            return prefix + 1 < leftLength
                && left[prefix] == right[prefix + 1]
                && left[prefix + 1] == right[prefix]
                && left[(prefix + 2)..].SequenceEqual(right[(prefix + 2)..]);
        }

        return leftLength > rightLength
            ? left[(prefix + 1)..].SequenceEqual(right[prefix..])
            : left[prefix..].SequenceEqual(right[(prefix + 1)..]);
    }

    private static void Offer(
        PriorityQueue<RankedSong, long> heap,
        SongEntry song,
        int score,
        int limit,
        bool fuzzy)
    {
        var ranked = new RankedSong(song.Id, score, song.Popularity, song.PrimaryArtistNorm, song.Title, fuzzy);
        // Exact matches always outrank fuzzy ones; inside a tier the score
        // (which already includes the popularity/affinity boost) decides, and
        // popularity breaks ties.
        var priority = (fuzzy ? 0L : ExactTier)
            + ((long)score * 1_000_000L)
            + Math.Clamp(song.Popularity, 0, 999_999);
        if (heap.Count < limit)
        {
            heap.Enqueue(ranked, priority);
            return;
        }

        if (heap.TryPeek(out _, out var worst) && priority > worst)
        {
            heap.DequeueEnqueue(ranked, priority);
        }
    }

    private sealed record SongEntry(
        Guid Id,
        string Title,
        string TitleNorm,
        string ArtistNorm,
        string AlbumNorm,
        string GenreNorm,
        string FormatNorm,
        string PathNorm,
        string? PrimaryArtistNorm,
        long Popularity);

    private sealed record ArtistEntry(
        string Name,
        string Norm,
        int SongCount,
        Guid CoverSongId,
        long Popularity);

    private sealed record AlbumEntry(
        string Name,
        string Norm,
        string? Artist,
        int SongCount,
        Guid CoverSongId,
        long Popularity);

    private sealed class ArtistAccumulator(string name, string norm, Guid firstSongId, bool firstHasArt, long firstPopularity)
    {
        private readonly Guid fallbackSongId = firstSongId;
        private Guid coverSongId = firstHasArt ? firstSongId : Guid.Empty;
        private int songCount = 1;
        private long popularity = firstPopularity;

        public void Add(Guid songId, bool hasArt, long songPopularity)
        {
            songCount++;
            popularity += songPopularity;
            if (coverSongId == Guid.Empty && hasArt)
            {
                coverSongId = songId;
            }
        }

        public ArtistEntry ToEntry() => new(
            name,
            norm,
            songCount,
            coverSongId != Guid.Empty ? coverSongId : fallbackSongId,
            popularity);
    }

    private sealed class AlbumAccumulator(
        string name,
        string norm,
        string? artist,
        Guid firstSongId,
        bool firstHasArt,
        long firstPopularity)
    {
        private readonly Guid fallbackSongId = firstSongId;
        private Guid coverSongId = firstHasArt ? firstSongId : Guid.Empty;
        private int songCount = 1;
        private long popularity = firstPopularity;

        public void Add(Guid songId, bool hasArt, long songPopularity)
        {
            songCount++;
            popularity += songPopularity;
            if (coverSongId == Guid.Empty && hasArt)
            {
                coverSongId = songId;
            }
        }

        public AlbumEntry ToEntry() => new(
            name,
            norm,
            artist,
            songCount,
            coverSongId != Guid.Empty ? coverSongId : fallbackSongId,
            popularity);
    }
}

/// <summary>What a listener likes and plays, used as a light ranking boost.</summary>
public sealed class UserAffinity
{
    public HashSet<Guid> LikedSongIds { get; } = [];
    public Dictionary<string, int> ArtistWeights { get; } = new(StringComparer.Ordinal);
}
