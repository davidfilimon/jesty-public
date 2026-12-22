using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Contracts;

public sealed record CreatePlaylistRequest(string Name, bool IsPublic = true);

public sealed record UpdatePlaylistVisibilityRequest(bool IsPublic);

public sealed record AddPlaylistMemberRequest(string Username);

public sealed record CopyPlaylistRequest(string? Name = null);

/// <summary>Which fixed collection covers exist for the current listener, with
/// the time each was last changed so clients can key their image cache.</summary>
public sealed record CollectionCoverState(
    bool Library,
    DateTimeOffset? LibraryUpdatedAt,
    bool Liked,
    DateTimeOffset? LikedUpdatedAt);

public sealed record PlaylistMemberInfo(
    Guid UserId,
    string Username,
    bool HasAvatar,
    bool IsOwner);

public sealed record PlaylistSummary(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int SongCount,
    bool HasCover,
    Guid OwnerUserId,
    string OwnerUsername,
    bool IsOwner,
    bool IsShared,
    bool IsPublic);

public sealed record PlaylistDetails(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool HasCover,
    Song[] Songs,
    Guid OwnerUserId,
    string OwnerUsername,
    bool IsOwner,
    bool CanEdit,
    PlaylistMemberInfo[] Members,
    bool IsPublic);

public sealed record PlaybackResponse(
    string StreamUrl,
    DateTimeOffset ExpiresAt,
    string? Ticket = null,
    // ReplayGain-style volume adjustment in dB derived from analysed loudness.
    double? GainDb = null);

public sealed record UpdateSongRequest(
    string Title,
    string? Artist,
    string? Album,
    string? Genre = null,
    int? Year = null,
    // ISO 3166-1 alpha-2 country/origin override, e.g. "RO".
    string? Country = null);

public sealed record Recommendation(Song Song, string Reason);

public sealed record AlbumRecommendation(
    string Album,
    string? Artist,
    Guid CoverSongId,
    string Reason,
    Song[] Songs);

public sealed record HomeData(
    Recommendation[] Recommended,
    Song[] RecentlyPlayed,
    AlbumRecommendation[] RecommendedAlbums,
    string[] Genres,
    int? YearMin,
    int? YearMax,
    int AnalyzedSongs,
    // Tracks other listeners play that this listener has not heard yet.
    Recommendation[]? Community = null,
    // Origin groups present in the library, e.g. "romanian", "latin", "english".
    string[]? Origins = null,
    // Fresh collections built from the listener's taste and listening history.
    DailyMix[]? DailyMixes = null,
    // Newest tracks for Home when the client does not keep the whole library in memory.
    Song[]? RecentlyAdded = null,
    // Human labels for the origin ids, so filters do not show two-letter codes.
    Dictionary<string, string>? OriginLabels = null);
