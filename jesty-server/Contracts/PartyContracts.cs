namespace Jesty.Music.Api.Contracts;

public sealed record PartyMemberInfo(
    Guid UserId,
    string Username,
    bool IsHost,
    bool HasAvatar,
    DateTimeOffset JoinedAt);

public sealed record PartyRequestInfo(
    Guid Id,
    Guid SongId,
    string Mode,
    Guid RequestedByUserId,
    string RequestedByUsername,
    DateTimeOffset CreatedAt);

/// <summary>
/// What everyone in a listening party sees: who is in it, what the host is
/// playing, the shared queue and the songs guests asked to add.
/// </summary>
public sealed record PartyState(
    Guid Id,
    string Code,
    Guid HostUserId,
    string HostUsername,
    string HostClientId,
    PartyMemberInfo[] Members,
    Guid? SongId,
    Guid[] Queue,
    int QueueIndex,
    string? QueueName,
    double PositionSeconds,
    bool IsPlaying,
    PartyRequestInfo[] Requests,
    DateTimeOffset UpdatedAt,
    PartyCommandInfo[] Commands);

/// <summary>The host publishes this snapshot of its own player.</summary>
public sealed record PartyPlaybackUpdate(
    Guid? SongId,
    Guid[]? Queue,
    int? QueueIndex,
    string? QueueName,
    double? PositionSeconds,
    bool? IsPlaying);

/// <summary>
/// A transport change any member can ask for. The host client applies it, so the
/// shared queue keeps a single writer while everyone can still skip or pick a
/// song.
/// </summary>
public sealed record PartyCommandInfo(
    Guid Id,
    string Action,
    Guid? SongId,
    Guid[]? Queue,
    int? QueueIndex,
    double? PositionSeconds,
    Guid RequestedByUserId,
    string RequestedByUsername,
    DateTimeOffset CreatedAt);

public sealed record PartyCommandInput(
    string? Action,
    Guid? SongId,
    Guid[]? Queue,
    int? QueueIndex,
    double? PositionSeconds);

public sealed record PartyJoinRequest(string? Code);

public sealed record PartySongRequestInput(Guid SongId, string? Mode);
