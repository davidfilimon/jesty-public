using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Contracts;

public sealed record FavoriteArtist(string Name, int PlayCount);

public sealed record RecentPlay(Song Song, DateTimeOffset PlayedAt);

/// <summary>A lightweight account row for the search bar.</summary>
public sealed record UserSearchResult(
    Guid UserId,
    string Username,
    string Role,
    bool HasAvatar,
    bool IsOnline);

public sealed record PublicUserProfile(
    Guid UserId,
    string Username,
    string Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSeenAt,
    bool IsOnline,
    bool HasAvatar,
    Song? CurrentSong,
    int PlaylistCount,
    int LikedSongCount,
    int PlayCount,
    PlaylistSummary[] Playlists,
    RecentPlay[] RecentPlays,
    FavoriteArtist[] FavoriteArtists,
    string? RadioName = null,
    string? RadioDetail = null);
