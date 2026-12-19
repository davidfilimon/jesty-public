using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Computed collections built from the listening log, likes and ratings. They
/// are never stored: each request runs a query over the current data, so a smart
/// playlist is always up to date without a background job.
/// </summary>
public static class SmartPlaylists
{
    public const string RecentlyAdded = "recently-added";
    public const string RecentlyPlayed = "recently-played";
    public const string OnRepeat = "on-repeat";
    public const string ForgottenFavourites = "forgotten-favourites";
    public const string TopRated = "top-rated";
    public const string NeverPlayed = "never-played";

    public sealed record Definition(string Id, string Name, string Description);

    public static readonly Definition[] All =
    [
        new(RecentlyAdded, "Recently added", "The newest songs added to the library."),
        new(RecentlyPlayed, "Recently played", "Songs you listened to the most recently."),
        new(OnRepeat, "On repeat", "Songs you played most in the last 30 days."),
        new(ForgottenFavourites, "Forgotten favourites", "Liked or highly rated songs you have not played in 60 days."),
        new(TopRated, "Top rated", "Songs you gave four or five stars."),
        new(NeverPlayed, "Never played", "Library songs you have not played yet.")
    ];

    public static bool IsKnown(string id) =>
        All.Any(definition => string.Equals(definition.Id, id, StringComparison.Ordinal));
}

public sealed class SmartPlaylistService(MusicDbContext database)
{
    private const int Limit = 50;

    public async Task<SmartPlaylistSummary[]> GetSummariesAsync(
        Guid userId,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var summaries = new List<SmartPlaylistSummary>(SmartPlaylists.All.Length);
        foreach (var definition in SmartPlaylists.All)
        {
            var detail = await GetAsync(userId, definition.Id, now, cancellationToken);
            summaries.Add(new SmartPlaylistSummary(
                definition.Id,
                definition.Name,
                definition.Description,
                detail?.Songs.Length ?? 0));
        }

        return summaries.ToArray();
    }

    public async Task<SmartPlaylistDetails?> GetAsync(
        Guid userId,
        string id,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var definition = SmartPlaylists.All.FirstOrDefault(item =>
            string.Equals(item.Id, id, StringComparison.Ordinal));
        if (definition is null)
        {
            return null;
        }

        var reference = now ?? DateTimeOffset.UtcNow;
        // Artists the listener blocked ("Not for me") stay out of every smart
        // playlist, just like they stay out of the Home shelf and the radio.
        var blocked = await BlockedArtistFilter.LoadAsync(database, userId, cancellationToken);
        var songs = definition.Id switch
        {
            SmartPlaylists.RecentlyAdded => await RecentlyAddedAsync(blocked, cancellationToken),
            SmartPlaylists.RecentlyPlayed => await RecentlyPlayedAsync(userId, blocked, cancellationToken),
            SmartPlaylists.OnRepeat => await OnRepeatAsync(userId, reference, blocked, cancellationToken),
            SmartPlaylists.ForgottenFavourites => await ForgottenFavouritesAsync(userId, reference, blocked, cancellationToken),
            SmartPlaylists.TopRated => await TopRatedAsync(userId, blocked, cancellationToken),
            SmartPlaylists.NeverPlayed => await NeverPlayedAsync(userId, blocked, cancellationToken),
            _ => []
        };
        return new SmartPlaylistDetails(definition.Id, definition.Name, definition.Description, songs);
    }

    private Task<Domain.Song[]> RecentlyAddedAsync(
        HashSet<string>? blocked,
        CancellationToken cancellationToken) =>
        TakeUnblockedAsync(
            database.Songs
                .AsNoTracking()
                .OrderByDescending(song => song.IndexedAt)
                .ThenBy(song => song.Title),
            blocked,
            cancellationToken);

    private Task<Domain.Song[]> RecentlyPlayedAsync(
        Guid userId,
        HashSet<string>? blocked,
        CancellationToken cancellationToken)
    {
        var ordered = database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId)
            .GroupBy(play => play.SongId)
            .Select(group => new { SongId = group.Key, LastPlayedAt = group.Max(play => play.PlayedAt) })
            .OrderByDescending(item => item.LastPlayedAt)
            .Select(item => item.SongId);
        return LoadOrderedSongsAsync(ordered, blocked, cancellationToken);
    }

    private Task<Domain.Song[]> OnRepeatAsync(
        Guid userId,
        DateTimeOffset now,
        HashSet<string>? blocked,
        CancellationToken cancellationToken)
    {
        var since = now.AddDays(-30);
        var ordered = database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.PlayedAt >= since)
            .GroupBy(play => play.SongId)
            .Select(group => new
            {
                SongId = group.Key,
                Plays = group.Count(),
                LastPlayedAt = group.Max(play => play.PlayedAt)
            })
            .OrderByDescending(item => item.Plays)
            .ThenByDescending(item => item.LastPlayedAt)
            .Select(item => item.SongId);
        return LoadOrderedSongsAsync(ordered, blocked, cancellationToken);
    }

    private Task<Domain.Song[]> ForgottenFavouritesAsync(
        Guid userId,
        DateTimeOffset now,
        HashSet<string>? blocked,
        CancellationToken cancellationToken)
    {
        var cutoff = now.AddDays(-60);
        var recent = database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.PlayedAt >= cutoff)
            .Select(play => play.SongId);
        var liked = database.LikedSongs
            .AsNoTracking()
            .Where(like => like.UserId == userId)
            .Select(like => new { like.SongId, At = like.LikedAt });
        var rated = database.SongRatings
            .AsNoTracking()
            .Where(rating => rating.UserId == userId && rating.Rating >= 4)
            .Select(rating => new { rating.SongId, At = rating.RatedAt });
        var ordered = liked
            .Concat(rated)
            .Where(item => !recent.Contains(item.SongId))
            .GroupBy(item => item.SongId)
            .Select(group => new { SongId = group.Key, At = group.Max(item => item.At) })
            .OrderByDescending(item => item.At)
            .Select(item => item.SongId);
        return LoadOrderedSongsAsync(ordered, blocked, cancellationToken);
    }

    private Task<Domain.Song[]> TopRatedAsync(
        Guid userId,
        HashSet<string>? blocked,
        CancellationToken cancellationToken)
    {
        var ordered = database.SongRatings
            .AsNoTracking()
            .Where(rating => rating.UserId == userId && rating.Rating >= 4)
            .OrderByDescending(rating => rating.Rating)
            .ThenByDescending(rating => rating.RatedAt)
            .Select(rating => rating.SongId);
        return LoadOrderedSongsAsync(ordered, blocked, cancellationToken);
    }

    private Task<Domain.Song[]> NeverPlayedAsync(
        Guid userId,
        HashSet<string>? blocked,
        CancellationToken cancellationToken) =>
        TakeUnblockedAsync(
            database.Songs
                .AsNoTracking()
                .Where(song => !database.PlayEvents.Any(play =>
                    play.UserId == userId && play.SongId == song.Id))
                .OrderByDescending(song => song.IndexedAt)
                .ThenBy(song => song.Title),
            blocked,
            cancellationToken);

    /// <summary>
    /// Takes up to <see cref="Limit"/> songs from an ordered query, skipping tracks
    /// whose artist the listener blocked. Pages through the query so top results
    /// lost to blocked artists are backfilled instead of shrinking the playlist.
    /// </summary>
    private static async Task<Domain.Song[]> TakeUnblockedAsync(
        IQueryable<Domain.Song> query,
        HashSet<string>? blocked,
        CancellationToken cancellationToken)
    {
        if (blocked is null || blocked.Count == 0)
        {
            return await query.Take(Limit).ToArrayAsync(cancellationToken);
        }

        const int pageSize = 100;
        var result = new List<Domain.Song>(Limit);
        var skip = 0;
        while (result.Count < Limit)
        {
            var page = await query.Skip(skip).Take(pageSize).ToArrayAsync(cancellationToken);
            if (page.Length == 0)
            {
                break;
            }

            foreach (var song in page)
            {
                if (BlockedArtistFilter.IsBlocked(song.Artist, blocked))
                {
                    continue;
                }

                result.Add(song);
                if (result.Count == Limit)
                {
                    break;
                }
            }

            if (page.Length < pageSize)
            {
                break;
            }

            skip += pageSize;
        }

        return result.ToArray();
    }

    private async Task<Domain.Song[]> LoadOrderedSongsAsync(
        IQueryable<Guid> orderedIds,
        HashSet<string>? blocked,
        CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var hasBlocked = blocked is { Count: > 0 };
        if (!hasBlocked)
        {
            var ids = await orderedIds.Take(Limit).ToListAsync(cancellationToken);
            if (ids.Count == 0)
            {
                return [];
            }

            var songs = await database.Songs
                .AsNoTracking()
                .Where(song => ids.Contains(song.Id))
                .ToDictionaryAsync(song => song.Id, cancellationToken);
            return ids
                .Where(id => songs.ContainsKey(id))
                .Select(id => songs[id])
                .ToArray();
        }

        var result = new List<Domain.Song>(Limit);
        var skip = 0;
        while (result.Count < Limit)
        {
            var page = await orderedIds.Skip(skip).Take(pageSize).ToListAsync(cancellationToken);
            if (page.Count == 0)
            {
                break;
            }

            var songs = await database.Songs
                .AsNoTracking()
                .Where(song => page.Contains(song.Id))
                .ToDictionaryAsync(song => song.Id, cancellationToken);
            foreach (var id in page)
            {
                if (!songs.TryGetValue(id, out var song)
                    || BlockedArtistFilter.IsBlocked(song.Artist, blocked))
                {
                    continue;
                }

                result.Add(song);
                if (result.Count == Limit)
                {
                    break;
                }
            }

            if (page.Count < pageSize)
            {
                break;
            }

            skip += pageSize;
        }

        return result.ToArray();
    }
}
