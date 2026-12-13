using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Private messages between accounts. A message is either text or a small card
/// (song, artist, album) with an optional note, which is what the share buttons
/// on songs, artists and albums send.
/// </summary>
public sealed class MessagingService(MusicDbContext database, PresenceTracker presence)
{
    private const int MaxTextLength = 1000;
    private const int MaxArtistLength = 200;
    private const int MaxAlbumLength = 300;
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 100;
    /// <summary>Only the newest rows are scanned to build the conversation list.</summary>
    private const int ThreadScanLimit = 2_000;

    private sealed record PersonRow(Guid Id, string Username, bool HasAvatar, DateTimeOffset? LastSeenAt);

    public async Task<ChatMessage?> SendAsync(
        Guid senderId,
        SendMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        var kind = (request.Kind ?? string.Empty).Trim().ToLowerInvariant();
        if (request.RecipientUserId == Guid.Empty || request.RecipientUserId == senderId)
        {
            return null;
        }
        if (kind is not (MessageKinds.Text or MessageKinds.Song or MessageKinds.Artist
            or MessageKinds.Album or MessageKinds.Playlist))
        {
            return null;
        }

        var people = await PersonRows(senderId, request.RecipientUserId, cancellationToken);
        if (people.Count != 2)
        {
            return null;
        }

        var message = new DirectMessage
        {
            Id = Guid.NewGuid(),
            SenderId = senderId,
            RecipientId = request.RecipientUserId,
            Kind = kind,
            CreatedAt = DateTimeOffset.UtcNow
        };

        switch (kind)
        {
            case MessageKinds.Song:
                if (request.SongId is not { } songId
                    || !await database.Songs.AnyAsync(song => song.Id == songId, cancellationToken))
                {
                    return null;
                }
                message.SongId = songId;
                break;
            case MessageKinds.Album:
                message.AlbumName = Trim(request.Album, MaxAlbumLength);
                if (message.AlbumName is null)
                {
                    return null;
                }
                message.AlbumArtist = Trim(request.AlbumArtist, MaxArtistLength);
                message.AlbumCoverUrl = SafeCoverUrl(request.AlbumCoverUrl);
                message.AlbumUrl = SafeUrl(request.AlbumUrl);
                if (request.SongId is { } coverId
                    && await database.Songs.AnyAsync(song => song.Id == coverId, cancellationToken))
                {
                    message.SongId = coverId;
                }
                break;
            case MessageKinds.Artist:
                message.ArtistName = Trim(request.Artist, MaxArtistLength);
                if (message.ArtistName is null)
                {
                    return null;
                }
                break;
            case MessageKinds.Playlist:
                if (request.PlaylistId is not { } playlistId)
                {
                    return null;
                }
                var playlist = await database.Playlists
                    .AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == playlistId && item.UserId == senderId, cancellationToken);
                if (playlist is null)
                {
                    return null;
                }
                message.PlaylistId = playlist.Id;
                message.PlaylistName = Trim(playlist.Name, 100) ?? "Playlist";
                var tracks = await database.PlaylistSongs
                    .AsNoTracking()
                    .Where(track => track.PlaylistId == playlist.Id)
                    .OrderBy(track => track.Position)
                    .ThenBy(track => track.AddedAt)
                    .Select(track => track.SongId)
                    .ToListAsync(cancellationToken);
                message.PlaylistSongCount = tracks.Count;
                message.SongId = tracks.Count > 0 ? tracks[0] : null;
                break;
            default:
                message.Text = Trim(request.Text, MaxTextLength);
                if (message.Text is null)
                {
                    return null;
                }
                break;
        }

        // A note can travel with any card, not only with a text message.
        if (kind != MessageKinds.Text)
        {
            message.Text = Trim(request.Text, MaxTextLength);
        }

        database.DirectMessages.Add(message);
        await database.SaveChangesAsync(cancellationToken);

        var song = await LoadSongAsync(message.SongId, cancellationToken);
        return new ChatMessage(
            message.Id,
            ToPerson(people[senderId]),
            ToPerson(people[request.RecipientUserId]),
            message.Kind,
            song,
            message.ArtistName,
            message.AlbumName,
            message.AlbumArtist,
            message.AlbumCoverUrl,
            message.AlbumUrl,
            message.PlaylistId,
            message.PlaylistName,
            message.PlaylistSongCount,
            message.Text,
            message.CreatedAt,
            message.ReadAt is not null);
    }

    /// <summary>
    /// The messages between two accounts, oldest first. Returns null when the
    /// other account does not exist.
    /// </summary>
    public async Task<ChatMessage[]?> GetConversationAsync(
        Guid userId,
        Guid otherUserId,
        DateTimeOffset? before = null,
        int limit = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (otherUserId == Guid.Empty || otherUserId == userId)
        {
            return null;
        }

        var people = await PeopleByIds([userId, otherUserId], cancellationToken);
        if (!people.ContainsKey(otherUserId))
        {
            return null;
        }

        var pageSize = Math.Clamp(limit, 1, MaxPageSize);
        var query = database.DirectMessages
            .AsNoTracking()
            .Where(message =>
                (message.SenderId == userId && message.RecipientId == otherUserId)
                || (message.SenderId == otherUserId && message.RecipientId == userId));
        if (before is { } cutoff)
        {
            query = query.Where(message => message.CreatedAt < cutoff);
        }

        var rows = await query
            .OrderByDescending(message => message.CreatedAt)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        rows.Reverse();

        var songs = await LoadSongsAsync(rows, cancellationToken);
        return rows.Select(message => ToChatMessage(message, people, songs)).ToArray();
    }

    /// <summary>The newest conversations, with their unread counts, newest first.</summary>
    public async Task<MessageThread[]> GetThreadsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var rows = await database.DirectMessages
            .AsNoTracking()
            .Where(message => message.SenderId == userId || message.RecipientId == userId)
            .OrderByDescending(message => message.CreatedAt)
            .Take(ThreadScanLimit)
            .ToListAsync(cancellationToken);

        var groups = rows
            .GroupBy(message => message.SenderId == userId ? message.RecipientId : message.SenderId)
            .Select(group => new
            {
                OtherId = group.Key,
                Last = group.First(),
                Unread = group.Count(message => message.RecipientId == userId && message.ReadAt is null)
            })
            .OrderByDescending(group => group.Last.CreatedAt)
            .ToArray();
        if (groups.Length == 0)
        {
            return [];
        }

        var people = await PeopleByIds(
            groups.Select(group => group.OtherId).Append(userId),
            cancellationToken);
        var songs = await LoadSongsAsync(groups.Select(group => group.Last), cancellationToken);

        return groups
            .Where(group => people.ContainsKey(group.OtherId))
            .Select(group => new MessageThread(
                ToPerson(people[group.OtherId]),
                ToChatMessage(group.Last, people, songs),
                group.Unread,
                group.Last.CreatedAt))
            .ToArray();
    }

    /// <summary>Marks every message the other account sent to this listener as read.</summary>
    public async Task<bool> MarkReadAsync(
        Guid userId,
        Guid otherUserId,
        CancellationToken cancellationToken = default)
    {
        if (otherUserId == Guid.Empty || otherUserId == userId)
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        var unreadQuery = database.DirectMessages
            .Where(message => message.SenderId == otherUserId
                && message.RecipientId == userId
                && message.ReadAt == null);
        // A single UPDATE on PostgreSQL; the in-memory test provider does not
        // implement ExecuteUpdate, so it falls back to the tracked save.
        if (database.Database.IsRelational())
        {
            await unreadQuery.ExecuteUpdateAsync(
                setters => setters.SetProperty(message => message.ReadAt, now),
                cancellationToken);
        }
        else
        {
            var unread = await unreadQuery.ToListAsync(cancellationToken);
            if (unread.Count > 0)
            {
                foreach (var message in unread)
                {
                    message.ReadAt = now;
                }
                await database.SaveChangesAsync(cancellationToken);
            }
        }
        return true;
    }

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) =>
        database.DirectMessages.CountAsync(
            message => message.RecipientId == userId && message.ReadAt == null,
            cancellationToken);

    /// <summary>
    /// The owner and playlist behind a shared-playlist card, available only to the
    /// two accounts in that conversation.
    /// </summary>
    public async Task<(Guid OwnerId, Guid PlaylistId)?> GetSharedPlaylistReferenceAsync(
        Guid messageId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var row = await database.DirectMessages
            .AsNoTracking()
            .Where(message => message.Id == messageId
                && message.PlaylistId != null
                && (message.SenderId == userId || message.RecipientId == userId))
            .Select(message => new { message.SenderId, PlaylistId = message.PlaylistId!.Value })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.SenderId, row.PlaylistId);
    }

    private ChatMessage ToChatMessage(
        DirectMessage message,
        IReadOnlyDictionary<Guid, PersonRow> people,
        IReadOnlyDictionary<Guid, Song> songs)
    {
        var sender = people.GetValueOrDefault(message.SenderId);
        var recipient = people.GetValueOrDefault(message.RecipientId);
        return new ChatMessage(
            message.Id,
            sender is null ? new MessagePerson(message.SenderId, "Unknown", false, false) : ToPerson(sender),
            recipient is null ? new MessagePerson(message.RecipientId, "Unknown", false, false) : ToPerson(recipient),
            message.Kind,
            message.SongId is { } songId ? songs.GetValueOrDefault(songId) : null,
            message.ArtistName,
            message.AlbumName,
            message.AlbumArtist,
            message.AlbumCoverUrl,
            message.AlbumUrl,
            message.PlaylistId,
            message.PlaylistName,
            message.PlaylistSongCount,
            message.Text,
            message.CreatedAt,
            // For my own outgoing cards, IsRead means the friend has opened it.
            message.ReadAt is not null);
    }

    private MessagePerson ToPerson(PersonRow person)
    {
        var online = presence.Get(person.Id) is not null
            || (person.LastSeenAt is { } lastSeen
                && lastSeen >= DateTimeOffset.UtcNow.Subtract(PresenceTracker.OnlineWindow));
        return new MessagePerson(person.Id, person.Username, person.HasAvatar, online);
    }

    private async Task<Dictionary<Guid, PersonRow>> PersonRows(
        Guid first,
        Guid second,
        CancellationToken cancellationToken)
    {
        var rows = await database.Users
            .AsNoTracking()
            .Where(user => user.Id == first || user.Id == second)
            .Select(user => new PersonRow(
                user.Id,
                user.Username,
                user.AvatarData != null,
                user.LastSeenAt))
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id);
    }

    private async Task<Dictionary<Guid, PersonRow>> PeopleByIds(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToArray();
        var rows = await database.Users
            .AsNoTracking()
            .Where(user => wanted.Contains(user.Id))
            .Select(user => new PersonRow(
                user.Id,
                user.Username,
                user.AvatarData != null,
                user.LastSeenAt))
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.Id);
    }

    private async Task<Dictionary<Guid, Song>> LoadSongsAsync(
        IEnumerable<DirectMessage> messages,
        CancellationToken cancellationToken)
    {
        var ids = messages
            .Where(message => message.SongId is not null)
            .Select(message => message.SongId!.Value)
            .Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, Song>();
        }

        return await database.Songs
            .AsNoTracking()
            .Where(song => ids.Contains(song.Id))
            .ToDictionaryAsync(song => song.Id, cancellationToken);
    }

    private Task<Song?> LoadSongAsync(Guid? songId, CancellationToken cancellationToken) =>
        songId is { } id
            ? database.Songs.AsNoTracking().FirstOrDefaultAsync(song => song.Id == id, cancellationToken)
            : Task.FromResult<Song?>(null);

    private static string? Trim(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    /// <summary>Only http(s) links are stored, so a card cannot render a data: URL.</summary>
    private static string? SafeUrl(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 500)
        {
            return null;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? trimmed
            : null;
    }

    /// <summary>
    /// A card cover is loaded automatically by the recipient's browser. Keep it to
    /// the Deezer CDN, where shared remote albums come from, so a sender cannot make
    /// that browser probe a private address or phone home with a tracking pixel.
    /// </summary>
    private static string? SafeCoverUrl(string? value)
    {
        var url = SafeUrl(value);
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttps
            && (uri.Host.Equals("dzcdn.net", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".dzcdn.net", StringComparison.OrdinalIgnoreCase))
            ? url
            : null;
    }
}
