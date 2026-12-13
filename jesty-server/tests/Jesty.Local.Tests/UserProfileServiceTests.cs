using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class UserProfileServiceTests
{
    [Fact]
    public async Task ProfileAggregatesOnlyTheRequestedUsersPublicActivity()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var firstSong = new Song
        {
            Id = Guid.NewGuid(),
            Title = "First Train",
            Artist = "City Lights",
            FilePath = "/music/first.mp3"
        };
        var secondSong = new Song
        {
            Id = Guid.NewGuid(),
            Title = "Quiet Orbit",
            Artist = "Soft Circuits",
            FilePath = "/music/second.mp3"
        };
        var now = DateTimeOffset.UtcNow;
        database.Users.AddRange(
            new UserAccount
            {
                Id = userId,
                Username = "david",
                Email = "david@example.com",
                PasswordHash = "hash",
                CreatedAt = now.AddDays(-10),
                LastSeenAt = now,
                CurrentSongId = firstSong.Id,
                AvatarContentType = "image/png",
                AvatarData = [1]
            },
            new UserAccount
            {
                Id = otherUserId,
                Username = "ana",
                Email = "ana@example.com",
                PasswordHash = "hash",
                CreatedAt = now.AddDays(-2)
            });
        database.Songs.AddRange(firstSong, secondSong);
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = firstSong.Id,
            LikedAt = now.AddHours(-1)
        });
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = firstSong.Id,
                PlayedAt = now.AddMinutes(-5)
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = secondSong.Id,
                PlayedAt = now.AddMinutes(-2)
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = otherUserId,
                SongId = secondSong.Id,
                PlayedAt = now.AddMinutes(-1)
            });
        await database.SaveChangesAsync();

        var library = new UserLibraryService(database);
        var playlist = await library.CreatePlaylistAsync(userId, new CreatePlaylistRequest("Mix"));
        await library.AddSongAsync(userId, playlist.Id, firstSong.Id);
        await library.CreatePlaylistAsync(otherUserId, new CreatePlaylistRequest("Not mine"));
        await library.SetPlaylistCoverAsync(userId, playlist.Id, "image/png", [1, 2, 3]);

        var profiles = new UserProfileService(database, new PresenceTracker(TimeProvider.System));
        var profile = await profiles.GetAsync(userId);

        Assert.NotNull(profile);
        Assert.Equal("david", profile!.Username);
        Assert.Equal(now.AddDays(-10), profile.CreatedAt);
        Assert.True(profile.IsOnline);
        Assert.True(profile.HasAvatar);
        Assert.Equal(firstSong.Id, profile.CurrentSong?.Id);
        Assert.Equal(1, profile.PlaylistCount);
        Assert.Equal("Mix", Assert.Single(profile.Playlists).Name);
        Assert.Equal(1, profile.Playlists[0].SongCount);
        Assert.True(profile.Playlists[0].HasCover);
        Assert.Equal(1, profile.LikedSongCount);
        Assert.Equal(2, profile.PlayCount);
        Assert.Equal(2, profile.RecentPlays.Length);
        Assert.Equal(secondSong.Id, profile.RecentPlays[0].Song.Id);
        Assert.Contains(profile.FavoriteArtists, artist => artist.Name == "City Lights" && artist.PlayCount == 1);
        Assert.Contains(profile.FavoriteArtists, artist => artist.Name == "Soft Circuits" && artist.PlayCount == 1);
        Assert.Equal(2, profile.FavoriteArtists.Length);

        Assert.Null(await profiles.GetAsync(Guid.NewGuid()));

        var otherPlaylist = await library.GetPlaylistForOwnerAsync(userId, playlist.Id);
        Assert.NotNull(otherPlaylist);
        Assert.Equal(firstSong.Id, Assert.Single(otherPlaylist!.Songs).Id);
        Assert.Null(await library.GetPlaylistForOwnerAsync(otherUserId, playlist.Id));

        Assert.NotNull(await library.GetPlaylistCoverForOwnerAsync(userId, playlist.Id));
        Assert.Null(await library.GetPlaylistCoverForOwnerAsync(otherUserId, playlist.Id));
    }

    [Fact]
    public async Task ProfileShowsTheRadioStationWhileItIsPlaying()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = "david",
            Email = "david@example.com",
            PasswordHash = "hash",
            CreatedAt = now.AddDays(-10),
            LastSeenAt = now
        });
        await database.SaveChangesAsync();

        var presence = new PresenceTracker(TimeProvider.System);
        presence.Report(
            userId,
            "desktop",
            null,
            isPlaying: true,
            radioName: "RTL",
            radioDetail: "France · généraliste");

        var profile = await new UserProfileService(database, presence).GetAsync(userId);

        Assert.NotNull(profile);
        Assert.Null(profile!.CurrentSong);
        Assert.Equal("RTL", profile.RadioName);
        Assert.Equal("France · généraliste", profile.RadioDetail);
        Assert.True(profile.IsOnline);
    }

    [Fact]
    public async Task ProfileHidesTheTrackWhileTheClientIsPaused()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = "First Train",
            Artist = "City Lights",
            FilePath = "/music/first.mp3"
        };
        var now = DateTimeOffset.UtcNow;
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = "david",
            Email = "david@example.com",
            PasswordHash = "hash",
            CreatedAt = now.AddDays(-10),
            LastSeenAt = now,
            CurrentSongId = song.Id
        });
        database.Songs.Add(song);
        await database.SaveChangesAsync();

        var presence = new PresenceTracker(TimeProvider.System);
        presence.Report(userId, "desktop", song.Id, isPlaying: false);

        var profile = await new UserProfileService(database, presence).GetAsync(userId);

        Assert.NotNull(profile);
        Assert.True(profile!.IsOnline);
        Assert.Null(profile.CurrentSong);
    }

    [Fact]
    public async Task SearchMatchesUsernamesOnlyAndReportsPresence()
    {
        await using var database = CreateDatabase();
        var now = DateTimeOffset.UtcNow;
        database.Users.AddRange(
            new UserAccount
            {
                Id = Guid.NewGuid(),
                Username = "Mara",
                Email = "mara@example.com",
                PasswordHash = "hash",
                CreatedAt = now.AddDays(-4),
                LastSeenAt = now
            },
            new UserAccount
            {
                Id = Guid.NewGuid(),
                Username = "marina",
                Email = "marina@example.com",
                PasswordHash = "hash",
                CreatedAt = now.AddDays(-3),
                AvatarContentType = "image/png",
                AvatarData = [1]
            },
            new UserAccount
            {
                Id = Guid.NewGuid(),
                Username = "david",
                Email = "david@example.com",
                PasswordHash = "hash",
                CreatedAt = now.AddDays(-2),
                LastSeenAt = now
            });
        await database.SaveChangesAsync();

        var profiles = new UserProfileService(database, new PresenceTracker(TimeProvider.System));
        var results = await profiles.SearchAsync("MAR");

        Assert.Equal(2, results.Length);
        var mara = Assert.Single(results, result => result.Username == "Mara");
        Assert.True(mara.IsOnline);
        var marina = Assert.Single(results, result => result.Username == "marina");
        Assert.False(marina.IsOnline);
        Assert.True(marina.HasAvatar);
        Assert.DoesNotContain(results, result => result.Username == "david");

        Assert.Empty(await profiles.SearchAsync("x"));
        Assert.Empty(await profiles.SearchAsync("   "));
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
