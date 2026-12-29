using System.Text.Json.Serialization;

namespace Jesty.Music.Api.Domain;

public sealed class Song
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Artist { get; set; }
    public string? Album { get; set; }
    /// <summary>
    /// True while the album came from the file's directory or tags. A Deezer
    /// lookup sets it to false so a rescan does not restore a playlist name that
    /// was wrongly used as the album.
    /// </summary>
    [JsonIgnore]
    public bool AlbumFromTags { get; set; } = true;
    public string? Genre { get; set; }
    /// <summary>
    /// True while the genre came from the file's own tags. An automatic lookup
    /// sets it to false so a later scan does not wipe the looked-up genre just
    /// because the file has no usable tag.
    /// </summary>
    [JsonIgnore]
    public bool GenreFromTags { get; set; } = true;
    public int? Year { get; set; }
    /// <summary>
    /// ISO 3166-1 alpha-2 country of the artist (or the release tag when the
    /// artist lookup has not run yet), for example "RO". The recommender keeps
    /// a station in the same scene and Home can filter by it.
    /// </summary>
    public string? Country { get; set; }
    public string FilePath { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    public int? DurationSeconds { get; set; }
    public long SizeBytes { get; set; }
    public DateTimeOffset ModifiedAt { get; set; }
    public DateTimeOffset IndexedAt { get; set; }
    public bool MetadataEdited { get; set; }
    /// <summary>
    /// When the user last edited the song's details. Part of the library version
    /// so another device refreshing a paged library sees the change.
    /// </summary>
    [JsonIgnore]
    public DateTimeOffset? MetadataUpdatedAt { get; set; }
    /// <summary>
    /// When the Deezer lookup last ran for this song, whether it matched or not.
    /// Nil means it was never tried; a recent value keeps imports from asking
    /// about the same no-match songs again.
    /// </summary>
    [JsonIgnore]
    public DateTimeOffset? MetadataLookupAt { get; set; }
    /// <summary>
    /// Deezer's track rank (0–1,000,000): a keyless popularity signal used by
    /// the recommender and the artist page. Null when Deezer had no match.
    /// </summary>
    public int? ExternalPopularity { get; set; }
    /// <summary>
    /// When the popularity lookup last ran for this song, so the first pass
    /// after an upgrade fills existing libraries once without re-asking the
    /// tracks Deezer does not know on every media refresh.
    /// </summary>
    [JsonIgnore]
    public DateTimeOffset? PopularityLookupAt { get; set; }
    /// <summary>
    /// The public Deezer CDN URL for the album cover, resolved lazily for
    /// clients that need an image reachable outside the local network (Discord
    /// Rich Presence). Kept internal so the song payload does not change.
    /// </summary>
    [JsonIgnore]
    public string? CoverSourceUrl { get; set; }
    [JsonIgnore]
    public ICollection<PlaylistSong> Playlists { get; } = new List<PlaylistSong>();
    [JsonIgnore]
    public ICollection<LikedSong> Likes { get; } = new List<LikedSong>();
}
