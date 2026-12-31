using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class LibraryQueryServiceTests
{
    [Fact]
    public async Task MetaSwitchesToPagedModeAboveTheThresholdAndHonoursAnOverride()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Alpha", "Artist A", "Album One", 1),
            Song("Beta", "Artist B", "Album Two", 2),
            Song("Gamma", "Artist C", "Album Three", 3));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var full = await service.GetMetaAsync(threshold: 5);
        Assert.Equal(3, full.SongCount);
        Assert.Equal("full", full.SearchMode);
        Assert.Equal("full", (await service.GetMetaAsync(10, "full")).SearchMode);
        Assert.Equal("paged", (await service.GetMetaAsync(10, "paged")).SearchMode);
        Assert.Equal("full", (await service.GetMetaAsync(2, "full")).SearchMode);
        Assert.Equal("paged", (await service.GetMetaAsync(2)).SearchMode);
        Assert.NotEqual("0", full.LibraryVersion);
    }

    [Fact]
    public async Task MetaCarriesPerUserVersionsOnlyForTheListener()
    {
        await using var database = CreateDatabase();
        var listener = new UserAccount { Id = Guid.NewGuid(), Username = "listener" };
        var other = new UserAccount { Id = Guid.NewGuid(), Username = "other" };
        var song = Song("Alpha", "Artist A", "Weekend", 1);
        database.Users.AddRange(listener, other);
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);
        var anonymous = await service.GetMetaAsync(threshold: 5);
        Assert.Equal(string.Empty, anonymous.LikedVersion);

        var initial = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.Equal("0", initial.LikedVersion);
        Assert.Equal("0", initial.RatingsVersion);
        Assert.Equal("0.0", initial.MessagesVersion);
        Assert.NotEqual(string.Empty, initial.ProfileVersion);

        database.LikedSongs.Add(new LikedSong
        {
            UserId = listener.Id,
            SongId = song.Id,
            LikedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
        var liked = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(initial.LikedVersion, liked.LikedVersion);
        Assert.Equal("0", (await service.GetMetaAsync(5, userId: other.Id)).LikedVersion);

        database.SongRatings.Add(new SongRating
        {
            UserId = listener.Id,
            SongId = song.Id,
            Rating = 4,
            RatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
        var rated = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(liked.RatingsVersion, rated.RatingsVersion);

        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = listener.Id,
            Name = "Road",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        database.Playlists.Add(playlist);
        await database.SaveChangesAsync();
        var withPlaylist = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(rated.PlaylistsVersion, withPlaylist.PlaylistsVersion);

        // A song added to a playlist the listener is only a member of still counts.
        var shared = new Playlist
        {
            Id = Guid.NewGuid(),
            UserId = other.Id,
            Name = "Shared",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        database.Playlists.Add(shared);
        database.PlaylistMembers.Add(new PlaylistMember
        {
            PlaylistId = shared.Id,
            UserId = listener.Id,
            AddedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
        var withMember = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(withPlaylist.PlaylistsVersion, withMember.PlaylistsVersion);

        database.DirectMessages.Add(new DirectMessage
        {
            Id = Guid.NewGuid(),
            SenderId = other.Id,
            RecipientId = listener.Id,
            Text = "hi",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
        var messaged = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(withMember.MessagesVersion, messaged.MessagesVersion);
        var otherMessages = (await service.GetMetaAsync(5, userId: other.Id)).MessagesVersion;
        Assert.NotEqual("0.0", otherMessages);
        // Unread count is per listener, so the two stamps differ.
        Assert.NotEqual(messaged.MessagesVersion, otherMessages);

        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = listener.Id,
            SongId = song.Id,
            PlayedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
        var played = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(messaged.HomeVersion, played.HomeVersion);

        listener.TasteConfigured = true;
        await database.SaveChangesAsync();
        var profiled = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(played.ProfileVersion, profiled.ProfileVersion);

        database.SharedPlaylists.Add(new SharedPlaylist
        {
            Id = Guid.NewGuid(),
            PeerId = Guid.NewGuid(),
            RemotePlaylistId = Guid.NewGuid(),
            Name = "Peer mix",
            RemoteUpdatedAt = DateTimeOffset.UtcNow,
            SyncedAt = DateTimeOffset.UtcNow
        });
        await database.SaveChangesAsync();
        var sharedAfter = await service.GetMetaAsync(5, userId: listener.Id);
        Assert.NotEqual(profiled.SharedPlaylistsVersion, sharedAfter.SharedPlaylistsVersion);
    }

    [Fact]
    public async Task QueryPagesSearchAndSortSongs()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Alpha", "Artist A", "Weekend", 1, folder: "Synth"),
            Song("Beta", "Artist B", "Morning", 2, folder: "Jazz"),
            Song("Gamma", "Artist A", "Weekend", 3, folder: "Synth"),
            Song("Delta", "Artist C", "Night", 4, folder: "Rock"),
            Song("Epsilon", "Artist D", "Morning", 5, folder: "Jazz"));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var first = await service.QueryAsync(new LibrarySongsQuery(Page: 1, PageSize: 2));
        Assert.Equal(5, first.Total);
        Assert.Equal(2, first.Songs.Length);
        Assert.True(first.HasMore);
        Assert.Equal(["Alpha", "Beta"], first.Songs.Select(song => song.Title).ToArray());

        var second = await service.QueryAsync(new LibrarySongsQuery(Page: 2, PageSize: 2));
        Assert.Equal(["Delta", "Epsilon"], second.Songs.Select(song => song.Title).ToArray());
        Assert.True(second.HasMore);

        var third = await service.QueryAsync(new LibrarySongsQuery(Page: 3, PageSize: 2));
        Assert.Equal(["Gamma"], third.Songs.Select(song => song.Title).ToArray());
        Assert.False(third.HasMore);

        var search = await service.QueryAsync(new LibrarySongsQuery(Search: "weekend artist a"));
        Assert.Equal(["Alpha", "Gamma"], search.Songs.Select(song => song.Title).ToArray());

        var album = await service.QueryAsync(new LibrarySongsQuery(Search: "morning"));
        Assert.Equal(2, album.Total);

        var folder = await service.QueryAsync(new LibrarySongsQuery(Search: "synth"));
        Assert.Equal(2, folder.Total);

        var sorted = await service.QueryAsync(new LibrarySongsQuery(
            Sort: "added",
            Direction: "desc",
            PageSize: 5));
        Assert.Equal(
            ["Epsilon", "Delta", "Gamma", "Beta", "Alpha"],
            sorted.Songs.Select(song => song.Title).ToArray());

        var filteredAlbum = await service.QueryAsync(new LibrarySongsQuery(Album: "morning"));
        Assert.Equal(2, filteredAlbum.Total);

        var clamped = await service.QueryAsync(new LibrarySongsQuery(PageSize: 9999));
        Assert.Equal(LibraryQueryService.MaxPageSize, clamped.PageSize);
    }

    [Fact]
    public async Task QueryAlbumFilterMatchesPunctuationOnlyAlbumsExactly()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Plus", "Artist A", "+", 1),
            Song("Divide", "Artist B", "÷", 2),
            Song("Question", "Artist C", "?", 3),
            Song("Plain", "Artist D", "Weekend", 4));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var plus = await service.QueryAsync(new LibrarySongsQuery(Album: "+"));
        Assert.Equal(1, plus.Total);
        Assert.Equal(["Plus"], plus.Songs.Select(song => song.Title).ToArray());

        var divide = await service.QueryAsync(new LibrarySongsQuery(Album: "÷"));
        Assert.Equal(["Divide"], divide.Songs.Select(song => song.Title).ToArray());

        var question = await service.QueryAsync(new LibrarySongsQuery(Album: "?"));
        Assert.Equal(["Question"], question.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task QueryBeyondTheLastPageReturnsEmptyWithoutOverflow()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var first = Song("Alpha", "Artist A", "Weekend", 1);
        var second = Song("Beta", "Artist B", "Morning", 2);
        database.Songs.AddRange(first, second);
        database.LikedSongs.AddRange(
            new LikedSong { UserId = userId, SongId = first.Id, LikedAt = DateTimeOffset.UtcNow },
            new LikedSong { UserId = userId, SongId = second.Id, LikedAt = DateTimeOffset.UtcNow });
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var page = await service.QueryAsync(new LibrarySongsQuery(Page: int.MaxValue, PageSize: 200));
        Assert.Empty(page.Songs);
        Assert.Equal(2, page.Total);
        Assert.False(page.HasMore);

        var liked = await service.QueryLikedAsync(
            userId,
            new LibrarySongsQuery(Page: int.MaxValue, PageSize: 200));
        Assert.Empty(liked.Songs);
        Assert.Equal(2, liked.Total);
        Assert.False(liked.HasMore);
    }

    [Fact]
    public async Task QuerySearchFoldsDiacriticsAndIgnoresTheLibraryRootPath()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Acasă", "Smiley", "Album Acasă", 1, folder: "Rock"),
            Song("Morning", "Artist B", "Morning", 2, folder: "Jazz"));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database, "/music");

        var diacritics = await service.QueryAsync(new LibrarySongsQuery(Search: "acasa"));
        Assert.Equal(["Acasă"], diacritics.Songs.Select(song => song.Title).ToArray());

        var rootName = await service.QueryAsync(new LibrarySongsQuery(Search: "music"));
        Assert.Equal(0, rootName.Total);

        var folder = await service.QueryAsync(new LibrarySongsQuery(Search: "rock"));
        Assert.Equal(["Acasă"], folder.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task QueryArtistFilterMatchesLeadCreditsAndFoldsDiacritics()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Lead", "City Lights", "Album", 1),
            Song("Feature", "City Lights feat. Soft Circuits", "Album", 2),
            Song("Comma", "City Lights, Soft Circuits", "Album", 3),
            Song("Guest only", "Soft Circuits feat. City Lights", "Album", 4),
            Song("Different", "City Lights Tribute", "Album", 5),
            Song("Accent", "Acasă", "Album", 6));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var lead = await service.QueryAsync(new LibrarySongsQuery(Artist: "city lights"));
        Assert.Equal(
            ["Comma", "Feature", "Lead"],
            lead.Songs.Select(song => song.Title).ToArray());

        var accent = await service.QueryAsync(new LibrarySongsQuery(Artist: "acasa"));
        Assert.Equal(["Accent"], accent.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task QuerySearchIgnoresApostrophesAndPunctuation()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Wouldn't Stop", "Guns N' Roses", "Hello, World!", 1),
            Song("Other", "Different", "Album", 2));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var title = await service.QueryAsync(new LibrarySongsQuery(Search: "wouldnt"));
        Assert.Equal(["Wouldn't Stop"], title.Songs.Select(song => song.Title).ToArray());

        var combined = await service.QueryAsync(
            new LibrarySongsQuery(Search: "guns n roses hello world"));
        Assert.Equal(["Wouldn't Stop"], combined.Songs.Select(song => song.Title).ToArray());

        var artists = await service.SearchArtistsAsync("guns n roses");
        Assert.Equal(["Guns N' Roses"], artists.Select(artist => artist.Name).ToArray());

        var album = await service.QueryAsync(new LibrarySongsQuery(Album: "hello world"));
        Assert.Equal(["Wouldn't Stop"], album.Songs.Select(song => song.Title).ToArray());
    }

    [Fact]
    public async Task SearchArtistsGroupsLeadCreditsFoldsDiacriticsAndRanksExactFirst()
    {
        await using var database = CreateDatabase();
        database.Songs.AddRange(
            Song("Track 1", "Smiley", "Album 1", 1),
            Song("Track 2", "Smiley feat. Alex Velea", "Album 2", 2),
            Song("Track 3", "Smiley, Connect-R", "Album 3", 3),
            Song("Track 4", "Smiley Band", "Album 4", 4),
            Song("Track 5", "Other feat. Smiley", "Album 5", 5),
            Song("Track 6", "Ștefan Bănică", "Album 6", 6),
            Song("Track 7", "Travis Scott, The Weeknd, Future", "Album 7", 7),
            Song("Track 8", "Travis Scott", "Album 8", 8),
            Song("Track 9", "Tyler, The Creator", "Album 9", 9),
            Song("Track 10", "The Weeknd, Travis Scott, Florence + The Machine", "Album 10", 10),
            Song("Track 11", "Florence + The Machine", "Album 11", 11),
            Song("Track 12", "Earth, Wind & Fire", "Album 12", 12));
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);

        var smiley = await service.SearchArtistsAsync("smiley");
        Assert.Equal(["Smiley", "Smiley Band"], smiley.Select(artist => artist.Name).ToArray());
        Assert.Equal(3, smiley[0].SongCount);
        Assert.NotNull(smiley[0].CoverSongId);

        var diacritics = await service.SearchArtistsAsync("stefan");
        Assert.Equal(["Ștefan Bănică"], diacritics.Select(artist => artist.Name).ToArray());
        // Combined credits open the lead act only, never the whole guest list.
        var travis = await service.SearchArtistsAsync("travis");
        Assert.Equal(["Travis Scott"], travis.Select(artist => artist.Name).ToArray());
        Assert.Equal(2, travis[0].SongCount);
        // A co-credit containing a "+" in a later act still opens its lead.
        var weeknd = await service.SearchArtistsAsync("the weeknd");
        Assert.Equal(["The Weeknd"], weeknd.Select(artist => artist.Name).ToArray());
        // A connector with no comma keeps the act whole.
        var florence = await service.SearchArtistsAsync("florence");
        Assert.Equal(["Florence + The Machine"], florence.Select(artist => artist.Name).ToArray());
        // A real stage name that contains a comma is still one artist.
        var tyler = await service.SearchArtistsAsync("tyler");
        Assert.Equal(["Tyler, The Creator"], tyler.Select(artist => artist.Name).ToArray());
        var earth = await service.SearchArtistsAsync("earth");
        Assert.Equal(["Earth, Wind & Fire"], earth.Select(artist => artist.Name).ToArray());
        Assert.Empty(await service.SearchArtistsAsync("s"));
    }

    [Fact]
    public async Task QueryLikedPagesAndSearchesTheListenersLikes()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var otherUser = Guid.NewGuid();
        var first = Song("Alpha", "Artist A", "Weekend", 1);
        var second = Song("Beta", "Artist B", "Morning", 2);
        var third = Song("Gamma", "Artist C", "Night", 3);
        database.Songs.AddRange(first, second, third);
        database.LikedSongs.AddRange(
            new LikedSong { UserId = userId, SongId = first.Id, LikedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) },
            new LikedSong { UserId = userId, SongId = second.Id, LikedAt = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero) },
            new LikedSong { UserId = userId, SongId = third.Id, LikedAt = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero) },
            new LikedSong { UserId = otherUser, SongId = first.Id, LikedAt = new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero) });
        await database.SaveChangesAsync();

        var service = new LibraryQueryService(database);
        var firstPage = await service.QueryLikedAsync(userId, new LibrarySongsQuery(PageSize: 2));
        Assert.Equal(3, firstPage.Total);
        Assert.Equal(["Beta", "Gamma"], firstPage.Songs.Select(song => song.Title).ToArray());
        Assert.True(firstPage.HasMore);

        var search = await service.QueryLikedAsync(userId, new LibrarySongsQuery(Search: "alpha"));
        Assert.Equal(["Alpha"], search.Songs.Select(song => song.Title).ToArray());

        var sorted = await service.QueryLikedAsync(
            userId,
            new LibrarySongsQuery(Sort: "title", Direction: "asc", PageSize: 10));
        Assert.Equal(["Alpha", "Beta", "Gamma"], sorted.Songs.Select(song => song.Title).ToArray());

        var byArtist = await service.QueryLikedAsync(userId, new LibrarySongsQuery(Artist: "artist a"));
        Assert.Equal(["Alpha"], byArtist.Songs.Select(song => song.Title).ToArray());

        var byAlbum = await service.QueryLikedAsync(userId, new LibrarySongsQuery(Album: "morning"));
        Assert.Equal(["Beta"], byAlbum.Songs.Select(song => song.Title).ToArray());

        var oldestFirst = await service.QueryLikedAsync(
            userId,
            new LibrarySongsQuery(Direction: "asc", PageSize: 10));
        Assert.Equal(["Alpha", "Gamma", "Beta"], oldestFirst.Songs.Select(song => song.Title).ToArray());
    }

    private static Song Song(
        string title,
        string artist,
        string album,
        int order,
        string folder = "Music") =>
        new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            Album = album,
            Genre = "Pop",
            FilePath = $"/music/{folder}/{title}.mp3",
            Format = "mp3",
            IndexedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(order),
            ModifiedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(order),
        };

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
