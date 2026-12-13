namespace Jesty.Music.Api.Domain;

public static class MessageKinds
{
    public const string Text = "text";
    public const string Song = "song";
    public const string Artist = "artist";
    public const string Album = "album";
    public const string Playlist = "playlist";
}

/// <summary>
/// One private message between two accounts. A card message carries a song, an
/// artist name or an album; the optional text is the note that travels with it.
/// </summary>
public sealed class DirectMessage
{
    public Guid Id { get; set; }
    public Guid SenderId { get; set; }
    public Guid RecipientId { get; set; }
    public string Kind { get; set; } = MessageKinds.Text;

    /// <summary>The shared song, or the cover song of a shared album.</summary>
    public Guid? SongId { get; set; }

    /// <summary>The artist name for an artist card.</summary>
    public string? ArtistName { get; set; }

    public string? AlbumName { get; set; }
    public string? AlbumArtist { get; set; }

    /// <summary>A remote album (Deezer): its artwork and page, when there is no local song.</summary>
    public string? AlbumCoverUrl { get; set; }
    public string? AlbumUrl { get; set; }

    /// <summary>The shared playlist and a snapshot of its name and size.</summary>
    public Guid? PlaylistId { get; set; }

    public string? PlaylistName { get; set; }
    public int? PlaylistSongCount { get; set; }
    public string? Text { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
