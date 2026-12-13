namespace Jesty.Music.Api.Contracts;

public sealed record ArtistAlbum(
    string Title,
    string? CoverUrl,
    DateOnly? ReleaseDate,
    string RecordType,
    string? Link);

/// <summary>An artist as Deezer knows them: a photo and the whole discography.
/// The client merges this with the songs it has locally.</summary>
public sealed record ArtistProfile(
    string Name,
    string? PictureUrl,
    string? DeezerUrl,
    int? Fans,
    IReadOnlyList<ArtistAlbum> Albums);
