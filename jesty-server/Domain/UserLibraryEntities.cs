namespace Jesty.Music.Api.Domain;

public sealed class Playlist
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? CoverContentType { get; set; }
    public byte[]? CoverData { get; set; }
    /// <summary>Public playlists appear on the owner's profile for other users.</summary>
    public bool IsPublic { get; set; } = true;
    public ICollection<PlaylistSong> Songs { get; } = new List<PlaylistSong>();
    public ICollection<PlaylistMember> Members { get; } = new List<PlaylistMember>();
}

/// <summary>A user the owner invited to add or remove songs on a playlist.</summary>
public sealed class PlaylistMember
{
    public Guid PlaylistId { get; set; }
    public Playlist Playlist { get; set; } = null!;
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public DateTimeOffset AddedAt { get; set; }
}

public sealed class PlaylistSong
{
    public Guid Id { get; set; }
    public Guid PlaylistId { get; set; }
    public Playlist Playlist { get; set; } = null!;
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;
    public int Position { get; set; }
    public DateTimeOffset AddedAt { get; set; }
}

public sealed class LikedSong
{
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;
    public DateTimeOffset LikedAt { get; set; }
}

/// <summary>A 1–5 star rating a listener gave a song. One row per listener and track.</summary>
public sealed class SongRating
{
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;
    public int Rating { get; set; }
    public DateTimeOffset RatedAt { get; set; }
}

/// <summary>
/// A custom image for one of the fixed collections. The shared library cover is
/// stored with an empty user id so every listener sees it; the liked cover is
/// stored per user and only its owner can read it.
/// </summary>
public sealed class CollectionCover
{
    public Guid Id { get; set; }
    public string Scope { get; set; } = string.Empty;
    /// <summary>Null for the shared library cover, the owner for a liked cover.</summary>
    public Guid? UserId { get; set; }
    public UserAccount? User { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public byte[] Data { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class PlayEvent
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;

    /// <summary>When playback started. One row per play, completed by a result report.</summary>
    public DateTimeOffset PlayedAt { get; set; }

    /// <summary>Groups the tracks played in one sitting so sequences can be studied.</summary>
    public Guid? SessionId { get; set; }

    /// <summary>home, library, liked, playlist, album, profile or search.</summary>
    public string? Source { get; set; }

    public Guid? SourceId { get; set; }

    /// <summary>The reason shown to the listener when this play came from a recommendation.</summary>
    public string? RecommendationReason { get; set; }

    /// <summary>Position in the shelf that was shown, so click-through can be measured.</summary>
    public int? RecommendationRank { get; set; }

    public string? Device { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>Seconds actually heard, which is not the final position after a seek.</summary>
    public int? ListenedSeconds { get; set; }

    /// <summary>Length of the track at play time; a snapshot, since the song can change.</summary>
    public int? DurationSeconds { get; set; }

    /// <summary>Null until the client reports the outcome, so an interrupted play is not a skip.</summary>
    public bool? Completed { get; set; }

    public bool? Skipped { get; set; }
}

/// <summary>
/// One explicit reaction to a recommendation: "more" asks for whatever made
/// this track similar, "less" hides it and cools the artist/album down.
/// </summary>
public sealed class RecommendationFeedback
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;
    public string Kind { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// An artist a listener never wants recommended again. Unlike the per-song
/// "Not for me", this is keyed only by name and excludes every track they appear
/// on from the Home shelf and the radio.
/// </summary>
public sealed class BlockedArtist
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public string ArtistName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A listener-defined smart playlist. Only the rule set is stored; the songs are
/// queried from the library each time so the playlist stays current.
/// </summary>
public sealed class UserSmartPlaylist
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserAccount User { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string RulesJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
