using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Computed collections built from the listening log, likes and ratings. They
/// are never stored: each request runs a query over the current data, so a smart
/// playlist is always up to date without a background job. Listeners can also
/// store their own rule sets in <see cref="UserSmartPlaylist"/>.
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

public sealed class SmartPlaylistService(
    MusicDbContext database,
    TasteProfileService? tastes = null)
{
    private const int Limit = 50;
    private const int CustomLimit = 500;

    public async Task<SmartPlaylistSummary[]> GetSummariesAsync(
        Guid userId,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        var reference = now ?? DateTimeOffset.UtcNow;
        var blocked = await BlockedArtistFilter.LoadAsync(database, userId, cancellationToken);
        var taste = await LoadTasteAsync(userId, cancellationToken);
        var summaries = new List<SmartPlaylistSummary>(SmartPlaylists.All.Length);
        foreach (var definition in SmartPlaylists.All)
        {
            var songs = await EvaluateBuiltInAsync(
                userId,
                definition.Id,
                reference,
                blocked,
                taste,
                cancellationToken);
            summaries.Add(new SmartPlaylistSummary(
                definition.Id,
                definition.Name,
                definition.Description,
                songs.Length));
        }

        var custom = await database.UserSmartPlaylists
            .AsNoTracking()
            .Where(playlist => playlist.UserId == userId)
            .OrderBy(playlist => playlist.Name)
            .ThenBy(playlist => playlist.CreatedAt)
            .ToListAsync(cancellationToken);
        if (custom.Count > 0)
        {
            var parsed = custom
                .Select(playlist => (
                    Playlist: playlist,
                    Rules: TasteProfileService.DeserializeRules(playlist.RulesJson)))
                .ToArray();
            // Every custom playlist filters the same library and listener data, so
            // load them once for the whole request instead of once per playlist.
            var data = await LoadCustomPlaylistDataAsync(
                userId,
                parsed.Select(item => item.Rules),
                cancellationToken);
            foreach (var (playlist, rules) in parsed)
            {
                var songs = EvaluateCustom(rules, data, blocked, taste);
                summaries.Add(new SmartPlaylistSummary(
                    playlist.Id.ToString(),
                    playlist.Name,
                    DescribeRules(rules),
                    songs.Length,
                    Custom: true,
                    Rules: rules));
            }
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
        var blocked = await BlockedArtistFilter.LoadAsync(database, userId, cancellationToken);
        var taste = await LoadTasteAsync(userId, cancellationToken);
        if (definition is not null)
        {
            var reference = now ?? DateTimeOffset.UtcNow;
            var songs = await EvaluateBuiltInAsync(
                userId,
                definition.Id,
                reference,
                blocked,
                taste,
                cancellationToken);
            return new SmartPlaylistDetails(
                definition.Id,
                definition.Name,
                definition.Description,
                songs);
        }

        if (!Guid.TryParse(id, out var customId))
        {
            return null;
        }

        var playlist = await database.UserSmartPlaylists
            .AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.Id == customId && item.UserId == userId,
                cancellationToken);
        if (playlist is null)
        {
            return null;
        }

        var rules = TasteProfileService.DeserializeRules(playlist.RulesJson);
        var data = await LoadCustomPlaylistDataAsync(userId, [rules], cancellationToken);
        var customSongs = EvaluateCustom(rules, data, blocked, taste);
        return new SmartPlaylistDetails(
            playlist.Id.ToString(),
            playlist.Name,
            DescribeRules(rules),
            customSongs,
            Custom: true,
            Rules: rules);
    }

    public async Task<SmartPlaylistDetails?> CreateAsync(
        Guid userId,
        UserSmartPlaylistRequest request,
        CancellationToken cancellationToken = default)
    {
        var name = NormalizeName(request.Name);
        if (name is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var playlist = new UserSmartPlaylist
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            RulesJson = TasteProfileService.SerializeRules(
                TasteProfileService.NormalizeRules(request.Rules)),
            CreatedAt = now,
            UpdatedAt = now,
        };
        database.UserSmartPlaylists.Add(playlist);
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(userId, playlist.Id.ToString(), now, cancellationToken);
    }

    public async Task<SmartPlaylistDetails?> UpdateAsync(
        Guid userId,
        Guid id,
        UserSmartPlaylistRequest request,
        CancellationToken cancellationToken = default)
    {
        var name = NormalizeName(request.Name);
        if (name is null)
        {
            return null;
        }

        var playlist = await database.UserSmartPlaylists.FirstOrDefaultAsync(
            item => item.Id == id && item.UserId == userId,
            cancellationToken);
        if (playlist is null)
        {
            return null;
        }

        playlist.Name = name;
        playlist.RulesJson = TasteProfileService.SerializeRules(
            TasteProfileService.NormalizeRules(request.Rules));
        playlist.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(userId, playlist.Id.ToString(), playlist.UpdatedAt, cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.UserSmartPlaylists.FirstOrDefaultAsync(
            item => item.Id == id && item.UserId == userId,
            cancellationToken);
        if (playlist is null)
        {
            return false;
        }

        database.UserSmartPlaylists.Remove(playlist);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<UserTasteProfile> LoadTasteAsync(
        Guid userId,
        CancellationToken cancellationToken) =>
        tastes is null
            ? UserTasteProfile.Empty
            : await tastes.LoadAsync(userId, cancellationToken);

    private async Task<Domain.Song[]> EvaluateBuiltInAsync(
        Guid userId,
        string id,
        DateTimeOffset reference,
        HashSet<string>? blocked,
        UserTasteProfile taste,
        CancellationToken cancellationToken) =>
        id switch
        {
            SmartPlaylists.RecentlyAdded => await RecentlyAddedAsync(blocked, taste, cancellationToken),
            SmartPlaylists.RecentlyPlayed => await RecentlyPlayedAsync(userId, blocked, taste, cancellationToken),
            SmartPlaylists.OnRepeat => await OnRepeatAsync(userId, reference, blocked, taste, cancellationToken),
            SmartPlaylists.ForgottenFavourites => await ForgottenFavouritesAsync(userId, reference, blocked, taste, cancellationToken),
            SmartPlaylists.TopRated => await TopRatedAsync(userId, blocked, taste, cancellationToken),
            SmartPlaylists.NeverPlayed => await NeverPlayedAsync(userId, blocked, taste, cancellationToken),
            _ => []
        };

    private sealed record CustomPlaylistData(
        Domain.Song[] Songs,
        HashSet<Guid> Liked,
        Dictionary<Guid, int> Ratings,
        HashSet<Guid> Played);

    private async Task<CustomPlaylistData> LoadCustomPlaylistDataAsync(
        Guid userId,
        IEnumerable<SmartPlaylistRules> ruleSets,
        CancellationToken cancellationToken)
    {
        var rules = ruleSets.ToArray();
        var songs = await database.Songs.AsNoTracking().ToArrayAsync(cancellationToken);
        var needsLiked = rules.Any(rule => rule.LikedOnly);
        var needsRatings = rules.Any(rule =>
            rule.MinRating is not null
            || string.Equals(rule.Sort, "rating", StringComparison.Ordinal));
        var needsPlayed = rules.Any(rule => rule.UnplayedOnly);
        HashSet<Guid> liked = needsLiked
            ? (await database.LikedSongs
                .AsNoTracking()
                .Where(like => like.UserId == userId)
                .Select(like => like.SongId)
                .ToArrayAsync(cancellationToken)).ToHashSet()
            : [];
        Dictionary<Guid, int> ratings = needsRatings
            ? await database.SongRatings
                .AsNoTracking()
                .Where(rating => rating.UserId == userId)
                .ToDictionaryAsync(rating => rating.SongId, rating => rating.Rating, cancellationToken)
            : [];
        HashSet<Guid> played = needsPlayed
            ? (await database.PlayEvents
                .AsNoTracking()
                .Where(play => play.UserId == userId)
                .Select(play => play.SongId)
                .ToArrayAsync(cancellationToken)).ToHashSet()
            : [];
        return new CustomPlaylistData(songs, liked, ratings, played);
    }

    private static Domain.Song[] EvaluateCustom(
        SmartPlaylistRules rules,
        CustomPlaylistData data,
        HashSet<string>? blocked,
        UserTasteProfile taste)
    {
        IEnumerable<Domain.Song> filtered = data.Songs.Where(song =>
            !BlockedArtistFilter.IsBlocked(song.Artist, blocked)
            && TasteProfileService.Matches(song, taste)
            && TasteProfileService.MatchesGenre(song, rules.Genres)
            && TasteProfileService.MatchesOrigin(song, rules.Origins)
            && TasteProfileService.MatchesArtist(song, rules.Artists));
        if (rules.YearFrom is { } yearFrom)
        {
            filtered = filtered.Where(song => song.Year is { } year && year >= yearFrom);
        }

        if (rules.YearTo is { } yearTo)
        {
            filtered = filtered.Where(song => song.Year is { } year && year <= yearTo);
        }

        if (rules.MinRating is { } minRating)
        {
            filtered = filtered.Where(song =>
                data.Ratings.TryGetValue(song.Id, out var rating) && rating >= minRating);
        }

        if (rules.LikedOnly)
        {
            filtered = filtered.Where(song => data.Liked.Contains(song.Id));
        }

        if (rules.UnplayedOnly)
        {
            filtered = filtered.Where(song => !data.Played.Contains(song.Id));
        }

        filtered = rules.Sort switch
        {
            "title" => filtered
                .OrderBy(song => song.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(song => song.Artist, StringComparer.OrdinalIgnoreCase),
            "artist" => filtered
                .OrderBy(song => song.Artist ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase),
            "year" => filtered
                .OrderByDescending(song => song.Year ?? 0)
                .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase),
            "rating" => filtered
                .OrderByDescending(song => data.Ratings.GetValueOrDefault(song.Id))
                .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase),
            _ => filtered
                .OrderByDescending(song => song.IndexedAt)
                .ThenBy(song => song.Title, StringComparer.OrdinalIgnoreCase),
        };
        return filtered.Take(CustomLimit).ToArray();
    }

    private static string? NormalizeName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > 100 ? trimmed[..100] : trimmed;
    }

    private static string DescribeRules(SmartPlaylistRules rules)
    {
        var parts = new List<string>();
        if (rules.Genres is { Count: > 0 })
        {
            parts.Add(string.Join(", ", rules.Genres.Take(3).Select(TasteProfileService.GenreLabel)));
        }

        if (rules.Origins is { Count: > 0 })
        {
            parts.Add(string.Join(", ", rules.Origins.Take(3).Select(TasteProfileService.OriginLabel)));
        }

        if (rules.Artists is { Count: > 0 })
        {
            parts.Add(rules.Artists.Count == 1
                ? rules.Artists[0]
                : $"{rules.Artists.Count} artists");
        }

        if (rules.YearFrom is { } from && rules.YearTo is { } to)
        {
            parts.Add($"{from}–{to}");
        }
        else if (rules.YearFrom is { } fromOnly)
        {
            parts.Add($"{fromOnly}+");
        }
        else if (rules.YearTo is { } toOnly)
        {
            parts.Add($"before {toOnly}");
        }

        if (rules.MinRating is { } minRating)
        {
            parts.Add($"{minRating}+ stars");
        }

        if (rules.LikedOnly)
        {
            parts.Add("liked");
        }

        if (rules.UnplayedOnly)
        {
            parts.Add("unplayed");
        }

        return parts.Count == 0
            ? "All songs in your library, kept up to date."
            : string.Join(" · ", parts);
    }

    private Task<Domain.Song[]> RecentlyAddedAsync(
        HashSet<string>? blocked,
        UserTasteProfile taste,
        CancellationToken cancellationToken) =>
        TakeUnblockedAsync(
            database.Songs
                .AsNoTracking()
                .OrderByDescending(song => song.IndexedAt)
                .ThenBy(song => song.Title),
            blocked,
            taste,
            cancellationToken);

    private Task<Domain.Song[]> RecentlyPlayedAsync(
        Guid userId,
        HashSet<string>? blocked,
        UserTasteProfile taste,
        CancellationToken cancellationToken)
    {
        var ordered = database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId)
            .GroupBy(play => play.SongId)
            .Select(group => new { SongId = group.Key, LastPlayedAt = group.Max(play => play.PlayedAt) })
            .OrderByDescending(item => item.LastPlayedAt)
            .Select(item => item.SongId);
        return LoadOrderedSongsAsync(ordered, blocked, taste, cancellationToken);
    }

    private Task<Domain.Song[]> OnRepeatAsync(
        Guid userId,
        DateTimeOffset now,
        HashSet<string>? blocked,
        UserTasteProfile taste,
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
        return LoadOrderedSongsAsync(ordered, blocked, taste, cancellationToken);
    }

    private Task<Domain.Song[]> ForgottenFavouritesAsync(
        Guid userId,
        DateTimeOffset now,
        HashSet<string>? blocked,
        UserTasteProfile taste,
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
        return LoadOrderedSongsAsync(ordered, blocked, taste, cancellationToken);
    }

    private Task<Domain.Song[]> TopRatedAsync(
        Guid userId,
        HashSet<string>? blocked,
        UserTasteProfile taste,
        CancellationToken cancellationToken)
    {
        var ordered = database.SongRatings
            .AsNoTracking()
            .Where(rating => rating.UserId == userId && rating.Rating >= 4)
            .OrderByDescending(rating => rating.Rating)
            .ThenByDescending(rating => rating.RatedAt)
            .Select(rating => rating.SongId);
        return LoadOrderedSongsAsync(ordered, blocked, taste, cancellationToken);
    }

    private Task<Domain.Song[]> NeverPlayedAsync(
        Guid userId,
        HashSet<string>? blocked,
        UserTasteProfile taste,
        CancellationToken cancellationToken) =>
        TakeUnblockedAsync(
            database.Songs
                .AsNoTracking()
                .Where(song => !database.PlayEvents.Any(play =>
                    play.UserId == userId && play.SongId == song.Id))
                .OrderByDescending(song => song.IndexedAt)
                .ThenBy(song => song.Title),
            blocked,
            taste,
            cancellationToken);

    /// <summary>
    /// Takes up to <see cref="Limit"/> songs from an ordered query, skipping tracks
    /// whose artist the listener blocked or that are outside their taste profile.
    /// Pages through the query so top results lost to those filters are backfilled
    /// instead of shrinking the playlist.
    /// </summary>
    private static async Task<Domain.Song[]> TakeUnblockedAsync(
        IQueryable<Domain.Song> query,
        HashSet<string>? blocked,
        UserTasteProfile taste,
        CancellationToken cancellationToken)
    {
        if ((blocked is null || blocked.Count == 0) && !taste.HasRestrictions)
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
                if (BlockedArtistFilter.IsBlocked(song.Artist, blocked)
                    || !TasteProfileService.Matches(song, taste))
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
        UserTasteProfile taste,
        CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var hasBlocked = blocked is { Count: > 0 };
        if (!hasBlocked && !taste.HasRestrictions)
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
                    || BlockedArtistFilter.IsBlocked(song.Artist, blocked)
                    || !TasteProfileService.Matches(song, taste))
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
