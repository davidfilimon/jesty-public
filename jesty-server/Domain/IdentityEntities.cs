namespace Jesty.Music.Api.Domain;

public static class UserRoles
{
    public const string Admin = "admin";
    public const string User = "user";
}

public sealed class UserAccount
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public string Role { get; set; } = UserRoles.User;
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public Guid? CurrentSongId { get; set; }
    public string? AvatarContentType { get; set; }
    public byte[]? AvatarData { get; set; }
    /// <summary>Per-account ListenBrainz token; null means scrobbling is off.</summary>
    public string? ListenBrainzToken { get; set; }
    /// <summary>JSON allow-lists from the profile taste picker; empty means everything.</summary>
    public string? TasteGenresJson { get; set; }
    public string? TasteOriginsJson { get; set; }
    public string? TasteArtistsJson { get; set; }
    /// <summary>True once onboarding was saved or skipped, so it only runs once.</summary>
    public bool TasteConfigured { get; set; }
    public ICollection<RefreshToken> RefreshTokens { get; } = new List<RefreshToken>();
    public ICollection<Playlist> Playlists { get; } = new List<Playlist>();
    public ICollection<LikedSong> LikedSongs { get; } = new List<LikedSong>();
}

/// <summary>
/// A listener's optional Radio DJ reference recording. The audio is already
/// trimmed to the configured maximum and converted to mono WAV so it can be
/// sent to Chatterbox as a one-shot clone without touching server-wide voices.
/// </summary>
public sealed class UserRadioVoice
{
    public Guid UserId { get; set; }
    public string RefText { get; set; } = string.Empty;
    public byte[] AudioData { get; set; } = [];
    public double DurationSeconds { get; set; }
    public bool UseCustom { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class InviteCode
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string? Note { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>How many accounts may use this code. Null means unlimited.</summary>
    public int? MaxUses { get; set; }
    public int UseCount { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public Guid? LastUsedByUserId { get; set; }
}

/// <summary>Server-wide options an admin can change at runtime. A single row with Id = 1.</summary>
public sealed class ServerSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public bool RequireInvite { get; set; }

    /// <summary>
    /// The key another server presents in <c>X-Jesty-Sync-Key</c> to read this
    /// library. Null until an admin asks for it, so a fresh server accepts no
    /// peer until the key is generated.
    /// </summary>
    public string? SyncKey { get; set; }
}

public sealed class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>
    /// Stable id for the login session. Every rotation keeps the same value so
    /// the sessions list can show and revoke one device without counting each
    /// rotated token as a separate device.
    /// </summary>
    public Guid SessionId { get; set; }
    public string? ClientId { get; set; }
    public string? DeviceName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public Guid? ReplacedById { get; set; }
    /// <summary>
    /// Set the first time a just-rotated token is replayed inside the grace
    /// window. A second replay is treated as a stolen token, not a race.
    /// </summary>
    public DateTimeOffset? GraceUsedAt { get; set; }
}
