using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

public enum PlaylistSongResult
{
    Added,
    AlreadyPresent,
    NotFound
}

public enum PlaylistMemberResult
{
    Added,
    AlreadyMember,
    UserNotFound,
    PlaylistNotFound,
    OwnerCannotBeAdded
}

public sealed class UserLibraryService(MusicDbContext database)
{
    public async Task<PlaylistSummary[]> GetPlaylistsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await database.Playlists
            .AsNoTracking()
            .Where(playlist => playlist.UserId == userId
                || playlist.Members.Any(member => member.UserId == userId))
            .OrderBy(playlist => playlist.Name)
            .Select(playlist => new PlaylistSummary(
                playlist.Id,
                playlist.Name,
                playlist.CreatedAt,
                playlist.UpdatedAt,
                playlist.Songs.Count,
                playlist.CoverData != null,
                playlist.UserId,
                playlist.User.Username,
                playlist.UserId == userId,
                playlist.UserId != userId,
                playlist.IsPublic))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>
    /// A playlist in the caller's library: either their own or one another user
    /// invited them to edit.
    /// </summary>
    public async Task<PlaylistDetails?> GetPlaylistAsync(
        Guid userId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists
            .AsNoTracking()
            .Where(item => item.Id == playlistId
                && (item.UserId == userId || item.Members.Any(member => member.UserId == userId)))
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.CreatedAt,
                item.UpdatedAt,
                HasCover = item.CoverData != null,
                item.UserId,
                OwnerUsername = item.User.Username,
                IsOwner = item.UserId == userId,
                IsMember = item.Members.Any(member => member.UserId == userId),
                item.IsPublic
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (playlist is null)
        {
            return null;
        }

        var songs = await LoadSongsAsync(playlistId, cancellationToken);
        var members = await LoadMembersAsync(playlistId, cancellationToken);

        return new PlaylistDetails(
            playlist.Id,
            playlist.Name,
            playlist.CreatedAt,
            playlist.UpdatedAt,
            playlist.HasCover,
            songs,
            playlist.UserId,
            playlist.OwnerUsername,
            playlist.IsOwner,
            playlist.IsOwner || playlist.IsMember,
            members,
            playlist.IsPublic);
    }

    /// <summary>
    /// Read-only lookup used to show another user's playlist on their profile.
    /// Private playlists are not exposed this way.
    /// </summary>
    public async Task<PlaylistDetails?> GetPlaylistForOwnerAsync(
        Guid ownerId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists
            .AsNoTracking()
            .Where(item => item.Id == playlistId && item.UserId == ownerId && item.IsPublic)
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.CreatedAt,
                item.UpdatedAt,
                HasCover = item.CoverData != null,
                item.UserId,
                OwnerUsername = item.User.Username,
                item.IsPublic
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (playlist is null)
        {
            return null;
        }

        var songs = await LoadSongsAsync(playlistId, cancellationToken);
        return new PlaylistDetails(
            playlist.Id,
            playlist.Name,
            playlist.CreatedAt,
            playlist.UpdatedAt,
            playlist.HasCover,
            songs,
            playlist.UserId,
            playlist.OwnerUsername,
            false,
            false,
            [],
            playlist.IsPublic);
    }

    /// <summary>
    /// Read-only lookup for a playlist shared in a message. The message itself is
    /// the permission, so a private playlist is visible to its recipient too.
    /// </summary>
    public async Task<PlaylistDetails?> GetPlaylistAsSharedAsync(
        Guid ownerId,
        Guid playlistId,
        Guid viewerId,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists
            .AsNoTracking()
            .Where(item => item.Id == playlistId && item.UserId == ownerId)
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.CreatedAt,
                item.UpdatedAt,
                HasCover = item.CoverData != null,
                item.UserId,
                OwnerUsername = item.User.Username,
                item.IsPublic
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (playlist is null)
        {
            return null;
        }

        var songs = await LoadSongsAsync(playlistId, cancellationToken);
        var isOwner = playlist.UserId == viewerId;
        return new PlaylistDetails(
            playlist.Id,
            playlist.Name,
            playlist.CreatedAt,
            playlist.UpdatedAt,
            playlist.HasCover,
            songs,
            playlist.UserId,
            playlist.OwnerUsername,
            isOwner,
            isOwner,
            [],
            playlist.IsPublic);
    }

    public async Task<PlaylistSummary> CreatePlaylistAsync(
        Guid userId,
        CreatePlaylistRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Name))
        {
            throw new ArgumentException("Playlist name is required.");
        }

        var name = request.Name.Trim();
        if (name.Length > 100)
        {
            throw new ArgumentException("Playlist name must be 100 characters or fewer.");
        }

        var now = DateTimeOffset.UtcNow;
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            CreatedAt = now,
            UpdatedAt = now,
            IsPublic = request.IsPublic
        };
        database.Playlists.Add(playlist);
        await database.SaveChangesAsync(cancellationToken);

        var ownerUsername = await GetUsernameAsync(userId, cancellationToken);
        return new PlaylistSummary(
            playlist.Id,
            playlist.Name,
            playlist.CreatedAt,
            playlist.UpdatedAt,
            0,
            false,
            userId,
            ownerUsername,
            true,
            false,
            playlist.IsPublic);
    }

    /// <summary>
    /// Creates a playlist owned by the user and fills it with the given songs, in order.
    /// </summary>
    public async Task<PlaylistSummary> CreatePlaylistWithSongsAsync(
        Guid userId,
        string name,
        IReadOnlyList<Guid> songIds,
        CancellationToken cancellationToken = default)
    {
        var trimmedName = (name ?? string.Empty).Trim();
        if (trimmedName.Length == 0)
        {
            throw new ArgumentException("Playlist name is required.");
        }
        if (trimmedName.Length > 100)
        {
            trimmedName = trimmedName[..100];
        }

        var now = DateTimeOffset.UtcNow;
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = trimmedName,
            CreatedAt = now,
            UpdatedAt = now
        };
        database.Playlists.Add(playlist);

        var position = 0;
        foreach (var songId in songIds)
        {
            database.PlaylistSongs.Add(new PlaylistSong
            {
                Id = Guid.NewGuid(),
                PlaylistId = playlist.Id,
                SongId = songId,
                Position = position++,
                AddedAt = now
            });
        }

        await database.SaveChangesAsync(cancellationToken);
        var ownerUsername = await GetUsernameAsync(userId, cancellationToken);
        return new PlaylistSummary(
            playlist.Id,
            playlist.Name,
            playlist.CreatedAt,
            playlist.UpdatedAt,
            songIds.Count,
            false,
            userId,
            ownerUsername,
            true,
            false,
            playlist.IsPublic);
    }

    /// <summary>
    /// Copies another user's playlist (songs, order and cover) into the
    /// caller's library so they can listen to it without editing the original.
    /// </summary>
    public async Task<PlaylistSummary?> CopyPlaylistAsync(
        Guid requesterId,
        Guid ownerId,
        Guid playlistId,
        string? name,
        CancellationToken cancellationToken = default,
        bool allowPrivate = false)
    {
        var source = await database.Playlists
            .AsNoTracking()
            .Include(playlist => playlist.Songs)
            .SingleOrDefaultAsync(
                playlist => playlist.Id == playlistId
                    && playlist.UserId == ownerId
                    && (allowPrivate
                        || playlist.IsPublic
                        || playlist.Members.Any(member => member.UserId == requesterId)),
                cancellationToken);
        if (source is null)
        {
            return null;
        }

        if (requesterId == ownerId)
        {
            throw new ArgumentException("This playlist is already in your library.");
        }

        var requestedName = (name ?? string.Empty).Trim();
        var copyName = requestedName.Length == 0 ? source.Name : requestedName;
        if (copyName.Length > 100)
        {
            copyName = copyName[..100];
        }

        var now = DateTimeOffset.UtcNow;
        var copy = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = requesterId,
            Name = copyName,
            CreatedAt = now,
            UpdatedAt = now,
            CoverContentType = source.CoverContentType,
            CoverData = source.CoverData,
            IsPublic = source.IsPublic
        };
        database.Playlists.Add(copy);

        var sourceSongs = source.Songs
            .OrderBy(track => track.Position)
            .ThenBy(track => track.AddedAt)
            .ToArray();
        foreach (var track in sourceSongs)
        {
            database.PlaylistSongs.Add(new PlaylistSong
            {
                Id = Guid.NewGuid(),
                PlaylistId = copy.Id,
                SongId = track.SongId,
                Position = track.Position,
                AddedAt = now
            });
        }

        await database.SaveChangesAsync(cancellationToken);
        var requesterUsername = await GetUsernameAsync(requesterId, cancellationToken);
        return new PlaylistSummary(
            copy.Id,
            copy.Name,
            copy.CreatedAt,
            copy.UpdatedAt,
            sourceSongs.Length,
            copy.CoverData is not null,
            requesterId,
            requesterUsername,
            true,
            false,
            copy.IsPublic);
    }

    public async Task<PlaylistMemberInfo[]?> GetMembersAsync(
        Guid viewerId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var canView = await database.Playlists
            .AsNoTracking()
            .AnyAsync(
                playlist => playlist.Id == playlistId
                    && (playlist.UserId == viewerId
                        || playlist.Members.Any(member => member.UserId == viewerId)),
                cancellationToken);
        return canView
            ? await LoadMembersAsync(playlistId, cancellationToken)
            : null;
    }

    public async Task<PlaylistMemberResult> AddMemberAsync(
        Guid ownerId,
        Guid playlistId,
        string? username,
        CancellationToken cancellationToken = default)
    {
        var ownsPlaylist = await database.Playlists
            .AsNoTracking()
            .AnyAsync(
                playlist => playlist.Id == playlistId && playlist.UserId == ownerId,
                cancellationToken);
        if (!ownsPlaylist)
        {
            return PlaylistMemberResult.PlaylistNotFound;
        }

        var normalized = (username ?? string.Empty).Trim();
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Enter the username of the person you want to invite.");
        }

        var member = await database.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(
                user => user.Username.ToLower() == normalized.ToLower(),
                cancellationToken);
        if (member is null)
        {
            return PlaylistMemberResult.UserNotFound;
        }

        if (member.Id == ownerId)
        {
            return PlaylistMemberResult.OwnerCannotBeAdded;
        }

        var alreadyMember = await database.PlaylistMembers
            .AnyAsync(
                entry => entry.PlaylistId == playlistId && entry.UserId == member.Id,
                cancellationToken);
        if (alreadyMember)
        {
            return PlaylistMemberResult.AlreadyMember;
        }

        database.PlaylistMembers.Add(new PlaylistMember
        {
            PlaylistId = playlistId,
            UserId = member.Id,
            AddedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync(cancellationToken);
        return PlaylistMemberResult.Added;
    }

    public async Task<bool> RemoveMemberAsync(
        Guid ownerId,
        Guid playlistId,
        Guid memberUserId,
        CancellationToken cancellationToken = default)
    {
        var ownsPlaylist = await database.Playlists
            .AnyAsync(
                playlist => playlist.Id == playlistId && playlist.UserId == ownerId,
                cancellationToken);
        if (!ownsPlaylist)
        {
            return false;
        }

        var member = await database.PlaylistMembers
            .SingleOrDefaultAsync(
                entry => entry.PlaylistId == playlistId && entry.UserId == memberUserId,
                cancellationToken);
        if (member is null)
        {
            return false;
        }

        database.PlaylistMembers.Remove(member);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Owner-only: show or hide the playlist on the public profile.</summary>
    public async Task<bool> SetVisibilityAsync(
        Guid userId,
        Guid playlistId,
        bool isPublic,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists.SingleOrDefaultAsync(
            item => item.Id == playlistId && item.UserId == userId,
            cancellationToken);
        if (playlist is null)
        {
            return false;
        }

        if (playlist.IsPublic != isPublic)
        {
            playlist.IsPublic = isPublic;
            await database.SaveChangesAsync(cancellationToken);
        }
        return true;
    }

    /// <summary>
    /// Removes the caller from a playlist they were invited to. Owners cannot
    /// leave their own playlist; they delete it instead.
    /// </summary>
    public async Task<bool> LeavePlaylistAsync(
        Guid userId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var isOwner = await database.Playlists
            .AnyAsync(
                playlist => playlist.Id == playlistId && playlist.UserId == userId,
                cancellationToken);
        if (isOwner)
        {
            return false;
        }

        var member = await database.PlaylistMembers
            .SingleOrDefaultAsync(
                entry => entry.PlaylistId == playlistId && entry.UserId == userId,
                cancellationToken);
        if (member is null)
        {
            return false;
        }

        database.PlaylistMembers.Remove(member);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SetPlaylistCoverAsync(
        Guid userId,
        Guid playlistId,
        string contentType,
        byte[] data,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists.SingleOrDefaultAsync(
            item => item.Id == playlistId && item.UserId == userId,
            cancellationToken);
        if (playlist is null)
        {
            return false;
        }

        playlist.CoverContentType = contentType;
        playlist.CoverData = data;
        playlist.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> ClearPlaylistCoverAsync(
        Guid userId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists.SingleOrDefaultAsync(
            item => item.Id == playlistId && item.UserId == userId,
            cancellationToken);
        if (playlist is null)
        {
            return false;
        }

        playlist.CoverContentType = null;
        playlist.CoverData = null;
        playlist.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<(string ContentType, byte[] Data)?> GetPlaylistCoverAsync(
        Guid userId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        // Members can see the cover too; only the owner can change it.
        var cover = await database.Playlists
            .AsNoTracking()
            .Where(playlist => playlist.Id == playlistId
                && (playlist.UserId == userId
                    || playlist.Members.Any(member => member.UserId == userId)))
            .Select(playlist => new { playlist.CoverContentType, playlist.CoverData })
            .SingleOrDefaultAsync(cancellationToken);
        if (cover?.CoverData is null || cover.CoverContentType is null)
        {
            return null;
        }

        return (cover.CoverContentType, cover.CoverData);
    }

    /// <summary>Read-only cover lookup for another user's public playlist.</summary>
    public async Task<(string ContentType, byte[] Data)?> GetPlaylistCoverForOwnerAsync(
        Guid ownerId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var cover = await database.Playlists
            .AsNoTracking()
            .Where(playlist => playlist.Id == playlistId
                && playlist.UserId == ownerId
                && playlist.IsPublic)
            .Select(playlist => new { playlist.CoverContentType, playlist.CoverData })
            .SingleOrDefaultAsync(cancellationToken);
        if (cover?.CoverData is null || cover.CoverContentType is null)
        {
            return null;
        }

        return (cover.CoverContentType, cover.CoverData);
    }

    /// <summary>
    /// Cover lookup without a visibility check. The message endpoints call it only
    /// after proving the caller is one of the two accounts in the conversation, so
    /// a private playlist shared in a message still shows its own cover.
    /// </summary>
    public async Task<(string ContentType, byte[] Data)?> GetSharedPlaylistCoverAsync(
        Guid ownerId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var cover = await database.Playlists
            .AsNoTracking()
            .Where(playlist => playlist.Id == playlistId && playlist.UserId == ownerId)
            .Select(playlist => new { playlist.CoverContentType, playlist.CoverData })
            .SingleOrDefaultAsync(cancellationToken);
        if (cover?.CoverData is null || cover.CoverContentType is null)
        {
            return null;
        }

        return (cover.CoverContentType, cover.CoverData);
    }

    /// <summary>The shared library cover is visible to every listener.</summary>
    public const string LibraryCoverScope = "library";

    /// <summary>The liked cover belongs to one listener.</summary>
    public const string LikedCoverScope = "liked";

    public async Task<bool> SetCollectionCoverAsync(
        string scope,
        Guid userId,
        string contentType,
        byte[] data,
        CancellationToken cancellationToken = default)
    {
        if (!TryCollectionCoverOwner(scope, userId, out var ownerId))
        {
            return false;
        }

        var cover = await database.CollectionCovers.SingleOrDefaultAsync(
            item => item.Scope == scope && item.UserId == ownerId,
            cancellationToken);
        if (cover is null)
        {
            cover = new CollectionCover
            {
                Id = Guid.NewGuid(),
                Scope = scope,
                UserId = ownerId
            };
            database.CollectionCovers.Add(cover);
        }

        cover.ContentType = contentType;
        cover.Data = data;
        cover.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> ClearCollectionCoverAsync(
        string scope,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (!TryCollectionCoverOwner(scope, userId, out var ownerId))
        {
            return false;
        }

        var cover = await database.CollectionCovers.SingleOrDefaultAsync(
            item => item.Scope == scope && item.UserId == ownerId,
            cancellationToken);
        if (cover is null)
        {
            return false;
        }

        database.CollectionCovers.Remove(cover);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<(string ContentType, byte[] Data)?> GetCollectionCoverAsync(
        string scope,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (!TryCollectionCoverOwner(scope, userId, out var ownerId))
        {
            return null;
        }

        var cover = await database.CollectionCovers
            .AsNoTracking()
            .Where(item => item.Scope == scope && item.UserId == ownerId)
            .Select(item => new { item.ContentType, item.Data })
            .SingleOrDefaultAsync(cancellationToken);
        return cover is null ? null : (cover.ContentType, cover.Data);
    }

    /// <summary>Which collection covers exist for the caller, with the time each
    /// was last changed so clients can key their image cache by content.</summary>
    public async Task<(
        bool Library,
        DateTimeOffset? LibraryUpdatedAt,
        bool Liked,
        DateTimeOffset? LikedUpdatedAt)> GetCollectionCoverStateAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var covers = await database.CollectionCovers
            .AsNoTracking()
            .Where(cover => (cover.Scope == LibraryCoverScope && cover.UserId == null)
                || (cover.Scope == LikedCoverScope && cover.UserId == userId))
            .Select(cover => new { cover.Scope, cover.UpdatedAt })
            .ToArrayAsync(cancellationToken);
        var library = covers.FirstOrDefault(cover => cover.Scope == LibraryCoverScope);
        var liked = covers.FirstOrDefault(cover => cover.Scope == LikedCoverScope);
        return (
            library is not null,
            library?.UpdatedAt,
            liked is not null,
            liked?.UpdatedAt);
    }

    private static bool TryCollectionCoverOwner(string scope, Guid userId, out Guid? ownerId)
    {
        switch (scope)
        {
            case LibraryCoverScope:
                ownerId = null;
                return true;
            case LikedCoverScope when userId != Guid.Empty:
                ownerId = userId;
                return true;
            default:
                ownerId = null;
                return false;
        }
    }

    public async Task<bool> DeletePlaylistAsync(
        Guid userId,
        Guid playlistId,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists.SingleOrDefaultAsync(
            item => item.Id == playlistId && item.UserId == userId,
            cancellationToken);
        if (playlist is null)
        {
            return false;
        }

        database.Playlists.Remove(playlist);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<PlaylistSongResult> AddSongAsync(
        Guid userId,
        Guid playlistId,
        Guid songId,
        bool allowDuplicate = false,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists
            .SingleOrDefaultAsync(item => item.Id == playlistId, cancellationToken);
        var canEdit = playlist is not null
            && (playlist.UserId == userId
                || await database.PlaylistMembers.AnyAsync(
                    member => member.PlaylistId == playlistId && member.UserId == userId,
                    cancellationToken));
        var songExists = await database.Songs.AnyAsync(song => song.Id == songId, cancellationToken);
        if (!canEdit || !songExists)
        {
            return PlaylistSongResult.NotFound;
        }

        var alreadyPresent = await database.PlaylistSongs.AnyAsync(
            track => track.PlaylistId == playlistId && track.SongId == songId,
            cancellationToken);
        if (alreadyPresent && !allowDuplicate)
        {
            return PlaylistSongResult.AlreadyPresent;
        }

        var position = await database.PlaylistSongs
            .Where(track => track.PlaylistId == playlistId)
            .Select(track => (int?)track.Position)
            .MaxAsync(cancellationToken) ?? -1;
        database.PlaylistSongs.Add(new PlaylistSong
        {
            Id = Guid.NewGuid(),
            PlaylistId = playlistId,
            SongId = songId,
            Position = position + 1,
            AddedAt = DateTimeOffset.UtcNow
        });

        playlist!.UpdatedAt = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        return PlaylistSongResult.Added;
    }

    public async Task<bool> RemoveSongAsync(
        Guid userId,
        Guid playlistId,
        Guid songId,
        CancellationToken cancellationToken = default)
    {
        var playlist = await database.Playlists
            .SingleOrDefaultAsync(item => item.Id == playlistId, cancellationToken);
        var canEdit = playlist is not null
            && (playlist.UserId == userId
                || await database.PlaylistMembers.AnyAsync(
                    member => member.PlaylistId == playlistId && member.UserId == userId,
                    cancellationToken));
        if (!canEdit)
        {
            return false;
        }

        var track = await database.PlaylistSongs
            .Where(item => item.PlaylistId == playlistId && item.SongId == songId)
            .OrderBy(item => item.Position)
            .FirstOrDefaultAsync(cancellationToken);
        if (track is not null)
        {
            database.PlaylistSongs.Remove(track);
            playlist!.UpdatedAt = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public Task<Song[]> GetLikedSongsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        database.LikedSongs
            .AsNoTracking()
            .Where(like => like.UserId == userId)
            .OrderByDescending(like => like.LikedAt)
            .ThenBy(like => like.Song.Title)
            .Select(like => like.Song)
            .ToArrayAsync(cancellationToken);

    public async Task<bool> LikeSongAsync(
        Guid userId,
        Guid songId,
        CancellationToken cancellationToken = default)
    {
        var songExists = await database.Songs.AnyAsync(song => song.Id == songId, cancellationToken);
        if (!songExists)
        {
            return false;
        }

        var alreadyLiked = await database.LikedSongs.AnyAsync(
            like => like.UserId == userId && like.SongId == songId,
            cancellationToken);
        if (!alreadyLiked)
        {
            database.LikedSongs.Add(new LikedSong
            {
                UserId = userId,
                SongId = songId,
                LikedAt = DateTimeOffset.UtcNow
            });
            await database.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public async Task UnlikeSongAsync(
        Guid userId,
        Guid songId,
        CancellationToken cancellationToken = default)
    {
        var like = await database.LikedSongs.SingleOrDefaultAsync(
            item => item.UserId == userId && item.SongId == songId,
            cancellationToken);
        if (like is null)
        {
            return;
        }

        database.LikedSongs.Remove(like);
        await database.SaveChangesAsync(cancellationToken);
    }

    public Task<SongRatingInfo[]> GetRatingsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        database.SongRatings
            .AsNoTracking()
            .Where(rating => rating.UserId == userId)
            .OrderByDescending(rating => rating.RatedAt)
            .Select(rating => new SongRatingInfo(rating.SongId, rating.Rating))
            .ToArrayAsync(cancellationToken);

    public async Task<bool> RateSongAsync(
        Guid userId,
        Guid songId,
        int ratingValue,
        CancellationToken cancellationToken = default)
    {
        if (ratingValue is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(ratingValue), "A rating must be between 1 and 5.");
        }

        var songExists = await database.Songs.AnyAsync(song => song.Id == songId, cancellationToken);
        if (!songExists)
        {
            return false;
        }

        var rating = await database.SongRatings.SingleOrDefaultAsync(
            item => item.UserId == userId && item.SongId == songId,
            cancellationToken);
        if (rating is null)
        {
            database.SongRatings.Add(new SongRating
            {
                UserId = userId,
                SongId = songId,
                Rating = ratingValue,
                RatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            rating.Rating = ratingValue;
            rating.RatedAt = DateTimeOffset.UtcNow;
        }

        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task ClearRatingAsync(
        Guid userId,
        Guid songId,
        CancellationToken cancellationToken = default)
    {
        var rating = await database.SongRatings.SingleOrDefaultAsync(
            item => item.UserId == userId && item.SongId == songId,
            cancellationToken);
        if (rating is null)
        {
            return;
        }

        database.SongRatings.Remove(rating);
        await database.SaveChangesAsync(cancellationToken);
    }

    private Task<Song[]> LoadSongsAsync(Guid playlistId, CancellationToken cancellationToken) =>
        database.PlaylistSongs
            .AsNoTracking()
            .Where(track => track.PlaylistId == playlistId)
            .OrderBy(track => track.Position)
            .ThenBy(track => track.AddedAt)
            .ThenBy(track => track.SongId)
            .Select(track => track.Song)
            .ToArrayAsync(cancellationToken);

    private async Task<PlaylistMemberInfo[]> LoadMembersAsync(
        Guid playlistId,
        CancellationToken cancellationToken)
    {
        var owner = await database.Playlists
            .AsNoTracking()
            .Where(playlist => playlist.Id == playlistId)
            .Select(playlist => new PlaylistMemberInfo(
                playlist.UserId,
                playlist.User.Username,
                playlist.User.AvatarData != null,
                true))
            .SingleAsync(cancellationToken);

        var members = await database.PlaylistMembers
            .AsNoTracking()
            .Where(member => member.PlaylistId == playlistId)
            .OrderBy(member => member.AddedAt)
            .Select(member => new PlaylistMemberInfo(
                member.UserId,
                member.User.Username,
                member.User.AvatarData != null,
                false))
            .ToArrayAsync(cancellationToken);

        return [owner, .. members];
    }

    private async Task<string> GetUsernameAsync(Guid userId, CancellationToken cancellationToken) =>
        await database.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.Username)
            .SingleOrDefaultAsync(cancellationToken)
        ?? "Unknown";
}
