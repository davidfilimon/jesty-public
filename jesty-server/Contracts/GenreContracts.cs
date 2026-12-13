namespace Jesty.Music.Api.Contracts;

/// <summary>One song the lookup changed, with what it found for it.</summary>
public sealed record GenreMatch(
    Guid SongId,
    string Title,
    string? Artist,
    string? Album,
    string? Genre,
    bool Cover,
    bool Moved,
    string? PreviousTitle);

/// <summary>Progress of the background genre lookup started from Library tools.</summary>
public sealed record GenreLookupStatus(
    bool Running,
    int Processed,
    int Total,
    int Tagged,
    string? Message,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    IReadOnlyList<GenreMatch> Matches);
