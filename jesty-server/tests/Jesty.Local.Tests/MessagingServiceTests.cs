using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class MessagingServiceTests
{
    [Fact]
    public async Task SendingASongCardStartsAConversationWithAnUnreadMessage()
    {
        await using var database = CreateDatabase();
        var sender = AddUser(database, "alice");
        var recipient = AddUser(database, "bob");
        var song = AddSong(database, "First Train", "City Lights");
        var service = new MessagingService(database, new PresenceTracker(TimeProvider.System));

        var message = await service.SendAsync(
            sender.Id,
            new SendMessageRequest(recipient.Id, MessageKinds.Song, SongId: song.Id, Text: " Listen "));

        Assert.NotNull(message);
        Assert.Equal(MessageKinds.Song, message!.Kind);
        Assert.Equal(song.Id, message.Song?.Id);
        Assert.Equal("Listen", message.Text);
        Assert.False(message.IsRead);

        var conversation = await service.GetConversationAsync(recipient.Id, sender.Id);
        var row = Assert.Single(conversation!);
        Assert.Equal(sender.Id, row.Sender.UserId);
        Assert.Equal(recipient.Id, row.Recipient.UserId);
        Assert.Equal(song.Id, row.Song?.Id);

        Assert.Equal(1, await service.GetUnreadCountAsync(recipient.Id));
        var thread = Assert.Single(await service.GetThreadsAsync(recipient.Id));
        Assert.Equal(sender.Username, thread.Person.Username);
        Assert.Equal(1, thread.UnreadCount);

        Assert.True(await service.MarkReadAsync(recipient.Id, sender.Id));
        Assert.Equal(0, await service.GetUnreadCountAsync(recipient.Id));
    }

    [Fact]
    public async Task APlaylistCardCarriesItsSnapshotAndOnlyTheOwnerMayShareIt()
    {
        await using var database = CreateDatabase();
        var sender = AddUser(database, "alice");
        var recipient = AddUser(database, "bob");
        var stranger = AddUser(database, "carol");
        var first = AddSong(database, "First Train", "City Lights");
        var second = AddSong(database, "Quiet Orbit", "Soft Circuits");
        var playlist = AddPlaylist(database, sender.Id, "Night drive", first, second);
        var service = new MessagingService(database, new PresenceTracker(TimeProvider.System));

        var message = await service.SendAsync(
            sender.Id,
            new SendMessageRequest(recipient.Id, MessageKinds.Playlist, PlaylistId: playlist.Id));

        Assert.NotNull(message);
        Assert.Equal(playlist.Id, message!.PlaylistId);
        Assert.Equal("Night drive", message.PlaylistName);
        Assert.Equal(2, message.PlaylistSongCount);
        Assert.Equal(first.Id, message.Song?.Id);

        var reference = await service.GetSharedPlaylistReferenceAsync(message.Id, recipient.Id);
        Assert.NotNull(reference);
        Assert.Equal(sender.Id, reference!.Value.OwnerId);
        Assert.Equal(playlist.Id, reference.Value.PlaylistId);
        // A third account in the conversation is not a party to the card.
        Assert.Null(await service.GetSharedPlaylistReferenceAsync(message.Id, stranger.Id));
        // Nobody can share a playlist they do not own.
        Assert.Null(await service.SendAsync(
            stranger.Id,
            new SendMessageRequest(recipient.Id, MessageKinds.Playlist, PlaylistId: playlist.Id)));
    }

    [Fact]
    public async Task AlbumCardsOnlyKeepCoversFromTheDeezerCdn()
    {
        await using var database = CreateDatabase();
        var sender = AddUser(database, "alice");
        var recipient = AddUser(database, "bob");
        var service = new MessagingService(database, new PresenceTracker(TimeProvider.System));

        var allowed = await service.SendAsync(
            sender.Id,
            new SendMessageRequest(
                recipient.Id,
                MessageKinds.Album,
                Album: "Night drive",
                AlbumCoverUrl: "https://e-cdns-images.dzcdn.net/images/cover/abc/500x500.jpg",
                AlbumUrl: "https://www.deezer.com/album/1"));
        var blocked = await service.SendAsync(
            sender.Id,
            new SendMessageRequest(
                recipient.Id,
                MessageKinds.Album,
                Album: "Probe",
                AlbumCoverUrl: "http://192.168.1.1/track.gif",
                AlbumUrl: "https://example.com/album"));

        Assert.NotNull(allowed);
        Assert.Equal(
            "https://e-cdns-images.dzcdn.net/images/cover/abc/500x500.jpg",
            allowed!.AlbumCoverUrl);
        Assert.NotNull(blocked);
        // The recipient's browser loads this image automatically, so a private
        // address or tracking pixel is dropped.
        Assert.Null(blocked!.AlbumCoverUrl);
        // The click-through link is still kept; only the auto-loaded image is restricted.
        Assert.Equal("https://example.com/album", blocked.AlbumUrl);
    }

    [Fact]
    public async Task EmptyOrSelfAddressedMessagesAreRejected()
    {
        await using var database = CreateDatabase();
        var sender = AddUser(database, "alice");
        var recipient = AddUser(database, "bob");
        var service = new MessagingService(database, new PresenceTracker(TimeProvider.System));

        Assert.Null(await service.SendAsync(
            sender.Id,
            new SendMessageRequest(recipient.Id, MessageKinds.Text, Text: "   ")));
        Assert.Null(await service.SendAsync(
            sender.Id,
            new SendMessageRequest(sender.Id, MessageKinds.Text, Text: "Note to self")));
        Assert.Empty(database.DirectMessages);
    }

    [Fact]
    public async Task ARemoteAlbumCardKeepsItsArtworkAndDeezerLink()
    {
        await using var database = CreateDatabase();
        var sender = AddUser(database, "alice");
        var recipient = AddUser(database, "bob");
        var service = new MessagingService(database, new PresenceTracker(TimeProvider.System));

        var message = await service.SendAsync(
            sender.Id,
            new SendMessageRequest(
                recipient.Id,
                MessageKinds.Album,
                Album: "Far Away EP",
                AlbumArtist: "City Lights",
                AlbumCoverUrl: "https://cdn-images.dzcdn.net/far-away.jpg",
                AlbumUrl: "https://www.deezer.com/album/9"));

        Assert.NotNull(message);
        // Nothing in the library: the card travels with the remote artwork and link.
        Assert.Null(message!.Song);
        Assert.Equal("Far Away EP", message.Album);
        Assert.Equal("https://cdn-images.dzcdn.net/far-away.jpg", message.AlbumCoverUrl);
        Assert.Equal("https://www.deezer.com/album/9", message.AlbumUrl);

        // A non-http link is dropped so the card cannot render a javascript: URL.
        var unsafeMessage = await service.SendAsync(
            sender.Id,
            new SendMessageRequest(
                recipient.Id,
                MessageKinds.Album,
                Album: "Unsafe",
                AlbumUrl: "javascript:alert(1)"));
        Assert.NotNull(unsafeMessage);
        Assert.Null(unsafeMessage!.AlbumUrl);
    }

    private static UserAccount AddUser(MusicDbContext database, string username)
    {
        var user = new UserAccount
        {
            Id = Guid.NewGuid(),
            Username = username,
            PasswordHash = "hash",
            Role = UserRoles.User,
            CreatedAt = DateTimeOffset.UtcNow
        };
        database.Users.Add(user);
        database.SaveChanges();
        return user;
    }

    private static Song AddSong(MusicDbContext database, string title, string artist)
    {
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            FilePath = $"/music/{title.Replace(' ', '-').ToLowerInvariant()}.mp3",
            Format = "mp3",
            DurationSeconds = 180,
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        database.SaveChanges();
        return song;
    }

    private static Playlist AddPlaylist(
        MusicDbContext database,
        Guid ownerId,
        string name,
        params Song[] songs)
    {
        var now = DateTimeOffset.UtcNow;
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = ownerId,
            Name = name,
            CreatedAt = now,
            UpdatedAt = now
        };
        database.Playlists.Add(playlist);
        for (var index = 0; index < songs.Length; index++)
        {
            database.PlaylistSongs.Add(new PlaylistSong
            {
                Id = Guid.NewGuid(),
                PlaylistId = playlist.Id,
                SongId = songs[index].Id,
                Position = index,
                AddedAt = now
            });
        }

        database.SaveChanges();
        return playlist;
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
