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
        var songs = definition.Id switch
        {
            SmartPlaylists.RecentlyAdded => await RecentlyAddedAsync(cancellationToken),
            SmartPlaylists.RecentlyPlayed => await RecentlyPlayedAsync(userId, cancellationToken),
            SmartPlaylists.OnRepeat => await OnRepeatAsync(userId, reference, cancellationToken),
            SmartPlaylists.ForgottenFavourites => await ForgottenFavouritesAsync(userId, reference, cancellationToken),
            SmartPlaylists.TopRated => await TopRatedAsync(userId, cancellationToken),
            SmartPlaylists.NeverPlayed => await NeverPlayedAsync(userId, cancellationToken),
            _ => []
        };
        return new SmartPlaylistDetails(definition.Id, definition.Name, definition.Description, songs);
    }

    private Task<Domain.Song[]> RecentlyAddedAsync(CancellationToken cancellationToken) =>
        database.Songs
            .AsNoTracking()
            .OrderByDescending(song => song.IndexedAt)
            .ThenBy(song => song.Title)
            .Take(Limit)
            .ToArrayAsync(cancellationToken);

    private async Task<Domain.Song[]> RecentlyPlayedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var ordered = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId)
            .GroupBy(play => play.SongId)
            .Select(group => new { SongId = group.Key, LastPlayedAt = group.Max(play => play.PlayedAt) })
            .OrderByDescending(item => item.LastPlayedAt)
            .Take(Limit)
            .ToListAsync(cancellationToken);
        return await LoadInOrderAsync(ordered.Select(item => item.SongId), cancellationToken);
    }

    private async Task<Domain.Song[]> OnRepeatAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var since = now.AddDays(-30);
        var ordered = await database.PlayEvents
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
            .Take(Limit)
            .ToListAsync(cancellationToken);
        return await LoadInOrderAsync(ordered.Select(item => item.SongId), cancellationToken);
    }

    private async Task<Domain.Song[]> ForgottenFavouritesAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var liked = await database.LikedSongs
            .AsNoTracking()
            .Where(like => like.UserId == userId)
            .Select(like => new { like.SongId, At = like.LikedAt })
            .ToListAsync(cancellationToken);
        var rated = await database.SongRatings
            .AsNoTracking()
            .Where(rating => rating.UserId == userId && rating.Rating >= 4)
            .Select(rating => new { rating.SongId, At = rating.RatedAt })
            .ToListAsync(cancellationToken);
        var cutoff = now.AddDays(-60);
        var recent = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.PlayedAt >= cutoff)
            .Select(play => play.SongId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var recentIds = recent.ToHashSet();
        var ordered = liked
            .Concat(rated)
            .Where(item => !recentIds.Contains(item.SongId))
            .GroupBy(item => item.SongId)
            .Select(group => new { SongId = group.Key, At = group.Max(item => item.At) })
            .OrderByDescending(item => item.At)
            .Take(Limit)
            .Select(item => item.SongId);
        return await LoadInOrderAsync(ordered, cancellationToken);
    }

    private async Task<Domain.Song[]> TopRatedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var ordered = await database.SongRatings
            .AsNoTracking()
            .Where(rating => rating.UserId == userId && rating.Rating >= 4)
            .OrderByDescending(rating => rating.Rating)
            .ThenByDescending(rating => rating.RatedAt)
            .Take(Limit)
            .Select(rating => rating.SongId)
            .ToListAsync(cancellationToken);
        return await LoadInOrderAsync(ordered, cancellationToken);
    }

    private async Task<Domain.Song[]> NeverPlayedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var played = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId)
            .Select(play => play.SongId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var playedIds = played.ToHashSet();
        return await database.Songs
            .AsNoTracking()
            .Where(song => !playedIds.Contains(song.Id))
            .OrderByDescending(song => song.IndexedAt)
            .ThenBy(song => song.Title)
            .Take(Limit)
            .ToArrayAsync(cancellationToken);
    }

    private async Task<Domain.Song[]> LoadInOrderAsync(
        IEnumerable<Guid> orderedIds,
        CancellationToken cancellationToken)
    {
        var ids = orderedIds.ToList();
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
}
