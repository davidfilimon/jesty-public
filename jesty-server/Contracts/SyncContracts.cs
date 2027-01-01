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

/// <summary>What a peer serves to another server that presents its sync key.
/// Only the songs travel: a server's playlists stay private to its own
/// listeners.</summary>
public sealed record SyncManifest(
    string? ServerName,
    IReadOnlyList<SyncManifestSong> Songs);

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

/// <summary>Where a phone should point to reach this server, plus the invite
/// code it needs when invitations are required.</summary>
public sealed record ServerConnectInfo(string Url, string? InviteCode, bool RequireInvite);
