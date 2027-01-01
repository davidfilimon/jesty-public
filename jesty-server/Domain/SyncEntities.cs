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
}

/// <summary>
/// One song known on a peer, with the local song it was matched to. The mapping
/// is what makes a second sync skip everything it already has.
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
