using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Contracts;

/// <summary>The public face of an account in a chat. No email or role leaks here.</summary>
public sealed record MessagePerson(
    Guid UserId,
    string Username,
    bool HasAvatar,
    bool IsOnline);

/// <summary>
/// One chat row. A card message carries the shared <see cref="Song"/> (also used
/// as the album cover), the artist name or the album name; text is the note.
/// </summary>
public sealed record ChatMessage(
    Guid Id,
    MessagePerson Sender,
    MessagePerson Recipient,
    string Kind,
    Song? Song,
    string? Artist,
    string? Album,
    string? AlbumArtist,
    string? AlbumCoverUrl,
    string? AlbumUrl,
    Guid? PlaylistId,
    string? PlaylistName,
    int? PlaylistSongCount,
    string? Text,
    DateTimeOffset CreatedAt,
    bool IsRead);

public sealed record MessageThread(
    MessagePerson Person,
    ChatMessage? LastMessage,
    int UnreadCount,
    DateTimeOffset UpdatedAt);

public sealed record SendMessageRequest(
    Guid RecipientUserId,
    string Kind,
    Guid? SongId = null,
    string? Artist = null,
    string? Album = null,
    string? AlbumArtist = null,
    string? AlbumCoverUrl = null,
    string? AlbumUrl = null,
    Guid? PlaylistId = null,
    string? Text = null);

public sealed record MarkMessagesReadRequest(Guid WithUserId);

public sealed record MessageUnreadCount(int Count);
