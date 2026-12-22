using System.Text;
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
public sealed class LibraryQueryService(MusicDbContext database)
{
    public const int DefaultPagedThreshold = 20000;
    public const int MaxPageSize = 200;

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
            var artist = query.Artist.Trim().ToLowerInvariant();
            source = source.Where(song =>
                song.Artist != null && song.Artist.ToLower().Contains(artist));
        }
        if (!string.IsNullOrWhiteSpace(query.Album))
        {
            var album = query.Album.Trim().ToLowerInvariant();
            source = source.Where(song =>
                song.Album != null && song.Album.ToLower().Contains(album));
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

    private static IQueryable<Song> ApplyTextFilters(IQueryable<Song> source, string? search)
    {
        foreach (var token in SearchTokens(search))
        {
            var value = token;
            source = source.Where(song =>
                song.Title.ToLower().Contains(value)
                || (song.Artist != null && song.Artist.ToLower().Contains(value))
                || (song.Album != null && song.Album.ToLower().Contains(value))
                || (song.Genre != null && song.Genre.ToLower().Contains(value))
                || song.FilePath.ToLower().Contains(value)
                || (song.Format != null && song.Format.ToLower().Contains(value)));
        }
        return source;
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
        foreach (var character in search.Trim().ToLowerInvariant())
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
