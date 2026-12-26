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
    int Threshold);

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
        var normalized = MusicDbContext.Unaccent(query).Trim().ToLowerInvariant();
        if (normalized.Length < 2)
        {
            return [];
        }

        var maxResults = Math.Clamp(limit, 1, 20);
        var rows = await database.Songs
            .AsNoTracking()
            .Where(song =>
                song.Artist != null
                && MusicDbContext.Unaccent(song.Artist).ToLower().Contains(normalized))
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

            var key = MusicDbContext.Unaccent(lead).ToLowerInvariant();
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
        CancellationToken cancellationToken = default)
    {
        var count = await database.Songs.CountAsync(cancellationToken);
        var version = await BuildVersionAsync(count, cancellationToken);
        var mode = modeOverride?.Trim().ToLowerInvariant() switch
        {
            "paged" => "paged",
            "full" => "full",
            _ => count > threshold ? "paged" : "full",
        };
        return new LibraryMeta(count, version, mode, threshold);
    }

    private async Task<string> BuildVersionAsync(int count, CancellationToken cancellationToken)
    {
        if (count == 0)
        {
            return "0";
        }

        var latestIndexed = await database.Songs.MaxAsync(song => song.IndexedAt, cancellationToken);
        var latestModified = await database.Songs.MaxAsync(song => song.ModifiedAt, cancellationToken);
        return $"{count}-{latestIndexed.UtcTicks}-{latestModified.UtcTicks}";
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
        if (!string.IsNullOrWhiteSpace(query.Album))
        {
            var album = MusicDbContext.Unaccent(query.Album).Trim().ToLowerInvariant();
            source = source.Where(song =>
                song.Album != null
                && MusicDbContext.Unaccent(song.Album).ToLower().Contains(album));
        }

        var total = await source.CountAsync(cancellationToken);
        var ordered = ApplyOrder(source, query.Sort, query.Direction);
        var songs = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArrayAsync(cancellationToken);
        return new PagedSongs(songs, total, page, pageSize, page * pageSize < total);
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
        var total = await tracks.CountAsync(cancellationToken);

        var songs = string.IsNullOrWhiteSpace(query.Sort)
            ? await likes
                .Where(like => tracks.Any(song => song.Id == like.SongId))
                .OrderByDescending(like => like.LikedAt)
                .ThenBy(like => like.Song.Title)
                .ThenBy(like => like.Song.Id)
                .Select(like => like.Song)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToArrayAsync(cancellationToken)
            : await ApplyOrder(tracks, query.Sort, query.Direction)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToArrayAsync(cancellationToken);
        return new PagedSongs(songs, total, page, pageSize, page * pageSize < total);
    }

    private IQueryable<Song> ApplyTextFilters(IQueryable<Song> source, string? search)
    {
        foreach (var token in SearchTokens(search))
        {
            var value = token;
            if (libraryRoot is null)
            {
                source = source.Where(song =>
                    MusicDbContext.Unaccent(song.Title).ToLower().Contains(value)
                    || (song.Artist != null
                        && MusicDbContext.Unaccent(song.Artist).ToLower().Contains(value))
                    || (song.Album != null
                        && MusicDbContext.Unaccent(song.Album).ToLower().Contains(value))
                    || (song.Genre != null
                        && MusicDbContext.Unaccent(song.Genre).ToLower().Contains(value))
                    || (song.Format != null
                        && MusicDbContext.Unaccent(song.Format).ToLower().Contains(value))
                    || MusicDbContext.Unaccent(song.FilePath).ToLower().Contains(value));
            }
            else
            {
                // Search only the part below the library root. Matching the full
                // path lets a common root folder name like "music" match every
                // song when the client switches to server-side paging/search.
                var prefix = libraryRoot + Path.DirectorySeparatorChar;
                var start = prefix.Length;
                source = source.Where(song =>
                    MusicDbContext.Unaccent(song.Title).ToLower().Contains(value)
                    || (song.Artist != null
                        && MusicDbContext.Unaccent(song.Artist).ToLower().Contains(value))
                    || (song.Album != null
                        && MusicDbContext.Unaccent(song.Album).ToLower().Contains(value))
                    || (song.Genre != null
                        && MusicDbContext.Unaccent(song.Genre).ToLower().Contains(value))
                    || (song.Format != null
                        && MusicDbContext.Unaccent(song.Format).ToLower().Contains(value))
                    || (song.FilePath.StartsWith(prefix)
                        && MusicDbContext.Unaccent(song.FilePath.Substring(start))
                            .ToLower()
                            .Contains(value)));
            }
        }
        return source;
    }

    private static IQueryable<Song> ApplyArtistFilter(IQueryable<Song> source, string artistFilter)
    {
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
                    .ThenByDescending(song => song.Title)
                    .ThenByDescending(song => song.Id)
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
        if (string.IsNullOrWhiteSpace(search))
        {
            return [];
        }

        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var character in MusicDbContext.Unaccent(search).Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(character))
            {
                current.Append(character);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }
        return tokens.Distinct().ToArray();
    }
}
