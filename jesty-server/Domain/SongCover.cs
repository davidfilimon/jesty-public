namespace Jesty.Music.Api.Domain;

/// <summary>
/// Album artwork fetched from Deezer for a track whose file did not carry the
/// right cover. Stored instead of being written into the audio file, so the
/// original media stays untouched and a rescan cannot lose it.
/// </summary>
public sealed class SongCover
{
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;
    public string ContentType { get; set; } = "image/jpeg";
    public byte[] Data { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}
