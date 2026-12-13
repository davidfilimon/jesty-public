namespace Jesty.Music.Api.Domain;

/// <summary>
/// One phone that may receive push notifications for this account. The token is
/// issued by APNs; re-registering the same token moves it to the current account.
/// </summary>
public sealed class PushDevice
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;

    public string Token { get; set; } = string.Empty;
    public string Platform { get; set; } = "ios";

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// How far the release notifier has got for one listener, so the daily check pushes
/// only albums it has not announced yet instead of the whole window.
/// </summary>
public sealed class ReleaseNotificationState
{
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;

    /// <summary>The newest release date already pushed, or null before the first push.</summary>
    public DateOnly? LastNotifiedReleaseDate { get; set; }

    /// <summary>
    /// The newest release date the listener has opened the bell on, shared by every
    /// device so clearing the badge on the phone also clears it on the web.
    /// </summary>
    public DateOnly? LastSeenReleaseDate { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
