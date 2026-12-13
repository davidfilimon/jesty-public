namespace Jesty.Music.Api.Contracts;

public sealed record SongLyrics(
    string? SyncedLyrics,
    string? PlainLyrics,
    bool Instrumental,
    string Source);
