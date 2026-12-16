namespace Jesty.Music.Api.Contracts;

public sealed record RegisterRequest(
    string Username,
    string Email,
    string Password,
    string? InviteCode = null,
    string? ClientId = null,
    string? DeviceName = null);

public sealed record LoginRequest(
    string Username,
    string Password,
    string? ClientId = null,
    string? DeviceName = null);

public sealed record AccountProfile(
    Guid UserId,
    string Username,
    string? Email,
    string Role,
    bool HasAvatar);

public sealed record UpdateEmailRequest(string Email);

public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword,
    string? ClientId = null,
    string? DeviceName = null);

public sealed record RefreshRequest(
    string RefreshToken,
    string? ClientId = null,
    string? DeviceName = null);

/// <summary>One signed-in device as the account settings list shows it.</summary>
public sealed record SessionInfo(
    Guid Id,
    string? DeviceName,
    string? ClientId,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt,
    bool Current);

public sealed record LogoutRequest(string RefreshToken);

public sealed record RegistrationStatus(bool RegistrationOpen, bool RequiresInvite);

public sealed record ScrobblingSettings(bool ListenBrainzConnected);

public sealed record UpdateScrobblingRequest(string? ListenBrainzToken);

public sealed record CreateInviteRequest(string? Note, int? ExpiresInDays, int? MaxUses = null);

public sealed record InviteResponse(
    Guid Id,
    string Code,
    string? Note,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    int? MaxUses,
    int UseCount,
    DateTimeOffset? LastUsedAt,
    string? LastUsedByUsername);

public sealed record ServerSettingsResponse(bool RequireInvite);

public sealed record UpdateServerSettingsRequest(bool RequireInvite);

public sealed record PresenceRequest(
    Guid? SongId,
    string? ClientId = null,
    bool IsPlaying = false,
    string? RadioName = null,
    string? RadioDetail = null,
    string? DeviceName = null,
    bool CanTransfer = false);

/// <summary>
/// Answer to a presence heartbeat. <c>ShouldPause</c> is true when another of
/// this account's devices started playing after this one, so the client stops
/// and only one device is audible at a time.
/// </summary>
public sealed record PresenceAck(bool ShouldPause);

public sealed record ActivityUser(
    Guid UserId,
    string Username,
    string Role,
    Guid? SongId,
    string? SongTitle,
    string? SongArtist,
    bool HasAvatar,
    bool IsOnline);

public sealed record AuthTokens(
    Guid UserId,
    string Username,
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    string Role);

/// <summary>One account as the admin list shows it.</summary>
public sealed record AdminUserSummary(
    Guid Id,
    string Username,
    string? Email,
    string Role,
    DateTimeOffset CreatedAt,
    bool Locked);

/// <summary>The one-time password an admin reset produced for another account.</summary>
public sealed record AdminPasswordResetResponse(
    Guid UserId,
    string Username,
    string Password);
