using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Local.Tests;

public sealed class TasteAndSmartPlaylistsTests
{
    [Fact]
    public async Task TasteProfileFiltersSmartPlaylistsRecommendationsAndDailyMixes()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = "listener",
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var pop = Song("Pop Song", "Artist A", "Pop", "US");
        var rap = Song("Rap Song", "Artist B", "Hip-Hop", "US");
        var latin = Song("Latin Song", "Artist C", "Reggaeton", "ES");
        database.Songs.AddRange(pop, rap, latin);
        await database.SaveChangesAsync();

        var tastes = new TasteProfileService(database);
        var saved = await tastes.SaveAsync(
            userId,
            new UpdateTasteProfileRequest(["pop"], [], []));

        Assert.True(saved.Configured);
        Assert.Contains(saved.AvailableGenres, facet => facet.Id == "pop");
        Assert.Contains(saved.AvailableOrigins, facet => facet.Id == "english");
        Assert.Contains(saved.AvailableArtists, facet => facet.Name == "Artist A");

        var smart = new SmartPlaylistService(database, tastes);
        var recentlyAdded = await smart.GetAsync(userId, SmartPlaylists.RecentlyAdded);
        Assert.Equal([pop.Id], recentlyAdded!.Songs.Select(song => song.Id).ToArray());

        var recommendations = new RecommendationService(database, tastes: tastes);
        var home = await recommendations.GetHomeAsync(userId);
        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == rap.Id || item.Song.Id == latin.Id);
        Assert.NotEmpty(home.DailyMixes ?? []);
        Assert.All(
            home.DailyMixes ?? [],
            mix => Assert.DoesNotContain(mix.Songs, song => song.Id == rap.Id || song.Id == latin.Id));
        Assert.Contains(
            home.DailyMixes ?? [],
            mix => mix.Songs.Any(song => song.Id == pop.Id));
    }

    [Fact]
    public async Task CustomSmartPlaylists_CreateUpdateAndDelete()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = "listener",
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var pop = Song("Pop Song", "Artist A", "Pop", "US", year: 2020);
        var rap = Song("Rap Song", "Artist B", "Hip-Hop", "US", year: 2021);
        var jazz = Song("Jazz Song", "Artist C", "Jazz", "US", year: 1990);
        database.Songs.AddRange(pop, rap, jazz);
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = pop.Id,
            LikedAt = DateTimeOffset.UtcNow,
        });
        database.SongRatings.Add(new SongRating
        {
            UserId = userId,
            SongId = pop.Id,
            Rating = 5,
            RatedAt = DateTimeOffset.UtcNow,
        });
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = pop.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1),
            Completed = true,
        });
        await database.SaveChangesAsync();

        var tastes = new TasteProfileService(database);
        var service = new SmartPlaylistService(database, tastes);
        var created = await service.CreateAsync(
            userId,
            new UserSmartPlaylistRequest(
                "Best liked pop",
                new SmartPlaylistRules(
                    Genres: ["pop"],
                    MinRating: 4,
                    LikedOnly: true)));
        Assert.NotNull(created);
        Assert.True(created!.Custom);
        Assert.Equal("Best liked pop", created.Name);
        Assert.Equal([pop.Id], created.Songs.Select(song => song.Id).ToArray());

        var summaries = await service.GetSummariesAsync(userId);
        Assert.Contains(summaries, item => item.Id == created.Id && item.Custom);

        var otherUser = Guid.NewGuid();
        database.Users.Add(new UserAccount
        {
            Id = otherUser,
            Username = "other",
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await database.SaveChangesAsync();
        Assert.Null(await service.GetAsync(otherUser, created.Id));

        var updated = await service.UpdateAsync(
            userId,
            Guid.Parse(created.Id),
            new UserSmartPlaylistRequest(
                "Jazz discoveries",
                new SmartPlaylistRules(Genres: ["jazz"], UnplayedOnly: true, Sort: "year")));
        Assert.NotNull(updated);
        Assert.Equal("Jazz discoveries", updated!.Name);
        Assert.Equal([jazz.Id], updated.Songs.Select(song => song.Id).ToArray());

        Assert.True(await service.DeleteAsync(userId, Guid.Parse(created.Id)));
        Assert.Null(await service.GetAsync(userId, created.Id));
    }

    [Fact]
    public async Task CustomSmartPlaylistSummariesEvaluateSeveralRuleSetsFromOneLoad()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = "listener",
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var liked = Song("Liked Pop", "Artist A", "Pop", "US", year: 2020);
        var rated = Song("Rated Jazz", "Artist B", "Jazz", "US", year: 1995);
        var unplayed = Song("Unplayed Rock", "Artist C", "Rock", "US", year: 2022);
        database.Songs.AddRange(liked, rated, unplayed);
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow,
        });
        database.SongRatings.Add(new SongRating
        {
            UserId = userId,
            SongId = rated.Id,
            Rating = 5,
            RatedAt = DateTimeOffset.UtcNow,
        });
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = liked.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1),
            Completed = true,
        });
        await database.SaveChangesAsync();

        var service = new SmartPlaylistService(database, new TasteProfileService(database));
        await service.CreateAsync(
            userId,
            new UserSmartPlaylistRequest("Liked", new SmartPlaylistRules(LikedOnly: true)));
        await service.CreateAsync(
            userId,
            new UserSmartPlaylistRequest("Rated", new SmartPlaylistRules(MinRating: 4, Sort: "rating")));
        await service.CreateAsync(
            userId,
            new UserSmartPlaylistRequest("Unplayed", new SmartPlaylistRules(UnplayedOnly: true)));

        var summaries = await service.GetSummariesAsync(userId);
        Assert.Equal(1, summaries.Single(item => item.Name == "Liked").SongCount);
        Assert.Equal(1, summaries.Single(item => item.Name == "Rated").SongCount);
        Assert.Equal(2, summaries.Single(item => item.Name == "Unplayed").SongCount);
        var ratedSummary = summaries.Single(item => item.Name == "Rated");
        Assert.Equal(
            [rated.Id],
            (await service.GetAsync(userId, ratedSummary.Id))!.Songs.Select(song => song.Id).ToArray());
    }

    [Fact]
    public void OriginLabelTurnsCountryCodesIntoFullNames()
    {
        Assert.Equal("South Africa", TasteProfileService.OriginLabel("za"));
        Assert.Equal("Nigeria", TasteProfileService.OriginLabel("ng"));
        Assert.Equal("Latin / Spanish", TasteProfileService.OriginLabel("latin"));
        Assert.Equal("Romanian", TasteProfileService.OriginLabel("romanian"));
    }

    [Fact]
    public async Task TasteProfileMatchesArtistsAndOrigins()
    {
        var song = Song("Manele", "Artist", "Manele", "RO");
        var latin = Song("Reggaeton", "Artist", "Reggaeton", "PR");
        var taste = new UserTasteProfile([], ["romanian"], [], Configured: true);
        Assert.True(TasteProfileService.Matches(song, taste));
        Assert.False(TasteProfileService.Matches(latin, taste));

        var artistTaste = new UserTasteProfile([], [], ["Artist"], Configured: true);
        Assert.True(TasteProfileService.Matches(song, artistTaste));
        Assert.False(
            TasteProfileService.Matches(
                Song("Other", "Someone else", "Pop", "US"),
                artistTaste));
    }

    private static Song Song(
        string title,
        string artist,
        string genre,
        string? country = null,
        int? year = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            Genre = genre,
            Country = country,
            Year = year,
            FilePath = $"/music/{title}.mp3",
            IndexedAt = DateTimeOffset.UtcNow,
        };

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
