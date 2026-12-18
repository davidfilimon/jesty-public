namespace Jesty.Music.Api.Contracts;

public sealed record AddServerPeerRequest(string Name, string Url, string Key);

public sealed record PairServerRequest(string Code, string? Name);

/// <summary>A one-line code that pairs this server with another one.</summary>
public sealed record SyncPairing(string Code, string Url, string Key);

public sealed record ServerPeerInfo(
    Guid Id,
    string Name,
    string BaseUrl,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSyncAt,
    string? LastSyncError);

public sealed record SyncConfig(
    string? SyncKey,
    IReadOnlyList<ServerPeerInfo> Peers,
    SyncStatus? Status);

public sealed record SyncStatus(
    bool Running,
    Guid? PeerId,
    string? PeerName,
    int Total,
    int Processed,
    int Downloaded,
    int Skipped,
    int Playlists,
    string? CurrentTitle,
    string? Message,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt);

/// <summary>
/// What pulling one peer would cost the local library volume. The estimate sums
/// the files that would actually be downloaded, after the duplicate matching. A
/// small headroom is added so a sync cannot fill the last free bytes.
/// </summary>
public sealed record SyncPlan(
    Guid PeerId,
    string PeerName,
    long RequiredBytes,
    long RequiredWithHeadroomBytes,
    long AvailableBytes,
    bool CanStart,
    int MissingSongs,
    int SkippedSongs,
    string? Reason);

/// <summary>What a peer serves to another server that presents its sync key.</summary>
public sealed record SyncManifest(
    string? ServerName,
    IReadOnlyList<SyncManifestSong> Songs,
    IReadOnlyList<SyncManifestPlaylist> Playlists);

public sealed record SyncManifestSong(
    Guid Id,
    string Title,
    string? Artist,
    string? Album,
    string? Genre,
    int? Year,
    string Format,
    long SizeBytes,
    int? DurationSeconds,
    DateTimeOffset ModifiedAt);

public sealed record SyncManifestPlaylist(
    Guid Id,
    string Name,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<Guid> SongIds,
    bool HasCover = false);

/// <summary>A playlist pulled from a peer, ready for a listener to add.</summary>
public sealed record SharedPlaylistInfo(
    Guid Id,
    string Name,
    string PeerName,
    int SongCount,
    int AvailableSongCount,
    bool Imported,
    Guid? LocalPlaylistId,
    bool Dismissed);

public sealed record SharedPlaylistTrack(
    Guid? SongId,
    string Title,
    string? Artist,
    string? Album,
    int? DurationSeconds,
    bool Available);

/// <summary>One shared playlist with the tracks inside, so a listener can decide
/// whether to copy it before it reaches their library.</summary>
public sealed record SharedPlaylistDetails(
    Guid Id,
    string Name,
    string PeerName,
    int SongCount,
    int AvailableSongCount,
    bool Imported,
    Guid? LocalPlaylistId,
    bool Dismissed,
    IReadOnlyList<SharedPlaylistTrack> Songs);

public sealed record SharedPlaylistImportResult(Guid PlaylistId, string Name, int SongCount);

/// <summary>Where a phone should point to reach this server, plus the invite
/// code it needs when invitations are required.</summary>
public sealed record ServerConnectInfo(string Url, string? InviteCode, bool RequireInvite);
