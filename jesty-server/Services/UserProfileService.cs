using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Builds the read-only profile other signed-in users can see: playlists,
/// listening history, favourite artists and account dates. Email addresses and
/// other private account fields are deliberately left out.
/// </summary>
public sealed class UserProfileService(MusicDbContext database, PresenceTracker presence)
{
    /// <summary>
    /// Finds accounts whose username contains the term. Only the public name is
    /// matched; email addresses stay private. Used by the app's search bar.
    /// </summary>
    public async Task<UserSearchResult[]> SearchAsync(
        string query,
        int limit = 8,
        CancellationToken cancellationToken = default)
    {
        var term = (query ?? string.Empty).Trim().ToLowerInvariant();
        if (term.Length == 0)
        {
            return [];
        }

        var rows = await database.Users
            .AsNoTracking()
            .Where(user => user.Username.ToLower().Contains(term))
            .OrderBy(user => user.Username)
            .Take(Math.Clamp(limit, 1, 20))
            .Select(user => new
            {
                user.Id,
                user.Username,
                user.Role,
                HasAvatar = user.AvatarData != null,
                user.LastSeenAt
            })
            .ToArrayAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        return rows.Select(user =>
        {
            var live = presence.Get(user.Id);
            var online = live is not null
                || (user.LastSeenAt is { } lastSeenAt
                    && lastSeenAt >= now.Subtract(PresenceTracker.OnlineWindow));
            return new UserSearchResult(
                user.Id,
                user.Username,
                user.Role,
                user.HasAvatar,
                online);
        }).ToArray();
    }

    public async Task<PublicUserProfile?> GetAsync(
        Guid userId,
        CancellationToken cancellationToken = default,
        Guid? viewerId = null)
    {
        var user = await database.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var live = presence.Get(userId);
        var isOnline = live is not null
            || (user.LastSeenAt is { } lastSeenAt
                && lastSeenAt >= DateTimeOffset.UtcNow.Subtract(PresenceTracker.OnlineWindow));
        var lastSeenAtValue = live?.LastSeenAt ?? user.LastSeenAt;

        // A live session is authoritative even when it carries no song: the
        // stored CurrentSongId can be from another, now-paused device.
        var currentSongId = live is not null
            ? live.SongId
            : (isOnline ? user.CurrentSongId : null);

        // A radio station travels in the live presence instead of the database,
        // because stations are never stored.
        var radioName = live?.RadioName;
        var radioDetail = live?.RadioDetail;

        Song? currentSong = null;
        if (radioName is null && currentSongId is { } currentSongKey)
        {
            currentSong = await database.Songs
                .AsNoTracking()
                .SingleOrDefaultAsync(song => song.Id == currentSongKey, cancellationToken);
        }

        // Private playlists stay off the public profile; the owner still sees them
        // in their own library through /api/playlists.
        var includePrivate = viewerId == userId;
        var playlists = await database.Playlists
            .AsNoTracking()
            .Where(playlist => playlist.UserId == userId
                && (playlist.IsPublic || includePrivate))
            .OrderByDescending(playlist => playlist.UpdatedAt)
            .Select(playlist => new PlaylistSummary(
                playlist.Id,
                playlist.Name,
                playlist.CreatedAt,
                playlist.UpdatedAt,
                playlist.Songs.Count,
                playlist.CoverData != null,
                playlist.UserId,
                playlist.User.Username,
                false,
                false,
                playlist.IsPublic))
            .ToArrayAsync(cancellationToken);

        var likedSongCount = await database.LikedSongs
            .CountAsync(like => like.UserId == userId, cancellationToken);
        var playCount = await database.PlayEvents
            .CountAsync(playEvent => playEvent.UserId == userId, cancellationToken);

        var recentPlayRows = await database.PlayEvents
            .AsNoTracking()
            .Where(playEvent => playEvent.UserId == userId)
            .OrderByDescending(playEvent => playEvent.PlayedAt)
            .Take(20)
            .Select(playEvent => new { playEvent.Song, playEvent.PlayedAt })
            .ToArrayAsync(cancellationToken);
        var recentPlays = recentPlayRows
            .Select(row => new RecentPlay(row.Song, row.PlayedAt))
            .ToArray();

        var favoriteArtistRows = await database.PlayEvents
            .AsNoTracking()
            .Where(playEvent => playEvent.UserId == userId && playEvent.Song.Artist != null)
            .GroupBy(playEvent => playEvent.Song.Artist!)
            .Select(group => new { Name = group.Key, PlayCount = group.Count() })
            .OrderByDescending(artist => artist.PlayCount)
            .ThenBy(artist => artist.Name)
            .Take(5)
            .ToArrayAsync(cancellationToken);
        var favoriteArtists = favoriteArtistRows
            .Select(row => new FavoriteArtist(row.Name, row.PlayCount))
            .ToArray();

        return new PublicUserProfile(
            user.Id,
            user.Username,
            user.Role,
            user.CreatedAt,
            lastSeenAtValue,
            isOnline,
            user.AvatarData != null,
            currentSong,
            playlists.Length,
            likedSongCount,
            playCount,
            playlists,
            recentPlays,
            favoriteArtists,
            radioName,
            radioDetail);
    }
}
