namespace Jesty.Music.Api.Contracts;

/// <summary>
/// A new album or EP by an artist this listener plays. It comes from Deezer, so it
/// is informational: the listener decides whether to import it.
/// </summary>
public sealed record ReleaseNotification(
    string Artist,
    string Album,
    DateOnly? ReleaseDate,
    string RecordType,
    string? CoverUrl,
    string? Url);

/// <summary>Registers this phone for push notifications with APNs.</summary>
public sealed record PushDeviceRequest(string Token, string? Platform = "ios");

/// <summary>
/// The newest release date this account has opened the bell on, shared by every
/// device. Null until the listener opens the bell for the first time.
/// </summary>
public sealed record ReleaseSeenState(DateOnly? SeenDate);

/// <summary>Marks the bell as opened. The date defaults to the server's today.</summary>
public sealed record MarkReleasesSeenRequest(DateOnly? Date = null);
