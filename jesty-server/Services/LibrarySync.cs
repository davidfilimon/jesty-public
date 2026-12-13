namespace Jesty.Music.Api.Services;

/// <summary>
/// Serializes everything that walks or writes the music folder: file uploads,
/// manual scans and the post-download scan. A scan must never run while an
/// upload is half written, and two scans must not race the same file paths.
/// </summary>
public static class LibrarySync
{
    public static readonly SemaphoreSlim Gate = new(1, 1);
}
