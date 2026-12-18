namespace Jesty.Music.Api.Domain;

/// <summary>
/// Another Jesty server this one pulls music from. <see cref="SyncKey"/> is the
/// key the peer expects in <c>X-Jesty-Sync-Key</c>; this server's own key (kept
/// in the server settings) is what peers present to it.
/// </summary>
public sealed class ServerPeer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = string.Empty;
    public string SyncKey { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public string? LastSyncError { get; set; }
    public ICollection<PeerSong> Songs { get; } = new List<PeerSong>();
    public ICollection<SharedPlaylist> Playlists { get; } = new List<SharedPlaylist>();
}

/// <summary>
/// One song known on a peer, with the local song it was matched to. The mapping
/// is what lets a shared playlist resolve to local tracks and what makes a
/// second sync skip everything it already has.
/// </summary>
public sealed class PeerSong
{
    public Guid Id { get; set; }
    public Guid PeerId { get; set; }
    public ServerPeer Peer { get; set; } = null!;
    public Guid RemoteSongId { get; set; }
    public Guid? LocalSongId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Artist { get; set; }
    public string? Album { get; set; }
}

/// <summary>
/// A playlist a peer shares with this server. It is not owned by anyone here:
/// each listener chooses whether to copy it into their own library.
/// </summary>
public sealed class SharedPlaylist
{
    public Guid Id { get; set; }
    public Guid PeerId { get; set; }
    public ServerPeer Peer { get; set; } = null!;
    public Guid RemotePlaylistId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTimeOffset RemoteUpdatedAt { get; set; }
    public DateTimeOffset SyncedAt { get; set; }
    public string? CoverContentType { get; set; }
    public byte[]? CoverData { get; set; }
    public ICollection<SharedPlaylistSong> Songs { get; } = new List<SharedPlaylistSong>();
}

public sealed class SharedPlaylistSong
{
    public Guid Id { get; set; }
    public Guid SharedPlaylistId { get; set; }
    public SharedPlaylist Playlist { get; set; } = null!;
    public int Position { get; set; }
    public Guid PeerSongId { get; set; }
    public PeerSong PeerSong { get; set; } = null!;
}

/// <summary>Records that a listener already copied a shared playlist, so the
/// notification disappears instead of asking again.</summary>
public sealed class SharedPlaylistImport
{
    public Guid Id { get; set; }
    public Guid SharedPlaylistId { get; set; }
    public SharedPlaylist Playlist { get; set; } = null!;
    public Guid UserId { get; set; }
    public Guid LocalPlaylistId { get; set; }
    public DateTimeOffset ImportedAt { get; set; }
}

/// <summary>Records that a listener looked at a shared playlist and does not want
/// it, so the bell stops asking while the playlist stays available.</summary>
public sealed class SharedPlaylistDismissal
{
    public Guid Id { get; set; }
    public Guid SharedPlaylistId { get; set; }
    public SharedPlaylist Playlist { get; set; } = null!;
    public Guid UserId { get; set; }
    public DateTimeOffset DismissedAt { get; set; }
}
