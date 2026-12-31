using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

public sealed record LibraryMeta(
    int SongCount,
    string LibraryVersion,
    string SearchMode,
    int Threshold,
    string LikedVersion = "",
    string RatingsVersion = "",
    string PlaylistsVersion = "",
    string MessagesVersion = "",
    string ProfileVersion = "",
    string HomeVersion = "",
    string SharedPlaylistsVersion = "");

public sealed record PagedSongs(
    Song[] Songs,
    int Total,
    int Page,
    int PageSize,
    bool HasMore);

public sealed record ArtistSearchResult(
    string Name,
    int SongCount,
    Guid? CoverSongId,
    string? PictureUrl = null,
    long Popularity = 0);

public sealed record LibrarySongsQuery(
    string? Search = null,
    string? Sort = null,
    string? Direction = null,
    int Page = 1,
    int PageSize = 100,
    string? Artist = null,
    string? Album = null);

/// <summary>
/// Server-side library browsing for large collections: the client asks for one
/// page at a time instead of keeping every song in memory. Small libraries keep
/// using the full /api/songs response, chosen by the configured threshold.
/// </summary>
public sealed class LibraryQueryService
{
    private readonly MusicDbContext database;
    private readonly string? libraryRoot;

    public LibraryQueryService(MusicDbContext database, string? libraryRoot = null)
    {
        this.database = database;
        var trimmed = libraryRoot?.Trim();
        this.libraryRoot = string.IsNullOrEmpty(trimmed)
            ? null
            : Path.TrimEndingDirectorySeparator(trimmed);
    }

    public const int DefaultPagedThreshold = 20000;
    public const int MaxPageSize = 200;

    private static readonly Regex FeatureMarker = new(
        @"\s+(?:feat\.?|ft\.?|featuring|with)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CollaboratorSplit = new(
        @"\s*[,;]\s*",
        RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(
        @"\s+",
        RegexOptions.Compiled);
    // A comma is normally a co-credit separator, but these stage names really
    // contain one. Keeping the list tiny avoids showing combined credits like
    // "Travis Scott, The Weeknd, Future" as an artist profile.
    private static readonly HashSet<string> CommaBandNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Tyler, The Creator",
        "Earth, Wind & Fire",
        "Crosby, Stills & Nash",
        "Crosby, Stills, Nash & Young",
        "Emerson, Lake & Palmer",
        "Blood, Sweat & Tears",
        "Peter, Paul and Mary",
    };

    public static string PrimaryArtist(string? credit)
    {
        var raw = credit?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var lead = FeatureMarker.Split(raw, 2)[0].Trim();
        if (lead.Length == 0)
        {
            return raw;
        }

        var segments = CollaboratorSplit
            .Split(lead)
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .ToArray();
        // Connectors (&, +, "and") only keep a band whole when there is no
        // comma list; with commas it is a co-credit list unless the full
        // credit is a known comma-bearing stage name. Otherwise a credit like
        // "The Weeknd, Travis Scott, Florence + The Machine" becomes one
        // combined search result instead of opening its lead act.
        if (segments.Length > 1 && CommaBandNames.Contains(Whitespace.Replace(lead, " ").Trim()))
        {
            return lead;
        }

        return segments.Length > 0 ? segments[0] : lead;
    }

    public async Task<ArtistSearchResult[]> SearchArtistsAsync(
        string? query,
        int limit = 8,
        CancellationToken cancellationToken = default)
    {
        var normalized = MusicDbContext.SearchNormalize(query);
        if (normalized.Length < 2)
        {
            return [];
        }

        var maxResults = Math.Clamp(limit, 1, 20);
        var rows = await database.Songs
            .AsNoTracking()
            .Where(song =>
                song.Artist != null
                && MusicDbContext.SearchNormalize(song.Artist).Contains(normalized))
            .Select(song => new
            {
                song.Id,
                song.Artist,
                song.CoverSourceUrl,
                song.ExternalPopularity
            })
            .ToListAsync(cancellationToken);

        var grouped = new Dictionary<string, (string Name, int Count, Guid? CoverSongId, bool HasArt, long Popularity)>(
            StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var lead = PrimaryArtist(row.Artist);
            if (lead.Length == 0)
            {
                continue;
            }

            var key = MusicDbContext.SearchNormalize(lead);
            if (!key.Contains(normalized, StringComparison.Ordinal))
            {
                continue;
            }

            var hasArt = !string.IsNullOrWhiteSpace(row.CoverSourceUrl);
            var popularity = Math.Max(0, row.ExternalPopularity ?? 0);
            if (grouped.TryGetValue(key, out var existing))
            {
                var coverId = existing.HasArt ? existing.CoverSongId : (hasArt ? row.Id : existing.CoverSongId);
                grouped[key] = (
                    existing.Name,
                    existing.Count + 1,
                    coverId,
                    existing.HasArt || hasArt,
                    existing.Popularity + popularity);
            }
            else
            {
                grouped[key] = (lead, 1, row.Id, hasArt, popularity);
            }
        }

        return grouped
            .OrderBy(pair =>
                pair.Key == normalized ? 0 : pair.Key.StartsWith(normalized, StringComparison.Ordinal) ? 1 : 2)
            .ThenByDescending(pair => pair.Value.Count)
            .ThenByDescending(pair => pair.Value.Popularity)
            .ThenBy(pair => pair.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(pair => new ArtistSearchResult(
                pair.Value.Name,
                pair.Value.Count,
                pair.Value.CoverSongId,
                Popularity: pair.Value.Popularity))
            .ToArray();
    }

    public async Task<LibraryMeta> GetMetaAsync(
        int threshold,
        string? modeOverride = null,
        CancellationToken cancellationToken = default,
        Guid? userId = null)
    {
        var count = await database.Songs.CountAsync(cancellationToken);
        var version = await BuildVersionAsync(count, cancellationToken);
        var mode = modeOverride?.Trim().ToLowerInvariant() switch
        {
            "paged" => "paged",
            "full" => "full",
            _ => count > threshold ? "paged" : "full",
        };
        if (userId is not { } uid)
        {
            return new LibraryMeta(count, version, mode, threshold);
        }

        var liked = await StampAsync(
            database.LikedSongs.AsNoTracking().Where(like => like.UserId == uid),
            like => like.LikedAt,
            cancellationToken);
        var ratings = await StampAsync(
            database.SongRatings.AsNoTracking().Where(rating => rating.UserId == uid),
            rating => rating.RatedAt,
            cancellationToken);
        var playlists = await BuildPlaylistsVersionAsync(uid, cancellationToken);
        var messages = await BuildMessagesVersionAsync(uid, cancellationToken);
        var profile = await BuildProfileVersionAsync(uid, cancellationToken);
        var home = await BuildHomeVersionAsync(uid, cancellationToken);
        var sharedPlaylists = await BuildSharedPlaylistsVersionAsync(uid, cancellationToken);
        return new LibraryMeta(
            count,
            version,
            mode,
            threshold,
            liked,
            ratings,
            playlists,
            messages,
            profile,
            home,
            sharedPlaylists);
    }

    private static async Task<string> StampAsync<T>(
        IQueryable<T> source,
        System.Linq.Expressions.Expression<Func<T, DateTimeOffset>> timestamp,
        CancellationToken cancellationToken)
    {
        var count = await source.CountAsync(cancellationToken);
        if (count == 0)
        {
            return "0";
        }

        var latest = await source.MaxAsync(timestamp, cancellationToken);
        return $"{count}-{latest.UtcTicks}";
    }

    private async Task<string> BuildPlaylistsVersionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var playlists = database.Playlists.AsNoTracking()
            .Where(playlist => playlist.UserId == userId
                || playlist.Members.Any(member => member.UserId == userId));
        var playlistVersion = await StampAsync(playlists, playlist => playlist.UpdatedAt, cancellationToken);
        var playlistIds = database.Playlists
            .Where(playlist => playlist.UserId == userId
                || playlist.Members.Any(member => member.UserId == userId))
            .Select(playlist => playlist.Id);
        var songs = await StampAsync(
            database.PlaylistSongs.AsNoTracking().Where(row => playlistIds.Contains(row.PlaylistId)),
            row => row.AddedAt,
            cancellationToken);
        var members = await StampAsync(
            database.PlaylistMembers.AsNoTracking().Where(member => playlistIds.Contains(member.PlaylistId)),
            member => member.AddedAt,
            cancellationToken);
        var smart = await StampAsync(
            database.UserSmartPlaylists.AsNoTracking().Where(item => item.UserId == userId),
            item => item.UpdatedAt,
            cancellationToken);
        var covers = await StampAsync(
            database.CollectionCovers.AsNoTracking()
                .Where(cover => cover.UserId == null || cover.UserId == userId),
            cover => cover.UpdatedAt,
            cancellationToken);
        return $"{playlistVersion}.{songs}.{members}.{smart}.{covers}";
    }

    private async Task<string> BuildMessagesVersionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var messages = database.DirectMessages.AsNoTracking()
            .Where(message => message.SenderId == userId || message.RecipientId == userId);
        var stamp = await StampAsync(messages, message => message.CreatedAt, cancellationToken);
        var unread = await database.DirectMessages.AsNoTracking()
            .CountAsync(message => message.RecipientId == userId && message.ReadAt == null, cancellationToken);
        return $"{stamp}.{unread}";
    }

    private async Task<string> BuildProfileVersionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var account = await database.Users.AsNoTracking()
            .Where(item => item.Id == userId)
            .Select(item => new
            {
                item.Username,
                item.Email,
                item.Role,
                item.AvatarContentType,
                item.AvatarData,
                item.ListenBrainzToken,
                item.TasteGenresJson,
                item.TasteOriginsJson,
                item.TasteArtistsJson,
                item.TasteConfigured
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (account is null)
        {
            return "0";
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string? value)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(value ?? string.Empty);
            hash.AppendData(bytes);
            hash.AppendData([0]);
        }

        Add(account.Username);
        Add(account.Email);
        Add(account.Role);
        Add(account.AvatarContentType);
        if (account.AvatarData is { Length: > 0 } avatar)
        {
            hash.AppendData(BitConverter.GetBytes(avatar.Length));
            hash.AppendData(avatar);
        }
        Add(account.ListenBrainzToken);
        Add(account.TasteGenresJson);
        Add(account.TasteOriginsJson);
        Add(account.TasteArtistsJson);
        Add(account.TasteConfigured ? "1" : "0");
        var voice = await database.UserRadioVoices.AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => new { item.UpdatedAt, item.UseCustom })
            .SingleOrDefaultAsync(cancellationToken);
        Add(voice is null ? null : $"{voice.UpdatedAt.UtcTicks}-{voice.UseCustom}");
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private async Task<string> BuildHomeVersionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var plays = await StampAsync(
            database.PlayEvents.AsNoTracking().Where(play => play.UserId == userId),
            play => play.PlayedAt,
            cancellationToken);
        var feedback = await StampAsync(
            database.RecommendationFeedback.AsNoTracking().Where(item => item.UserId == userId),
            item => item.CreatedAt,
            cancellationToken);
        var blocked = await StampAsync(
            database.BlockedArtists.AsNoTracking().Where(item => item.UserId == userId),
            item => item.CreatedAt,
            cancellationToken);
        return $"{plays}.{feedback}.{blocked}";
    }

    private async Task<string> BuildSharedPlaylistsVersionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var shared = await StampAsync(
            database.SharedPlaylists.AsNoTracking(),
            item => item.SyncedAt,
            cancellationToken);
        var imports = await database.SharedPlaylistImports.AsNoTracking()
            .CountAsync(item => item.UserId == userId, cancellationToken);
        var dismissals = await database.SharedPlaylistDismissals.AsNoTracking()
            .CountAsync(item => item.UserId == userId, cancellationToken);
        return $"{shared}.{imports}.{dismissals}";
    }

    private async Task<string> BuildVersionAsync(int count, CancellationToken cancellationToken)
    {
        if (count == 0)
        {
            return "0";
        }

        var latestIndexed = await database.Songs.MaxAsync(song => song.IndexedAt, cancellationToken);
        var latestModified = await database.Songs.MaxAsync(song => song.ModifiedAt, cancellationToken);
        var latestMetadataEdit = await database.Songs.MaxAsync(song => song.MetadataUpdatedAt, cancellationToken);
        return $"{count}-{latestIndexed.UtcTicks}-{latestModified.UtcTicks}-{latestMetadataEdit?.UtcTicks ?? 0}";
    }

    public async Task<PagedSongs> QueryAsync(
        LibrarySongsQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var source = database.Songs.AsNoTracking().AsQueryable();
        source = ApplyTextFilters(source, query.Search);
        if (!string.IsNullOrWhiteSpace(query.Artist))
        {
            source = ApplyArtistFilter(source, query.Artist);
        }
        source = ApplyAlbumFilter(source, query.Album);

        var total = await source.CountAsync(cancellationToken);
        var offset = (long)(page - 1) * pageSize;
        var hasMore = offset + pageSize < total;
        if (offset >= total)
        {
            return new PagedSongs([], total, page, pageSize, false);
        }

        var ordered = ApplyOrder(source, query.Sort, query.Direction);
        var songs = await ordered
            .Skip((int)offset)
            .Take(pageSize)
            .ToArrayAsync(cancellationToken);
        return new PagedSongs(songs, total, page, pageSize, hasMore);
    }

    public async Task<PagedSongs> QueryLikedAsync(
        Guid userId,
        LibrarySongsQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var likes = database.LikedSongs
            .AsNoTracking()
            .Where(like => like.UserId == userId);
        var tracks = ApplyTextFilters(likes.Select(like => like.Song), query.Search);
        tracks = ApplyArtistFilter(tracks, query.Artist);
        tracks = ApplyAlbumFilter(tracks, query.Album);
        var total = await tracks.CountAsync(cancellationToken);
        var offset = (long)(page - 1) * pageSize;
        var hasMore = offset + pageSize < total;
        if (offset >= total)
        {
            return new PagedSongs([], total, page, pageSize, false);
        }

        Song[] songs;
        if (string.IsNullOrWhiteSpace(query.Sort))
        {
            var ascending = string.Equals(query.Direction, "asc", StringComparison.OrdinalIgnoreCase);
            var matchingLikes = likes.Where(like => tracks.Any(song => song.Id == like.SongId));
            songs = await (ascending
                    ? matchingLikes
                        .OrderBy(like => like.LikedAt)
                        .ThenBy(like => like.Song.Title)
                        .ThenBy(like => like.Song.Id)
                    : matchingLikes
                        .OrderByDescending(like => like.LikedAt)
                        .ThenBy(like => like.Song.Title)
                        .ThenBy(like => like.Song.Id))
                .Select(like => like.Song)
                .Skip((int)offset)
                .Take(pageSize)
                .ToArrayAsync(cancellationToken);
        }
        else
        {
            songs = await ApplyOrder(tracks, query.Sort, query.Direction)
                .Skip((int)offset)
                .Take(pageSize)
                .ToArrayAsync(cancellationToken);
        }
        return new PagedSongs(songs, total, page, pageSize, hasMore);
    }

    private IQueryable<Song> ApplyTextFilters(IQueryable<Song> source, string? search)
    {
        foreach (var token in SearchTokens(search))
        {
            var value = token;
            if (libraryRoot is null)
            {
                source = source.Where(song =>
                    MusicDbContext.SearchNormalize(song.Title).Contains(value)
                    || (song.Artist != null
                        && MusicDbContext.SearchNormalize(song.Artist).Contains(value))
                    || (song.Album != null
                        && MusicDbContext.SearchNormalize(song.Album).Contains(value))
                    || (song.Genre != null
                        && MusicDbContext.SearchNormalize(song.Genre).Contains(value))
                    || (song.Format != null
                        && MusicDbContext.SearchNormalize(song.Format).Contains(value))
                    || MusicDbContext.SearchNormalize(song.FilePath).Contains(value));
            }
            else
            {
                // Search only the part below the library root. Matching the full
                // path lets a common root folder name like "music" match every
                // song when the client switches to server-side paging/search.
                var prefix = libraryRoot + Path.DirectorySeparatorChar;
                var start = prefix.Length;
                source = source.Where(song =>
                    MusicDbContext.SearchNormalize(song.Title).Contains(value)
                    || (song.Artist != null
                        && MusicDbContext.SearchNormalize(song.Artist).Contains(value))
                    || (song.Album != null
                        && MusicDbContext.SearchNormalize(song.Album).Contains(value))
                    || (song.Genre != null
                        && MusicDbContext.SearchNormalize(song.Genre).Contains(value))
                    || (song.Format != null
                        && MusicDbContext.SearchNormalize(song.Format).Contains(value))
                    || (song.FilePath.StartsWith(prefix)
                        && MusicDbContext.SearchNormalize(song.FilePath.Substring(start))
                            .Contains(value)));
            }
        }
        return source;
    }

    private static IQueryable<Song> ApplyAlbumFilter(IQueryable<Song> source, string? albumFilter)
    {
        var raw = albumFilter?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return source;
        }

        var normalized = MusicDbContext.SearchNormalize(raw);
        if (normalized.Length == 0)
        {
            // Albums whose whole name is punctuation ("+", "÷", "?") normalize
            // to ""; Contains("") would match every album instead of this one.
            var exact = MusicDbContext.Unaccent(raw).Trim().ToLowerInvariant();
            return source.Where(song =>
                song.Album != null
                && MusicDbContext.Unaccent(song.Album).Trim().ToLower() == exact);
        }

        return source.Where(song =>
            song.Album != null
            && MusicDbContext.SearchNormalize(song.Album).Contains(normalized));
    }

    private static IQueryable<Song> ApplyArtistFilter(IQueryable<Song> source, string? artistFilter)
    {
        if (string.IsNullOrWhiteSpace(artistFilter))
        {
            return source;
        }

        var artist = MusicDbContext.Unaccent(artistFilter).Trim().ToLowerInvariant();
        if (artist.Length == 0)
        {
            return source;
        }

        // The artist sheet belongs to the lead act. Matching "contains" would
        // both pull in guests and make a short name match unrelated credits;
        // an exact credit or one followed by a feature/co-credit separator is
        // enough, and the clients still verify the lead artist before showing it.
        return source.Where(song =>
            song.Artist != null
            && (MusicDbContext.Unaccent(song.Artist).Trim().ToLower() == artist
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + ",")
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + " ,")
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + ";")
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + " ;")
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + " feat")
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + " ft")
                || MusicDbContext.Unaccent(song.Artist).Trim().ToLower().StartsWith(artist + " with")));
    }

    private static IQueryable<Song> ApplyOrder(
        IQueryable<Song> source,
        string? sort,
        string? direction)
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        return sort?.Trim().ToLowerInvariant() switch
        {
            "album" => descending
                ? source.OrderByDescending(song => song.Album ?? "")
                    .ThenByDescending(song => song.Title)
                    .ThenByDescending(song => song.Id)
                : source.OrderBy(song => song.Album ?? "")
                    .ThenBy(song => song.Title)
                    .ThenBy(song => song.Id),
            "added" => descending
                ? source.OrderByDescending(song => song.IndexedAt).ThenByDescending(song => song.Id)
                : source.OrderBy(song => song.IndexedAt).ThenBy(song => song.Id),
            "artist" => descending
                ? source.OrderByDescending(song => song.Artist ?? "")
                    .ThenByDescending(song => song.Title)
                    .ThenByDescending(song => song.Id)
                : source.OrderBy(song => song.Artist ?? "")
                    .ThenBy(song => song.Title)
                    .ThenBy(song => song.Id),
            "popularity" => descending
                ? source.OrderByDescending(song => song.ExternalPopularity ?? -1)
                    .ThenBy(song => song.Title)
                    .ThenBy(song => song.Id)
                : source.OrderBy(song => song.ExternalPopularity ?? -1)
                    .ThenBy(song => song.Title)
                    .ThenBy(song => song.Id),
            _ => descending
                ? source.OrderByDescending(song => song.Title)
                    .ThenByDescending(song => song.Artist ?? "")
                    .ThenByDescending(song => song.Id)
                : source.OrderBy(song => song.Title)
                    .ThenBy(song => song.Artist ?? "")
                    .ThenBy(song => song.Id),
        };
    }

    public static string[] SearchTokens(string? search)
    {
        var normalized = MusicDbContext.SearchNormalize(search);
        if (normalized.Length == 0)
        {
            return [];
        }

        return normalized
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .ToArray();
    }
}
