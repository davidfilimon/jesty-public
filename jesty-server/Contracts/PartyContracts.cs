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
    PartyCommandInfo[] Commands,
    PartyRadioDjInfo? RadioDj,
    bool HostOnlyAudio);

/// <summary>The host's current Radio DJ clip, shared with the party.</summary>
public sealed record PartyRadioDjInfo(
    Guid ClipId,
    string Script,
    string VoiceLabel,
    double PositionSeconds);

/// <summary>The host's serialized Radio DJ clip while it is speaking.</summary>
public sealed record PartyRadioDjUpdate(
    Guid ClipId,
    string? Script,
    string? VoiceLabel,
    double PositionSeconds);

/// <summary>The host publishes this snapshot of its own player.</summary>
public sealed record PartyPlaybackUpdate(
    Guid? SongId,
    Guid[]? Queue,
    int? QueueIndex,
    string? QueueName,
    double? PositionSeconds,
    bool? IsPlaying,
    bool? RadioDjActive = null,
    PartyRadioDjUpdate? RadioDj = null);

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

/// <summary>The host can keep the audio on their device while guests keep control.</summary>
public sealed record PartyHostOnlyAudioUpdate(bool Enabled);

public sealed record PartyJoinRequest(string? Code);

public sealed record PartySongRequestInput(Guid SongId, string? Mode);
