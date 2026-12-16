using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class DiscoveryTests
{
    [Fact]
    public async Task Ratings_AreUpsertedAndScopedToEachUser()
    {
        await using var database = CreateDatabase();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var song = new Song { Id = Guid.NewGuid(), Title = "Quiet Orbit", FilePath = "/music/orbit.wav" };
        database.Users.AddRange(
            new UserAccount { Id = ownerId, Username = "owner", PasswordHash = "hash" },
            new UserAccount { Id = otherUserId, Username = "other", PasswordHash = "hash" });
        database.Songs.Add(song);
        await database.SaveChangesAsync();
        var library = new UserLibraryService(database);

        Assert.True(await library.RateSongAsync(ownerId, song.Id, 4));
        Assert.True(await library.RateSongAsync(ownerId, song.Id, 5));
        Assert.Equal(5, Assert.Single(await library.GetRatingsAsync(ownerId)).Rating);
        Assert.Empty(await library.GetRatingsAsync(otherUserId));
        Assert.False(await library.RateSongAsync(ownerId, Guid.NewGuid(), 3));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => library.RateSongAsync(ownerId, song.Id, 6));

        await library.ClearRatingAsync(ownerId, song.Id);
        Assert.Empty(await library.GetRatingsAsync(ownerId));
    }

    [Fact]
    public async Task SmartPlaylists_ComputeFromHistoryLikesAndRatings()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(
            new UserAccount { Id = userId, Username = "owner", PasswordHash = "hash" });
        var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var recent = Song("Recent", "Artist A", "Jazz", 0);
        var repeat = Song("Repeat", "Artist B", "Rock", 1);
        var old = Song("Old favourite", "Artist A", "Jazz", 2);
        var unplayed = Song("Never heard", "Artist C", "Pop", 3);
        database.Songs.AddRange(recent, repeat, old, unplayed);
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = recent.Id,
                PlayedAt = now.AddDays(-1),
                ListenedSeconds = 120,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = repeat.Id,
                PlayedAt = now.AddDays(-2),
                ListenedSeconds = 180,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = repeat.Id,
                PlayedAt = now.AddDays(-3),
                ListenedSeconds = 180,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = old.Id,
                PlayedAt = now.AddDays(-90),
                ListenedSeconds = 200,
                Completed = true
            });
        database.LikedSongs.AddRange(
            new LikedSong { UserId = userId, SongId = old.Id, LikedAt = now.AddDays(-100) },
            new LikedSong { UserId = userId, SongId = recent.Id, LikedAt = now.AddDays(-5) });
        database.SongRatings.AddRange(
            new SongRating { UserId = userId, SongId = old.Id, Rating = 5, RatedAt = now.AddDays(-80) },
            new SongRating { UserId = userId, SongId = repeat.Id, Rating = 2, RatedAt = now.AddDays(-4) });
        await database.SaveChangesAsync();
        var service = new SmartPlaylistService(database);

        var onRepeat = await service.GetAsync(userId, SmartPlaylists.OnRepeat, now);
        Assert.Equal([repeat.Id, recent.Id], onRepeat!.Songs.Select(song => song.Id).ToArray());

        var recentlyPlayed = await service.GetAsync(userId, SmartPlaylists.RecentlyPlayed, now);
        Assert.Equal(
            [recent.Id, repeat.Id, old.Id],
            recentlyPlayed!.Songs.Select(song => song.Id).ToArray());

        var forgotten = await service.GetAsync(userId, SmartPlaylists.ForgottenFavourites, now);
        Assert.Equal([old.Id], forgotten!.Songs.Select(song => song.Id).ToArray());

        var topRated = await service.GetAsync(userId, SmartPlaylists.TopRated, now);
        Assert.Equal([old.Id], topRated!.Songs.Select(song => song.Id).ToArray());

        var neverPlayed = await service.GetAsync(userId, SmartPlaylists.NeverPlayed, now);
        Assert.Equal([unplayed.Id], neverPlayed!.Songs.Select(song => song.Id).ToArray());

        var recentlyAdded = await service.GetAsync(userId, SmartPlaylists.RecentlyAdded, now);
        Assert.Equal(unplayed.Id, recentlyAdded!.Songs[0].Id);

        var summaries = await service.GetSummariesAsync(userId, now);
        Assert.Equal(SmartPlaylists.All.Length, summaries.Length);
        Assert.Equal(2, summaries.Single(item => item.Id == SmartPlaylists.OnRepeat).SongCount);
        Assert.Null(await service.GetAsync(userId, "unknown", now));
    }

    [Fact]
    public async Task SmartPlaylists_ExcludeBlockedArtists()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(
            new UserAccount { Id = userId, Username = "owner", PasswordHash = "hash" });
        var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var blockedSong = Song("Blocked", "City Lights", "Pop", 1);
        var creditedSong = Song("Guest", "My Artist feat. City Lights", "Pop", 2);
        var keptSong = Song("Kept", "Other Artist", "Pop", 3);
        var oldBlocked = Song("Old blocked", "City Lights", "Pop", 4);
        var oldKept = Song("Old kept", "Other Artist", "Pop", 5);
        var unplayedBlocked = Song("Unplayed blocked", "City Lights", "Pop", 6);
        var unplayedKept = Song("Unplayed kept", "Other Artist", "Pop", 7);
        database.Songs.AddRange(
            blockedSong,
            creditedSong,
            keptSong,
            oldBlocked,
            oldKept,
            unplayedBlocked,
            unplayedKept);
        database.BlockedArtists.Add(new BlockedArtist
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ArtistName = "city lights",
            CreatedAt = now
        });
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = blockedSong.Id,
                PlayedAt = now.AddDays(-1),
                ListenedSeconds = 120,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = creditedSong.Id,
                PlayedAt = now.AddDays(-2),
                ListenedSeconds = 120,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = keptSong.Id,
                PlayedAt = now.AddDays(-3),
                ListenedSeconds = 120,
                Completed = true
            });
        database.LikedSongs.AddRange(
            new LikedSong { UserId = userId, SongId = oldBlocked.Id, LikedAt = now.AddDays(-100) },
            new LikedSong { UserId = userId, SongId = oldKept.Id, LikedAt = now.AddDays(-100) });
        database.SongRatings.AddRange(
            new SongRating { UserId = userId, SongId = blockedSong.Id, Rating = 5, RatedAt = now.AddDays(-4) },
            new SongRating { UserId = userId, SongId = keptSong.Id, Rating = 5, RatedAt = now.AddDays(-5) });
        await database.SaveChangesAsync();
        var service = new SmartPlaylistService(database);

        var recentlyAdded = await service.GetAsync(userId, SmartPlaylists.RecentlyAdded, now);
        Assert.Equal(
            [unplayedKept.Id, oldKept.Id, keptSong.Id],
            recentlyAdded!.Songs.Select(song => song.Id).ToArray());

        var recentlyPlayed = await service.GetAsync(userId, SmartPlaylists.RecentlyPlayed, now);
        Assert.Equal([keptSong.Id], recentlyPlayed!.Songs.Select(song => song.Id).ToArray());

        var onRepeat = await service.GetAsync(userId, SmartPlaylists.OnRepeat, now);
        Assert.Equal([keptSong.Id], onRepeat!.Songs.Select(song => song.Id).ToArray());

        var forgotten = await service.GetAsync(userId, SmartPlaylists.ForgottenFavourites, now);
        Assert.Equal([oldKept.Id], forgotten!.Songs.Select(song => song.Id).ToArray());

        var topRated = await service.GetAsync(userId, SmartPlaylists.TopRated, now);
        Assert.Equal([keptSong.Id], topRated!.Songs.Select(song => song.Id).ToArray());

        var neverPlayed = await service.GetAsync(userId, SmartPlaylists.NeverPlayed, now);
        Assert.Equal(
            [unplayedKept.Id, oldKept.Id],
            neverPlayed!.Songs.Select(song => song.Id).ToArray());

        var summaries = await service.GetSummariesAsync(userId, now);
        Assert.Equal(1, summaries.Single(item => item.Id == SmartPlaylists.OnRepeat).SongCount);
        Assert.Equal(2, summaries.Single(item => item.Id == SmartPlaylists.NeverPlayed).SongCount);
    }

    [Fact]
    public async Task Recap_AggregatesOneYearOfListening()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(
            new UserAccount { Id = userId, Username = "owner", PasswordHash = "hash" });
        var first = Song("First", "Artist A", "Jazz", 0);
        var second = Song("Second", "Artist B", "Rock", 1);
        database.Songs.AddRange(first, second);
        var january = new DateTimeOffset(2025, 1, 10, 8, 0, 0, TimeSpan.Zero);
        var march = new DateTimeOffset(2025, 3, 20, 8, 0, 0, TimeSpan.Zero);
        var nextYear = new DateTimeOffset(2026, 1, 2, 8, 0, 0, TimeSpan.Zero);
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = first.Id,
                PlayedAt = january,
                ListenedSeconds = 100,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = first.Id,
                PlayedAt = january.AddDays(1),
                ListenedSeconds = 100,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = second.Id,
                PlayedAt = march,
                ListenedSeconds = 50,
                Completed = false,
                Skipped = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = second.Id,
                PlayedAt = nextYear,
                ListenedSeconds = 999,
                Completed = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = Guid.NewGuid(),
                SongId = second.Id,
                PlayedAt = january,
                ListenedSeconds = 999,
                Completed = true
            });
        await database.SaveChangesAsync();
        var recap = await new RecapService(database).GetAsync(userId, 2025);

        Assert.Equal(2025, recap.Year);
        Assert.Equal(3, recap.TotalPlays);
        Assert.Equal(2, recap.CompletedPlays);
        Assert.Equal(250, recap.ListeningSeconds);
        Assert.Equal(2, recap.UniqueSongs);
        Assert.Equal(2, recap.UniqueArtists);
        Assert.Equal(2, recap.MonthlyPlays[0]);
        Assert.Equal(1, recap.MonthlyPlays[2]);
        Assert.Equal(0, recap.MonthlyPlays[1]);
        Assert.Equal(first.Id, recap.TopSongs[0].Song.Id);
        Assert.Equal(2, recap.TopSongs[0].PlayCount);
        Assert.Equal(200, recap.TopSongs[0].ListeningSeconds);
        Assert.Equal("Artist A", recap.TopArtists[0].Name);
        Assert.Equal("Jazz", recap.TopGenres[0].Name);
    }

    [Fact]
    public void LoudnessGain_NormalisesAndRespectsThePeak()
    {
        // A quiet master is boosted towards -14 LUFS.
        Assert.Equal(6.0, LoudnessNormalizer.GainDb(-20.0, 0.3));
        // A loud master is cut back.
        Assert.Equal(-6.0, LoudnessNormalizer.GainDb(-8.0, 0.9));
        // A silent or unanalysed song gets no adjustment.
        Assert.Null(LoudnessNormalizer.GainDb(null, null));
        Assert.Null(LoudnessNormalizer.GainDb(-70.0, 0.5));
        // A quiet in loudness but already full-scale track must not clip.
        var limited = LoudnessNormalizer.GainDb(-30.0, 1.0);
        Assert.NotNull(limited);
        Assert.True(limited < 0);
        // Boosts and cuts have limits.
        Assert.Equal(12.0, LoudnessNormalizer.GainDb(-40.0, 0.05));
        Assert.Equal(-12.0, LoudnessNormalizer.GainDb(0.0, 1.0));
        Assert.Equal(1.0, LoudnessNormalizer.Volume(null));
        Assert.Equal(1.0, LoudnessNormalizer.Volume(6.0));
        Assert.Equal(0.501, LoudnessNormalizer.Volume(-6.0), precision: 3);
    }

    private static Song Song(string title, string artist, string genre, int order) =>
        new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            Genre = genre,
            FilePath = $"/music/{title}.mp3",
            IndexedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(order)
        };

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
