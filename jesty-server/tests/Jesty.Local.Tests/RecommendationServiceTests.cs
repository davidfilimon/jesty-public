using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Jesty.Music.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;

namespace Jesty.Local.Tests;

/// <summary>
/// Locks in the recommendation and listening-log behaviour that the rest of the
/// project (and the evaluation of the recommender) depends on.
/// </summary>
public sealed class RecommendationServiceTests
{
    [Fact]
    public async Task RecordPlayStoresTheListeningContext()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights", durationSeconds: 240);
        var sessionId = Guid.NewGuid();
        var playlistId = Guid.NewGuid();

        var recorded = await new RecommendationService(database).RecordPlayAsync(
            userId,
            song.Id,
            new PlayStartRequest(
                sessionId,
                "Playlist",
                playlistId,
                "Because you like City Lights",
                3,
                " Desktop "));

        Assert.True(recorded);
        var play = await database.PlayEvents.SingleAsync();
        Assert.Equal(userId, play.UserId);
        Assert.Equal(song.Id, play.SongId);
        Assert.Equal(sessionId, play.SessionId);
        // Tokens are normalised, so grouping by source is predictable.
        Assert.Equal("playlist", play.Source);
        Assert.Equal("desktop", play.Device);
        Assert.Equal(playlistId, play.SourceId);
        Assert.Equal("Because you like City Lights", play.RecommendationReason);
        Assert.Equal(3, play.RecommendationRank);
        // Snapshot at play time: editing the song later must not rewrite history.
        Assert.Equal(240, play.DurationSeconds);
        Assert.Null(play.Completed);
        Assert.Null(play.Skipped);
        Assert.Null(play.ListenedSeconds);
    }

    [Fact]
    public async Task RecordPlayRejectsAnUnknownSong()
    {
        await using var database = CreateDatabase();

        var recorded = await new RecommendationService(database)
            .RecordPlayAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.False(recorded);
        Assert.Empty(database.PlayEvents);
    }

    [Fact]
    public async Task CompletedPlayEnqueuesAListenBrainzScrobbleWhenTheAccountHasAToken()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        database.Users.Add(new UserAccount
        {
            Id = userId,
            Username = "listener",
            Email = "listener@example.com",
            PasswordHash = "hash",
            CreatedAt = DateTimeOffset.UtcNow,
            ListenBrainzToken = " token-123 "
        });
        var song = AddSong(
            database,
            "First Train",
            "City Lights",
            durationSeconds: 240,
            album: "Night Lines");
        await database.SaveChangesAsync();

        var queue = new ScrobbleQueue();
        var service = new RecommendationService(database, null, queue);
        Assert.True(await service.RecordPlayAsync(userId, song.Id));
        Assert.True(await service.RecordResultAsync(
            userId,
            song.Id,
            new PlayResultRequest(ListenedSeconds: 200, Completed: true, Skipped: false)));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await using var enumerator = queue.ReadAllAsync(timeout.Token).GetAsyncEnumerator(timeout.Token);
        Assert.True(await enumerator.MoveNextAsync());
        var scrobble = enumerator.Current;
        Assert.Equal("token-123", scrobble.Token);
        Assert.Equal("City Lights", scrobble.Artist);
        Assert.Equal("First Train", scrobble.Title);
        Assert.Equal("Night Lines", scrobble.Album);
    }

    [Fact]
    public async Task RecordPlayCountsAReplayInTheSameSessionOnce()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights");
        var sessionId = Guid.NewGuid();
        var service = new RecommendationService(database);

        Assert.True(await service.RecordPlayAsync(userId, song.Id, new PlayStartRequest(SessionId: sessionId)));
        Assert.True(await service.RecordPlayAsync(userId, song.Id, new PlayStartRequest(SessionId: sessionId)));

        Assert.Single(database.PlayEvents);
    }

    [Fact]
    public async Task RecordPlayCountsTheSameSongInANewSession()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights");
        var service = new RecommendationService(database);

        await service.RecordPlayAsync(userId, song.Id, new PlayStartRequest(SessionId: Guid.NewGuid()));
        await service.RecordPlayAsync(userId, song.Id, new PlayStartRequest(SessionId: Guid.NewGuid()));

        Assert.Equal(2, database.PlayEvents.Count());
    }

    [Fact]
    public async Task RecordResultTreatsAShortListenAsASkip()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights", durationSeconds: 240);
        var sessionId = Guid.NewGuid();
        var service = new RecommendationService(database);

        await service.RecordPlayAsync(userId, song.Id, new PlayStartRequest(SessionId: sessionId));
        var recorded = await service.RecordResultAsync(
            userId,
            song.Id,
            new PlayResultRequest(sessionId, ListenedSeconds: 8, Completed: true, Skipped: false));

        Assert.True(recorded);
        var play = await database.PlayEvents.SingleAsync();
        Assert.Equal(8, play.ListenedSeconds);
        // 8 seconds of a 4 minute track is not a completed listen, whatever the client says.
        Assert.False(play.Completed);
        Assert.True(play.Skipped);
        Assert.NotNull(play.EndedAt);
    }

    [Fact]
    public async Task RecordResultCompletesAPlayHeardPastTheThreshold()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights", durationSeconds: 240);
        var service = new RecommendationService(database);

        await service.RecordPlayAsync(userId, song.Id);
        await service.RecordResultAsync(userId, song.Id, new PlayResultRequest(ListenedSeconds: 30));

        var play = await database.PlayEvents.SingleAsync();
        Assert.True(play.Completed);
        Assert.False(play.Skipped);
    }

    [Fact]
    public async Task RecordResultUsesHalfTheTrackForShortSongs()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "Interlude", "City Lights", durationSeconds: 40);
        var service = new RecommendationService(database);

        await service.RecordPlayAsync(userId, song.Id);
        await service.RecordResultAsync(userId, song.Id, new PlayResultRequest(ListenedSeconds: 20));

        var play = await database.PlayEvents.SingleAsync();
        // 30 seconds would be unreachable for a 40 second track, so half of it counts.
        Assert.True(play.Completed);
    }

    [Fact]
    public async Task RecordResultOnlyCompletesTheOpenPlayOfThatUser()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights", durationSeconds: 240);
        var service = new RecommendationService(database);

        await service.RecordPlayAsync(otherUserId, song.Id, new PlayStartRequest(SessionId: Guid.NewGuid()));

        var recorded = await service.RecordResultAsync(
            userId,
            song.Id,
            new PlayResultRequest(ListenedSeconds: 120));

        Assert.False(recorded);
        var play = await database.PlayEvents.SingleAsync();
        Assert.Null(play.Completed);
    }

    [Fact]
    public async Task RecordResultIsAppliedOnce()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights", durationSeconds: 240);
        var service = new RecommendationService(database);

        await service.RecordPlayAsync(userId, song.Id);
        Assert.True(await service.RecordResultAsync(userId, song.Id, new PlayResultRequest(ListenedSeconds: 5)));
        Assert.False(await service.RecordResultAsync(userId, song.Id, new PlayResultRequest(ListenedSeconds: 240)));

        var play = await database.PlayEvents.SingleAsync();
        Assert.Equal(5, play.ListenedSeconds);
    }

    [Fact]
    public async Task HomeSuggestsTheNewestMusicBeforeItKnowsTheListener()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        AddSong(database, "First Train", "City Lights");
        AddSong(database, "Quiet Orbit", "Soft Circuits");

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        Assert.Equal(2, home.Recommended.Length);
        Assert.All(home.Recommended, item => Assert.Equal("New in your library", item.Reason));
    }

    [Fact]
    public async Task HomeBlendFillsTheShelfWhenEveryPresetAgrees()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        for (var index = 0; index < 12; index++)
        {
            AddSong(database, $"Track {index}", $"Artist {index}");
        }
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        // With no listening history every preset offers the same cold picks; the
        // blend has to backfill from them instead of collapsing to a short shelf.
        Assert.Equal(12, home.Recommended.Length);
        Assert.All(home.Recommended, item => Assert.Equal("New in your library", item.Reason));
    }

    [Fact]
    public async Task HomeGroupsASoundtrackIntoOneAlbumEvenWhenEveryTrackHasItsOwnArtist()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        AddSong(database, "Vice City", "Artist A", album: "Grand Theft Auto VI");
        AddSong(database, "Neon Sky", "Artist B", album: "Grand Theft Auto VI");
        AddSong(database, "Night Drive", "Artist C", album: "Grand Theft Auto VI");

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var album = Assert.Single(home.RecommendedAlbums);
        Assert.Equal("Grand Theft Auto VI", album.Album);
        Assert.Equal("Various artists", album.Artist);
        Assert.Equal(3, album.Songs.Length);
    }

    [Fact]
    public async Task HomeNamesTheArtistOnEveryTrackAndDropsAFeaturedGuest()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        AddSong(database, "First Train", "City Lights", album: "Weekend Synth");
        AddSong(database, "Quiet Orbit", "City Lights feat. Guest", album: "Weekend Synth");
        AddSong(database, "Third Rail", "City Lights", album: "Weekend Synth");

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var album = Assert.Single(home.RecommendedAlbums);
        Assert.Equal("City Lights", album.Artist);
    }

    [Fact]
    public async Task HomeNamesBothArtistsOnATwoArtistSplitAlbum()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        AddSong(database, "Side A", "Artist A", album: "Split Release");
        AddSong(database, "Side B", "Artist B", album: "Split Release");

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var album = Assert.Single(home.RecommendedAlbums);
        Assert.Equal("Artist A & Artist B", album.Artist);
    }

    [Fact]
    public async Task HomeKeepsTheLeadArtistPunctuationWhenAGuestIsOnOneTrack()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        AddSong(database, "First Train", "Tyler, The Creator feat. Guest", album: "Call Me If You Get Lost");
        AddSong(database, "Quiet Orbit", "Tyler, The Creator", album: "Call Me If You Get Lost");

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var album = Assert.Single(home.RecommendedAlbums);
        Assert.Equal("Tyler, The Creator", album.Artist);
    }

    [Fact]
    public async Task HomeExplainsAnArtistRecommendationAndRediscoversLikedSongs()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var sameArtist = AddSong(database, "Second Train", "City Lights");
        // A second favourite from another artist is the one the shelf can rediscover:
        // the one-per-artist cap keeps the liked City Lights track off the shelf while
        // its artist is already represented by "Second Train".
        var rediscover = AddSong(database, "Quiet Orbit", "Soft Circuits");

        database.LikedSongs.AddRange(
            new LikedSong
            {
                UserId = userId,
                SongId = liked.Id,
                LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
            },
            new LikedSong
            {
                UserId = userId,
                SongId = rediscover.Id,
                LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
            });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var suggestion = Assert.Single(home.Recommended, item => item.Song.Id == sameArtist.Id);
        Assert.Equal("Because you like City Lights", suggestion.Reason);
        // The blended shelf also carries the Rediscover pick, which is allowed to
        // bring a liked favourite back as long as it says so.
        var rediscovered = Assert.Single(home.Recommended, item => item.Song.Id == rediscover.Id);
        Assert.Equal("A favourite you haven't played in a while", rediscovered.Reason);
    }

    [Fact]
    public async Task RadioSkipsTheTracksThatAreAlreadyQueued()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var sameArtist = AddSong(database, "Second Train", "City Lights");
        var otherTrack = AddSong(database, "Third Train", "City Lights");
        AddSong(database, "Quiet Orbit", "Soft Circuits");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database)
            .GetRadioAsync(userId, [sameArtist.Id], count: 10);

        // The queued track is not offered again. A liked one may be: the radio is
        // allowed to bring favourites back, with the recency penalty as a cooldown.
        Assert.DoesNotContain(radio, item => item.Song.Id == sameArtist.Id);
        Assert.Contains(radio, item => item.Song.Id == otherTrack.Id);
    }

    [Fact]
    public async Task RadioRespectsTheRequestedCount()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        AddSong(database, "Second Train", "City Lights");
        AddSong(database, "Third Train", "City Lights");
        AddSong(database, "Fourth Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(userId, [], count: 2);

        Assert.Equal(2, radio.Length);
    }

    [Fact]
    public async Task RadioWithoutHistoryUsesTheLatestTracksItHasNotQueued()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var queued = AddSong(database, "First Train", "City Lights");
        AddSong(database, "Quiet Orbit", "Soft Circuits");

        var radio = await new RecommendationService(database)
            .GetRadioAsync(userId, [queued.Id], count: 10);

        Assert.NotEmpty(radio);
        Assert.DoesNotContain(radio, item => item.Song.Id == queued.Id);
        Assert.All(radio, item => Assert.Equal("New in your library", item.Reason));
    }

    [Fact]
    public async Task HomeHidesSongsMarkedNotForMe()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var rejected = AddSong(database, "Second Train", "City Lights");
        AddSong(database, "Quiet Orbit", "Soft Circuits");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);
        Assert.True(await service.RecordFeedbackAsync(userId, rejected.Id, "less"));
        var home = await service.GetHomeAsync(userId);

        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == rejected.Id);
    }

    [Fact]
    public async Task HomeHidesRecentlyPlayedTracksWhenAsked()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var recent = AddSong(database, "Second Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();
        var service = new RecommendationService(database);
        await service.RecordPlayAsync(userId, recent.Id, new PlayStartRequest(SessionId: Guid.NewGuid()));

        var home = await service.GetHomeAsync(
            userId,
            new RecommendationFilters(HideRecent: true));

        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == recent.Id);
    }

    [Fact]
    public async Task HomeRediscoverBringsBackAFavouriteThatHasNotBeenPlayed()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-40)
        });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId,
            new RecommendationFilters(Preset: "rediscover"));

        var suggestion = Assert.Single(home.Recommended);
        Assert.Equal(liked.Id, suggestion.Song.Id);
        Assert.Equal("A favourite you haven't played in a while", suggestion.Reason);
    }

    [Fact]
    public async Task HomeDeepCutsLeavesOutTracksThatWerePlayedOften()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var often = AddSong(database, "Second Train", "City Lights");
        var rare = AddSong(database, "Third Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();
        var service = new RecommendationService(database);
        for (var index = 0; index < 4; index++)
        {
            await service.RecordPlayAsync(userId, often.Id, new PlayStartRequest(SessionId: Guid.NewGuid()));
        }

        var home = await service.GetHomeAsync(
            userId,
            new RecommendationFilters(Preset: "deep-cuts"));

        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == often.Id);
        var suggestion = Assert.Single(home.Recommended);
        Assert.Equal(rare.Id, suggestion.Song.Id);
        Assert.Equal("A deep cut from your library", suggestion.Reason);
    }

    [Fact]
    public async Task HomeFreshOnlySuggestsRecentlyIndexedTracks()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var fresh = AddSong(database, "Second Train", "City Lights");
        var old = AddSong(database, "Third Train", "City Lights");
        old.IndexedAt = DateTimeOffset.UtcNow.AddDays(-60);
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId,
            new RecommendationFilters(Preset: "fresh"));

        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == old.Id);
        var suggestion = Assert.Single(home.Recommended);
        Assert.Equal(fresh.Id, suggestion.Song.Id);
        Assert.Equal("New in your library", suggestion.Reason);
    }

    [Fact]
    public async Task FeedbackIsUpsertedAndValidated()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var song = AddSong(database, "First Train", "City Lights");
        var service = new RecommendationService(database);

        Assert.True(await service.RecordFeedbackAsync(userId, song.Id, "more"));
        Assert.Equal("more", database.RecommendationFeedback.Single().Kind);
        Assert.True(await service.RecordFeedbackAsync(userId, song.Id, "less"));
        Assert.Equal("less", database.RecommendationFeedback.Single().Kind);
        Assert.False(await service.RecordFeedbackAsync(userId, song.Id, "maybe"));
        Assert.False(await service.RecordFeedbackAsync(userId, Guid.NewGuid(), "more"));
    }

    [Fact]
    public async Task HomeFiltersByGenreAndYearAndExposesFacets()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var trap = AddSong(database, "Second Train", "City Lights");
        trap.Genre = "Romanian trap";
        trap.Year = 2024;
        var old = AddSong(database, "Third Train", "City Lights");
        old.Genre = "Romanian trap";
        old.Year = 2004;
        var rock = AddSong(database, "Fourth Train", "City Lights");
        rock.Genre = "Rock";
        rock.Year = 2024;
        var placeholder = AddSong(database, "Fifth Train", "City Lights");
        placeholder.Genre = "Music";
        placeholder.Year = 2024;
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId,
            new RecommendationFilters(Genre: "Romanian trap", YearFrom: 2020, YearTo: 2029));

        var suggestion = Assert.Single(home.Recommended);
        Assert.Equal(trap.Id, suggestion.Song.Id);
        Assert.Contains("Rock", home.Genres);
        Assert.Contains("Romanian trap", home.Genres);
        Assert.DoesNotContain("Music", home.Genres);
        Assert.Equal(2004, home.YearMin);
        Assert.Equal(2024, home.YearMax);
    }

    [Fact]
    public async Task HomeMoodFilterUsesAudioFeatures()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var energetic = AddSong(database, "Second Train", "City Lights");
        var calm = AddSong(database, "Third Train", "City Lights");
        var unanalysed = AddSong(database, "Fourth Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        database.SongFeatures.AddRange(
            new SongFeatures
            {
                SongId = energetic.Id,
                Energy = 0.95,
                Valence = 0.15,
                Danceability = 0.7,
                Brightness = 0.4,
                Acousticness = 0.1,
                AnalyzedAt = DateTimeOffset.UtcNow,
                AnalyzerVersion = "1"
            },
            new SongFeatures
            {
                SongId = calm.Id,
                Energy = 0.1,
                Valence = 0.85,
                Danceability = 0.3,
                Brightness = 0.6,
                Acousticness = 0.8,
                AnalyzedAt = DateTimeOffset.UtcNow,
                AnalyzerVersion = "1"
            });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId,
            new RecommendationFilters(Energy: 0.95, Valence: 0.15));

        var suggestion = home.Recommended[0];
        Assert.Equal(energetic.Id, suggestion.Song.Id);
        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == unanalysed.Id);
        Assert.Equal(2, home.AnalyzedSongs);
    }

    [Fact]
    public async Task HomeContentPullsInATrackThatSoundsLikeTheListenersLikes()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var anchor = AddSong(database, "Anchor", "Artist A");
        var similar = AddSong(database, "Similar", "Artist B");
        var different = AddSong(database, "Different", "Artist C");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = anchor.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        database.SongFeatures.AddRange(
            Features(anchor.Id, energy: 0.90, valence: 0.50, danceability: 0.80, brightness: 0.70, acousticness: 0.10, bpm: 120),
            Features(similar.Id, energy: 0.88, valence: 0.52, danceability: 0.78, brightness: 0.68, acousticness: 0.12, bpm: 118),
            Features(different.Id, energy: 0.15, valence: 0.90, danceability: 0.20, brightness: 0.35, acousticness: 0.85, bpm: 70));
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        // The only signal is one like; content should put the similar-sounding
        // track first, even though it shares no artist or album with the anchor.
        Assert.NotEmpty(home.Recommended);
        Assert.Equal(similar.Id, home.Recommended[0].Song.Id);
        Assert.Equal("Similar sound to what you play", home.Recommended[0].Reason);
    }

    [Fact]
    public async Task RadioAppliesTheHomeFilters()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var rock = AddSong(database, "Rock Train", "City Lights", genre: "Rock");
        var pop = AddSong(database, "Quiet Orbit", "Soft Circuits", genre: "Pop");
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = rock.Id,
                PlayedAt = DateTimeOffset.UtcNow.AddDays(-2)
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = pop.Id,
                PlayedAt = DateTimeOffset.UtcNow.AddDays(-2)
            });
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [],
            count: 10,
            filters: new RecommendationFilters(Genre: "Pop"));

        // The Home genre filter narrows the radio too; the rock track is not offered.
        var only = Assert.Single(radio);
        Assert.Equal(pop.Id, only.Song.Id);
    }

    [Fact]
    public async Task RadioColdStartFollowsTheGenreOfTheSeedTrack()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "Pop Seed", "Artist A", genre: "Pop");
        AddSong(database, "Pop One", "Artist B", genre: "Pop");
        AddSong(database, "Pop Two", "Artist C", genre: "Pop");
        AddSong(database, "Rock One", "Artist D", genre: "Rock");

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id);

        // Even with no listening history, the track just played leads the picks: both
        // slots are pop instead of simply the newest tracks.
        Assert.Equal(2, radio.Length);
        Assert.All(radio, item => Assert.Equal("Pop", item.Song.Genre));
        Assert.All(radio, item => Assert.Equal("More like Pop Seed", item.Reason));
    }

    [Fact]
    public async Task RadioRecommendsWhatTheListenerPlaysAfterTheSeed()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "No Surprises", "Radiohead", genre: "Alternative Rock");
        var habit = AddSong(database, "Apocalypse", "Cigarettes After Sex", genre: "Dream Pop");
        AddSong(database, "Same Genre", "Another Band", genre: "Alternative Rock");

        // Two sittings that start with the seed and continue with the dream pop track.
        var playedAt = DateTimeOffset.UtcNow.AddDays(-10);
        for (var index = 0; index < 2; index++)
        {
            var sessionId = Guid.NewGuid();
            database.PlayEvents.AddRange(
                new PlayEvent
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    SongId = seed.Id,
                    PlayedAt = playedAt.AddMinutes(index * 30),
                    SessionId = sessionId
                },
                new PlayEvent
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    SongId = habit.Id,
                    PlayedAt = playedAt.AddMinutes(index * 30 + 4),
                    SessionId = sessionId
                });
        }
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id);

        // The learned habit rides in the seed's lane and leads it; the track that
        // merely shares the genre follows.
        Assert.Equal(habit.Id, radio[0].Song.Id);
        Assert.Equal("You often play this after No Surprises", radio[0].Reason);
        Assert.Contains(radio, item => item.Song.Genre == "Alternative Rock");
    }

    [Fact]
    public async Task RadioColdStartSpreadsAcrossSoundProfiles()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var twinOne = AddSong(database, "Twin One", "Artist A");
        var twinTwo = AddSong(database, "Twin Two", "Artist B");
        var outlier = AddSong(database, "Outlier", "Artist C");
        database.SongFeatures.AddRange(
            Features(twinOne.Id, energy: 0.90, valence: 0.50, danceability: 0.80, brightness: 0.70, acousticness: 0.10, bpm: 120),
            Features(twinTwo.Id, energy: 0.91, valence: 0.49, danceability: 0.79, brightness: 0.71, acousticness: 0.11, bpm: 121),
            Features(outlier.Id, energy: 0.10, valence: 0.90, danceability: 0.20, brightness: 0.30, acousticness: 0.90, bpm: 65));
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(userId, null, count: 2);

        // With two slots and no history, the shelf should not pick both twins; it
        // should include the one track that sounds different.
        Assert.Equal(2, radio.Length);
        Assert.Contains(radio, item => item.Song.Id == outlier.Id);
    }

    [Fact]
    public async Task HomeDoesNotInventAMoodReasonWithoutAMoodFilter()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        var candidate = AddSong(database, "Second Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        database.RecommendationFeedback.Add(new RecommendationFeedback
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = candidate.Id,
            Kind = "more",
            CreatedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        database.SongFeatures.Add(
            Features(candidate.Id, energy: 0.8, valence: 0.5, danceability: 0.7, brightness: 0.6, acousticness: 0.2, bpm: 120));
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId, new RecommendationFilters(Preset: "fresh"));

        var suggestion = Assert.Single(home.Recommended, item => item.Song.Id == candidate.Id);
        // Analysed tracks must not claim a mood match when no mood filter is set.
        Assert.NotEqual("Matches the mood you picked", suggestion.Reason);
    }

    [Fact]
    public async Task HomeCommunityShelfRecommendsWhatSimilarListenersPlay()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var neighbour = Guid.NewGuid();
        var stranger = Guid.NewGuid();
        var sharedOne = AddSong(database, "First Train", "City Lights", genre: "Rock");
        var sharedTwo = AddSong(database, "Second Train", "City Lights", genre: "Rock");
        var suggestion = AddSong(database, "Quiet Orbit", "Soft Circuits", genre: "Rock");
        var unrelated = AddSong(database, "Odd One", "Nobody", genre: "Polka");

        var playedAt = DateTimeOffset.UtcNow.AddDays(-1);
        void Play(Guid listener, Song song, int minutes)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = listener,
                SongId = song.Id,
                PlayedAt = playedAt.AddMinutes(minutes),
                SessionId = Guid.NewGuid()
            });
        }

        Play(userId, sharedOne, 0);
        Play(userId, sharedTwo, 4);
        Play(neighbour, sharedOne, 0);
        Play(neighbour, sharedTwo, 4);
        Play(neighbour, suggestion, 8);
        Play(stranger, unrelated, 0);
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var pick = Assert.Single(home.Community!, item => item.Song.Id == suggestion.Id);
        Assert.Equal("Played by listeners with similar taste", pick.Reason);
        // What this listener already heard is not offered back to them.
        Assert.DoesNotContain(home.Community!, item => item.Song.Id == sharedOne.Id);
        Assert.DoesNotContain(home.Community!, item => item.Song.Id == sharedTwo.Id);
        // A listener with nothing in common does not bring their music in.
        Assert.DoesNotContain(home.Community!, item => item.Song.Id == unrelated.Id);
    }

    [Fact]
    public async Task HomeCommunityShelfFallsBackToWhatTheServerPlaysForANewListener()
    {
        await using var database = CreateDatabase();
        var newListener = Guid.NewGuid();
        var other = Guid.NewGuid();
        var popular = AddSong(database, "First Train", "City Lights");
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = other,
            SongId = popular.Id,
            PlayedAt = DateTimeOffset.UtcNow.AddDays(-1),
            SessionId = Guid.NewGuid()
        });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(newListener);

        var pick = Assert.Single(home.Community!, item => item.Song.Id == popular.Id);
        Assert.Equal("Played a lot on this server", pick.Reason);
    }

    [Fact]
    public async Task HomeCommunityShelfAppliesTheHomeFilters()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var other = Guid.NewGuid();
        var rock = AddSong(database, "First Train", "City Lights", genre: "Rock");
        var pop = AddSong(database, "Quiet Orbit", "Soft Circuits", genre: "Pop");
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = other,
                SongId = rock.Id,
                PlayedAt = DateTimeOffset.UtcNow.AddDays(-1),
                SessionId = Guid.NewGuid()
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = other,
                SongId = pop.Id,
                PlayedAt = DateTimeOffset.UtcNow.AddDays(-1),
                SessionId = Guid.NewGuid()
            });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId, new RecommendationFilters(Genre: "Pop"));

        var only = Assert.Single(home.Community!);
        Assert.Equal(pop.Id, only.Song.Id);
    }

    [Fact]
    public async Task TheFirstPicksOfASeededStationStayInTheSeedsLane()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "15 Step", "Radiohead", genre: "Alternative Rock");
        AddSong(database, "Nude", "Radiohead", genre: "Alternative Rock");
        AddSong(database, "Weird Fishes", "Radiohead", genre: "Alternative Rock");
        AddSong(database, "Dai the Flu", "Deftones", genre: "Alternative Rock");
        var rapOne = AddSong(database, "WAKE UP", "Travis Scott", genre: "Rap");
        var rapTwo = AddSong(database, "Rehab", "Lil Uzi Vert", genre: "Rap");
        var rapThree = AddSong(database, "Empty", "Juice WRLD", genre: "Rap");
        var rapFour = AddSong(database, "POWER", "Kanye West", genre: "Rap");
        // A queued list longer than the old "young station" threshold, like the one
        // the Home shelf sends, must not disable the lane.
        var queuedFiller = Enumerable.Range(0, 5)
            .Select(index => AddSong(database, $"Filler {index}", $"Band {index}", genre: "Pop"))
            .ToArray();

        // A history that is overwhelmingly rap: without the seed lane these would
        // fill the station and the seed's genre would never show up.
        var now = DateTimeOffset.UtcNow;
        foreach (var song in new[] { rapOne, rapTwo, rapThree, rapFour })
        {
            for (var index = 0; index < 4; index++)
            {
                database.PlayEvents.Add(new PlayEvent
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    SongId = song.Id,
                    PlayedAt = now.AddDays(-(2 + index)),
                    SessionId = Guid.NewGuid()
                });
            }
        }
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = seed.Id,
            PlayedAt = now.AddDays(-1),
            SessionId = Guid.NewGuid()
        });
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            queuedFiller.Select(song => song.Id).Append(seed.Id).ToArray(),
            count: 6,
            seedSongId: seed.Id);

        // The first half stays with the seed's artist/genre; the rest may widen.
        Assert.Equal(3, radio.Take(3).Count(item => item.Song.Genre == "Alternative Rock"));
        Assert.Contains(radio, item => item.Song.Genre == "Rap");
    }

    [Fact]
    public async Task AQuickSkipDoesNotCreateAffinity()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var skipped = AddSong(database, "Skipped", "Artist A");
        var played = AddSong(database, "Played", "Artist B");
        var anotherOfTheSkippedArtist = AddSong(database, "Another", "Artist A");
        var now = DateTimeOffset.UtcNow;
        database.PlayEvents.AddRange(
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = skipped.Id,
                PlayedAt = now.AddDays(-1),
                DurationSeconds = 200,
                ListenedSeconds = 5,
                Completed = false,
                Skipped = true
            },
            new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = played.Id,
                PlayedAt = now.AddDays(-1),
                DurationSeconds = 200,
                ListenedSeconds = 190,
                Completed = true,
                Skipped = false
            });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        // A five second skip must not make its artist a reason to suggest more.
        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == anotherOfTheSkippedArtist.Id);
        Assert.Contains(home.Recommended, item => item.Song.Id == played.Id);
    }

    [Fact]
    public async Task HomeRediscoversLikedSongsWhileRadioMayOfferThemToo()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        // Another artist, so the one-per-artist shelf cap does not hide the rediscovery.
        AddSong(database, "Second Train", "Soft Circuits");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);
        var home = await service.GetHomeAsync(userId);
        var radio = await service.GetRadioAsync(userId, [], count: 10);

        // The Rediscover preset is part of the blended shelf, so the liked song may
        // come back, but it has to be labelled as a rediscovery.
        var suggestion = Assert.Single(home.Recommended, item => item.Song.Id == liked.Id);
        Assert.Equal("A favourite you haven't played in a while", suggestion.Reason);
        Assert.Contains(radio, item => item.Song.Id == liked.Id);
    }

    [Fact]
    public async Task DiscoverExcludesLikedTracksButFamiliarKeepsThem()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        AddSong(database, "Second Train", "City Lights");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);
        var discover = await service.GetRadioAsync(
            userId, [], count: 10, new RecommendationFilters(Familiarity: 0));
        var familiar = await service.GetRadioAsync(
            userId, [], count: 10, new RecommendationFilters(Familiarity: 1));

        // Zero familiarity must surface music the listener does not already love.
        Assert.DoesNotContain(discover, item => item.Song.Id == liked.Id);
        Assert.Contains(familiar, item => item.Song.Id == liked.Id);
    }

    [Fact]
    public async Task AStationDoesNotLetThePreviousVibeVoteInItsFirstPicks()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "976-EVIL", "Deftones", genre: "Alternative Rock");
        var sameVibe = AddSong(database, "Space Song", "Deftones", genre: "Alternative Rock");
        var rapA = AddSong(database, "Rap A", "Travis Scott", genre: "Alternative Rock");
        var rapB = AddSong(database, "Rap B", "Travis Scott", genre: "Alternative Rock");
        var now = DateTimeOffset.UtcNow;

        // Half an hour of rap right before the listener switches to the quiet seed.
        for (var index = 0; index < 10; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = index % 2 == 0 ? rapA.Id : rapB.Id,
                PlayedAt = now.AddMinutes(-30 + index * 2),
                DurationSeconds = 200,
                ListenedSeconds = 200,
                Completed = true
            });
        }

        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = seed.Id,
            PlayedAt = now.AddMinutes(-1),
            DurationSeconds = 200,
            ListenedSeconds = 10,
            Completed = false
        });
        database.SongFeatures.AddRange(
            Features(seed.Id, 0.2, 0.4, 0.3, 0.3, 0.8, 90),
            Features(sameVibe.Id, 0.2, 0.4, 0.3, 0.3, 0.8, 90),
            Features(rapA.Id, 0.9, 0.3, 0.8, 0.5, 0.1, 140),
            Features(rapB.Id, 0.9, 0.3, 0.8, 0.5, 0.1, 140));
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId, [seed.Id], count: 2, seedSongId: seed.Id);

        // The rap plays sit inside the 45-minute window but before the station
        // started, so the live profile must be the seed, not the previous vibe.
        Assert.Equal(sameVibe.Id, radio[0].Song.Id);
    }

    [Fact]
    public async Task AStationStartedAtCutsThePreviousVibeBeforeTheSeedPlayLands()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "976-EVIL", "Deftones", genre: "Alternative Rock");
        var sameVibe = AddSong(database, "Space Song", "Deftones", genre: "Alternative Rock");
        var rap = AddSong(database, "Rap A", "Travis Scott", genre: "Alternative Rock");
        var now = DateTimeOffset.UtcNow;

        // Half an hour of rap, but the seed's play row has not been written yet:
        // the recommendation request beat POST /played by a few milliseconds.
        for (var index = 0; index < 10; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = rap.Id,
                PlayedAt = now.AddMinutes(-30 + index * 2),
                DurationSeconds = 200,
                ListenedSeconds = 200,
                Completed = true
            });
        }

        await database.SongFeatures.AddRangeAsync(
            Features(seed.Id, 0.2, 0.4, 0.3, 0.3, 0.8, 90),
            Features(sameVibe.Id, 0.2, 0.4, 0.3, 0.3, 0.8, 90),
            Features(rap.Id, 0.9, 0.3, 0.8, 0.5, 0.1, 140));
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id,
            stationStartedAt: now);

        // The client clock is the only reliable station start until the play row
        // exists; without it the previous rap session would still vote.
        Assert.Equal(sameVibe.Id, radio[0].Song.Id);
    }

    [Fact]
    public async Task TheSeedLaneAcceptsSiblingGenres()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "15 Step", "Radiohead", genre: "Alternative Rock");
        var sibling = AddSong(database, "Space Song", "Beach House", genre: "Dream Pop");
        var rap = AddSong(database, "WAKE UP", "Travis Scott", genre: "Rap");
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 4; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = rap.Id,
                PlayedAt = now.AddDays(-(2 + index)),
                SessionId = Guid.NewGuid()
            });
        }
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId, [seed.Id], count: 2, seedSongId: seed.Id);

        // "Dream Pop" has a different tag but the same family as the seed.
        Assert.Equal(sibling.Id, radio[0].Song.Id);
    }

    [Fact]
    public async Task TimbreSeparatesTracksWithTheSameScalars()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var anchor = AddSong(database, "Anchor", "Artist A");
        var twin = AddSong(database, "Twin", "Artist B");
        var other = AddSong(database, "Other", "Artist C");

        var mean = Enumerable.Repeat(1.0, 13).ToArray();
        mean[1] = 6;
        mean[2] = -4;
        var opposite = Enumerable.Repeat(1.0, 13).ToArray();
        opposite[1] = -6;
        opposite[2] = 4;
        var deviation = Enumerable.Repeat(2.0, 13).ToArray();

        database.SongFeatures.AddRange(
            Features(anchor.Id, 0.5, 0.5, 0.5, 0.5, 0.5, 100, mean, deviation),
            Features(twin.Id, 0.5, 0.5, 0.5, 0.5, 0.5, 100, mean, deviation),
            Features(other.Id, 0.5, 0.5, 0.5, 0.5, 0.5, 100, opposite, deviation));
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = anchor.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        // The six scalars are identical; only the MFCC timbre tells them apart.
        Assert.Equal(twin.Id, home.Recommended[0].Song.Id);
    }

    [Fact]
    public async Task HomeKeepsOneTrackPerArtistAndAlbum()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        for (var index = 0; index < 14; index++)
        {
            AddSong(database, $"Solo {index}", $"Artist {index}", album: $"Album {index}");
        }

        // A prolific act with several tracks from the same album must not fill the
        // shelf: its artist appears at most once and so does the album.
        for (var index = 0; index < 6; index++)
        {
            AddSong(database, $"Hit {index}", "Prolific", album: "Greatest Hits");
        }

        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        Assert.Equal(12, home.Recommended.Length);
        Assert.Equal(
            home.Recommended.Length,
            home.Recommended.Select(item => item.Song.Artist).Distinct().Count());
        Assert.Equal(
            home.Recommended.Length,
            home.Recommended.Select(item => item.Song.Album).Distinct().Count());
        Assert.Equal(1, home.Recommended.Count(item => item.Song.Artist == "Prolific"));
    }

    [Fact]
    public async Task HomeReservesSlotsForArtistsTheListenerHasNotPlayed()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        // Ten established artists, four tracks each and a recent play on every one,
        // so the normal shelf is dominated by names the listener already knows.
        for (var artist = 0; artist < 10; artist++)
        {
            for (var track = 0; track < 4; track++)
            {
                var song = AddSong(database, $"Known {artist}-{track}", $"Known {artist}");
                database.PlayEvents.Add(new PlayEvent
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    SongId = song.Id,
                    PlayedAt = now.AddDays(-2),
                    SessionId = Guid.NewGuid()
                });
            }
        }

        // Eight untouched tracks from artists who have never been played: the pure
        // exploration pool.
        var fresh = Enumerable.Range(0, 8)
            .Select(index => AddSong(database, $"Fresh {index}", $"Fresh Artist {index}"))
            .ToArray();
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(userId);

        var explore = home.Recommended
            .Where(item => item.Reason.StartsWith("A new artist", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(4, explore.Length);
        Assert.All(explore, item => Assert.Contains(item.Song.Id, fresh.Select(song => song.Id)));
    }

    [Fact]
    public async Task HomeCoolsDownTracksItKeepsShowingWithoutAPlay()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var songs = new List<Song>();
        for (var index = 0; index < 12; index++)
        {
            // One shared genre keeps every track on the same content score, so the
            // impression cooldown is the only thing that can move the order.
            songs.Add(AddSong(database, $"Track {index}", $"Artist {index}", genre: "Rock"));
        }

        // A like gives Home a taste signal, so it uses the full scoring path where
        // the impression cooldown is applied instead of the cold-start shelf.
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = songs[0].Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        // Under 40 songs, so Home stays deterministic (no sampling) and the only
        // thing that can reorder the shelf is the impression decay.
        var service = new RecommendationService(
            database,
            new MemoryCache(new MemoryCacheOptions()));

        // Two impressions of the same tracks, neither followed by a play.
        await service.GetHomeAsync(userId);
        await service.GetHomeAsync(userId);

        // A brand-new track appears after the two impressions. It has not been
        // shown, so it keeps its full score while the repeat offenders are halved.
        var fresh = AddSong(database, "Zzz brand new track", "Fresh Artist", genre: "Rock");
        await database.SaveChangesAsync();

        var home = await service.GetHomeAsync(userId);

        // The title sorts last, so only the cooldown on the repeated tracks can
        // let the new one lead.
        Assert.Equal(fresh.Id, home.Recommended[0].Song.Id);
    }

    [Fact]
    public async Task RadioUsesEveryExploreSlotInTheBatch()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        // Ten known artists give the station a strong, played history...
        for (var artist = 0; artist < 10; artist++)
        {
            for (var track = 0; track < 4; track++)
            {
                var song = AddSong(database, $"Known {artist}-{track}", $"Known {artist}");
                database.PlayEvents.Add(new PlayEvent
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    SongId = song.Id,
                    PlayedAt = now.AddDays(-2),
                    SessionId = Guid.NewGuid()
                });
            }
        }

        // ...and ten untouched artists fill the exploration pool.
        for (var index = 0; index < 10; index++)
        {
            AddSong(database, $"Fresh {index}", $"Fresh Artist {index}");
        }

        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database)
            .GetRadioAsync(userId, [], count: 12);

        // A 12-track batch has explore slots at positions 3, 7 and 11; every one
        // of them must survive instead of only the first.
        Assert.Equal(
            3,
            radio.Count(item => item.Reason.StartsWith("A new artist", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnExplicitRefreshRollsTheHomeOrderImmediately()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 45; index++)
        {
            var song = AddSong(database, $"Track {index:00}", $"Artist {index}");
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = song.Id,
                PlayedAt = now.AddDays(-2),
                SessionId = Guid.NewGuid()
            });
        }

        await database.SaveChangesAsync();
        var service = new RecommendationService(database);

        var first = await service.GetHomeAsync(userId, refresh: "first");
        var sameRefresh = await service.GetHomeAsync(userId, refresh: "first");
        var otherRefresh = await service.GetHomeAsync(userId, refresh: "second");

        // The same nonce reproduces the same shelf...
        Assert.Equal(
            first.Recommended.Select(item => item.Song.Id),
            sameRefresh.Recommended.Select(item => item.Song.Id));
        // ...and a new one re-rolls it without waiting for the three-hour window.
        Assert.NotEqual(
            first.Recommended.Select(item => item.Song.Id),
            otherRefresh.Recommended.Select(item => item.Song.Id));
    }

    [Fact]
    public async Task BlockedArtistIsKeptOutOfHomeAndRadioUntilUnblocked()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var liked = AddSong(database, "First Train", "City Lights");
        AddSong(database, "Second Train", "City Lights");
        AddSong(database, "Quiet Orbit", "Soft Circuits");
        AddSong(database, "Night Drive", "Soft Circuits");
        database.LikedSongs.Add(new LikedSong
        {
            UserId = userId,
            SongId = liked.Id,
            LikedAt = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);

        // Blocking ignores surrounding whitespace and is idempotent, so a second
        // click (or a different casing) does not create a duplicate row.
        Assert.True(await service.BlockArtistAsync(userId, "City Lights"));
        Assert.True(await service.BlockArtistAsync(userId, "  city lights  "));
        Assert.Equal(new[] { "City Lights" }, await service.GetBlockedArtistsAsync(userId));

        var home = await service.GetHomeAsync(userId);
        Assert.DoesNotContain(home.Recommended, item => item.Song.Artist == "City Lights");
        // The block is per listener, so the other artist still fills the shelf.
        Assert.Contains(home.Recommended, item => item.Song.Artist == "Soft Circuits");

        var radio = await service.GetRadioAsync(userId, [], count: 10);
        Assert.DoesNotContain(radio, item => item.Song.Artist == "City Lights");
        Assert.Contains(radio, item => item.Song.Artist == "Soft Circuits");

        // Unblocking puts the artist back in play.
        Assert.True(await service.UnblockArtistAsync(userId, "City Lights"));
        Assert.Empty(await service.GetBlockedArtistsAsync(userId));
        var restored = await service.GetHomeAsync(userId);
        Assert.Contains(restored.Recommended, item => item.Song.Artist == "City Lights");
    }

    [Fact]
    public async Task BlockingAnArtistHidesTracksWhereTheyAreOnlyAGuest()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var feature = AddSong(database, "Guest Verse", "City Lights feat. Guest");
        var featuring = AddSong(database, "Guest Hook", "City Lights featuring Guest");
        AddSong(database, "Quiet Orbit", "Soft Circuits");

        var service = new RecommendationService(database);
        // Cold start: with no history the radio offers the newest tracks, so the
        // featured tracks really are candidates before the block is applied.
        var before = await service.GetRadioAsync(userId, [], count: 10);
        Assert.Contains(before, item => item.Song.Id == feature.Id);
        Assert.Contains(before, item => item.Song.Id == featuring.Id);

        Assert.True(await service.BlockArtistAsync(userId, "Guest"));

        var after = await service.GetRadioAsync(userId, [], count: 10);
        Assert.DoesNotContain(after, item => item.Song.Id == feature.Id);
        Assert.DoesNotContain(after, item => item.Song.Id == featuring.Id);
        Assert.Contains(after, item => item.Song.Artist == "Soft Circuits");
    }

    [Fact]
    public async Task SimilarSongsHideBlockedArtistsAndNotForMeTracks()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "Seed", "Artist A", genre: "Rock");
        var blocked = AddSong(database, "Blocked Hit", "Blocked Artist", genre: "Rock");
        var guest = AddSong(database, "Guest Hit", "Good Artist feat. Blocked Artist", genre: "Rock");
        var rejected = AddSong(database, "Rejected Hit", "Rejected Artist", genre: "Rock");
        var rejectedSibling = AddSong(database, "Rejected Sibling", "Rejected Artist", genre: "Rock");
        var allowed = AddSong(database, "Allowed Hit", "Good Artist", genre: "Rock");
        database.SongFeatures.AddRange(
            Features(seed.Id, 0.8, 0.5, 0.7, 0.6, 0.1, 120),
            Features(blocked.Id, 0.81, 0.5, 0.7, 0.6, 0.1, 120),
            Features(guest.Id, 0.82, 0.5, 0.7, 0.6, 0.1, 120),
            Features(rejected.Id, 0.83, 0.5, 0.7, 0.6, 0.1, 120),
            Features(rejectedSibling.Id, 0.84, 0.5, 0.7, 0.6, 0.1, 120),
            Features(allowed.Id, 0.85, 0.5, 0.7, 0.6, 0.1, 120));
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);
        Assert.True(await service.BlockArtistAsync(userId, "Blocked Artist"));
        Assert.True(await service.RecordFeedbackAsync(userId, rejected.Id, "less"));

        var similar = await service.GetSimilarAsync(userId, seed.Id, 10);

        Assert.DoesNotContain(similar, item => item.Song.Id == blocked.Id);
        Assert.DoesNotContain(similar, item => item.Song.Id == guest.Id);
        Assert.DoesNotContain(similar, item => item.Song.Id == rejected.Id);
        Assert.DoesNotContain(similar, item => item.Song.Id == rejectedSibling.Id);
        Assert.Contains(similar, item => item.Song.Id == allowed.Id);
    }

    [Fact]
    public async Task SeededRadioPrefersRomanianTracksForARomanianSeed()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var seed = AddSong(database, "Seed", "Puya", genre: "Romanian trap");
        var romanianTrap = AddSong(database, "Romana", "Artist B", genre: "Trap românesc");
        var romanianManele = AddSong(database, "Manele", "Artist C", genre: "Manele");
        var usTrap = AddSong(database, "US Trap", "US Artist", genre: "Trap");
        var usNext = AddSong(database, "US Next", "US Artist", genre: "Trap");
        for (var index = 0; index < 6; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = usTrap.Id,
                PlayedAt = now.AddDays(-2).AddMinutes(index * 4),
                SessionId = Guid.NewGuid(),
                DurationSeconds = 200,
                ListenedSeconds = 190,
                Completed = true
            });
        }
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id);

        Assert.Equal(2, radio.Length);
        Assert.DoesNotContain(radio, item => item.Song.Id == usTrap.Id);
        Assert.DoesNotContain(radio, item => item.Song.Id == usNext.Id);
        Assert.Equal(
            new[] { romanianTrap.Id, romanianManele.Id }.OrderBy(id => id),
            radio.Select(item => item.Song.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task SeededRadioPrefersTheSameLanguageGroupForAGenericGenreSeed()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "Smiley Song", "Smiley", genre: "Pop", country: "RO");
        var romanian = AddSong(database, "Romana", "Inna", genre: "Pop", country: "RO");
        var moldovan = AddSong(database, "Moldovenesca", "Carla's Dreams", genre: "Pop", country: "MD");
        var spanish = AddSong(database, "Spanish", "Spanish Artist", genre: "Pop", country: "ES");
        var american = AddSong(database, "American", "Alice in Chains", genre: "Pop", country: "US");
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id);

        Assert.Equal(
            new[] { romanian.Id, moldovan.Id }.OrderBy(id => id),
            radio.Select(item => item.Song.Id).OrderBy(id => id));
        Assert.DoesNotContain(radio, item => item.Song.Id == spanish.Id);
        Assert.DoesNotContain(radio, item => item.Song.Id == american.Id);
    }

    [Fact]
    public async Task SeededRadioGroupsSpainAndArgentinaTogether()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "Seed", "Spanish Artist", genre: "Pop", country: "ES");
        var argentinian = AddSong(database, "Argentina", "Argentinian Artist", genre: "Pop", country: "AR");
        var mexican = AddSong(database, "Mexico", "Mexican Artist", genre: "Pop", country: "MX");
        var american = AddSong(database, "American", "US Artist", genre: "Pop", country: "US");
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id);

        Assert.Equal(
            new[] { argentinian.Id, mexican.Id }.OrderBy(id => id),
            radio.Select(item => item.Song.Id).OrderBy(id => id));
        Assert.DoesNotContain(radio, item => item.Song.Id == american.Id);
    }

    [Fact]
    public async Task RecentRomanianPlaysSteerTheRadioTowardsRomanianTracks()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var oldRock = AddSong(database, "Old Rock", "Rock Band", genre: "Rock", country: "US");
        var oldRockNext = AddSong(database, "Old Rock Next", "Rock Band 2", genre: "Rock", country: "US");
        var romanianPlayed = AddSong(database, "Romana", "Smiley", genre: "Pop", country: "RO");
        var romanianNext = AddSong(database, "Romana Next", "Inna", genre: "Pop", country: "RO");
        var american = AddSong(database, "American", "US Artist", genre: "Pop", country: "US");
        for (var index = 0; index < 6; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = oldRock.Id,
                PlayedAt = now.AddDays(-30).AddMinutes(index * 4),
                SessionId = Guid.NewGuid(),
                DurationSeconds = 200,
                ListenedSeconds = 190,
                Completed = true
            });
        }

        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = romanianPlayed.Id,
            PlayedAt = now.AddMinutes(-20),
            SessionId = Guid.NewGuid(),
            DurationSeconds = 200,
            ListenedSeconds = 190,
            Completed = true
        });
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [],
            count: 2);

        Assert.Equal(romanianNext.Id, radio[0].Song.Id);
        Assert.NotEqual(oldRockNext.Id, radio[0].Song.Id);
        Assert.NotEqual(american.Id, radio[0].Song.Id);
    }

    [Fact]
    public async Task HomeOriginFilterKeepsTheWholeLanguageGroup()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var romanian = AddSong(database, "Romana", "Smiley", genre: "Pop", country: "RO");
        var moldovan = AddSong(database, "Moldovenesca", "Carla's Dreams", genre: "Rock", country: "MD");
        var argentinian = AddSong(database, "Argentina", "Artist", genre: "Pop", country: "AR");
        var american = AddSong(database, "American", "Artist", genre: "Rock", country: "US");
        await database.SaveChangesAsync();

        var home = await new RecommendationService(database).GetHomeAsync(
            userId,
            new RecommendationFilters(Origin: "RO"));

        Assert.Equal(
            new[] { romanian.Id, moldovan.Id }.OrderBy(id => id),
            home.Recommended.Select(item => item.Song.Id).OrderBy(id => id));
        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == argentinian.Id);
        Assert.DoesNotContain(home.Recommended, item => item.Song.Id == american.Id);
        Assert.Contains("romanian", home.Origins ?? []);
        Assert.Contains("latin", home.Origins ?? []);
        Assert.Contains("english", home.Origins ?? []);
    }

    [Fact]
    public async Task SameTypeRadioKeepsOnlyTheSeedsGenreAndSceneUntilExhausted()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var seed = AddSong(database, "Seed", "Smiley", genre: "Pop", country: "RO");
        var romanianPop = AddSong(database, "Romana", "Artist B", genre: "Pop", country: "RO");
        var moldovanPop = AddSong(database, "Moldova", "Artist C", genre: "Pop", country: "MD");
        var synthpop = AddSong(database, "Synth", "Artist D", genre: "Synthpop", country: "RO");
        var romanianRock = AddSong(database, "Rock", "Artist E", genre: "Rock", country: "RO");
        var americanPop = AddSong(database, "US Pop", "Artist F", genre: "Pop", country: "US");
        for (var index = 0; index < 6; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = americanPop.Id,
                PlayedAt = now.AddDays(-1).AddMinutes(index * 4),
                SessionId = Guid.NewGuid(),
                DurationSeconds = 200,
                ListenedSeconds = 190,
                Completed = true
            });
        }
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);
        var filters = new RecommendationFilters(SameType: true);
        var radio = await service.GetRadioAsync(
            userId,
            [seed.Id],
            count: 10,
            filters: filters,
            seedSongId: seed.Id);

        Assert.Equal(
            new[] { romanianPop.Id, moldovanPop.Id, synthpop.Id }.OrderBy(id => id),
            radio.Select(item => item.Song.Id).OrderBy(id => id));
        Assert.DoesNotContain(radio, item => item.Song.Id == romanianRock.Id);
        Assert.DoesNotContain(radio, item => item.Song.Id == americanPop.Id);

        var exhausted = await service.GetRadioAsync(
            userId,
            [seed.Id, .. radio.Select(item => item.Song.Id)],
            count: 10,
            filters: filters,
            seedSongId: seed.Id);
        Assert.Empty(exhausted);
    }

    [Fact]
    public async Task RadioResolvesAMissingSeedOriginBeforeRanking()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "Smiley Song", "Smiley", genre: "Pop");
        var romanian = AddSong(database, "Romana", "Inna", genre: "Pop", country: "RO");
        var american = AddSong(database, "American", "Alice in Chains", genre: "Pop", country: "US");
        await database.SaveChangesAsync();

        using var http = new HttpClient(new SmileyWikidataHandler())
        {
            BaseAddress = new Uri("https://www.wikidata.org")
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Origins:DelayMilliseconds"] = "0"
            })
            .Build();
        var origins = new ArtistOriginLookupService(
            new SingleClientFactory(http),
            configuration,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtistOriginLookupService>.Instance);
        var service = new RecommendationService(database, origins: origins);

        var radio = await service.GetRadioAsync(userId, [seed.Id], count: 1, seedSongId: seed.Id);

        Assert.Equal(romanian.Id, radio[0].Song.Id);
        Assert.DoesNotContain(radio, item => item.Song.Id == american.Id);
        database.ChangeTracker.Clear();
        Assert.Equal("RO", (await database.Songs.SingleAsync(song => song.Id == seed.Id)).Country);
    }

    [Fact]
    public async Task ColdStartRadioKeepsARomanianSeedInRomanianCompany()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var seed = AddSong(database, "Seed", "Puya", genre: "Romanian trap");
        var romanian = AddSong(database, "Romana", "Artist B", genre: "Trap românesc");
        var english = AddSong(database, "English", "Artist C", genre: "Trap");

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [seed.Id],
            count: 2,
            seedSongId: seed.Id);

        Assert.Equal(romanian.Id, radio[0].Song.Id);
        Assert.Contains(radio, item => item.Song.Id == english.Id);
    }

    [Fact]
    public async Task RecentLatinPopPlaysSteerTheRadioTowardsLatinPop()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var oldRock = AddSong(database, "Old Rock", "Rock Band", genre: "Rock");
        var oldRockNext = AddSong(database, "Old Rock Next", "Rock Band", genre: "Rock");
        var latinPlayed = AddSong(database, "Latin Hit", "Latin Artist", genre: "Latin Pop");
        var latinNext = AddSong(database, "Latin Next", "Other Latin", genre: "Latin Pop");
        for (var index = 0; index < 6; index++)
        {
            database.PlayEvents.Add(new PlayEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                SongId = oldRock.Id,
                PlayedAt = now.AddDays(-30).AddMinutes(index * 4),
                SessionId = Guid.NewGuid(),
                DurationSeconds = 200,
                ListenedSeconds = 190,
                Completed = true
            });
        }
        database.PlayEvents.Add(new PlayEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SongId = latinPlayed.Id,
            PlayedAt = now.AddMinutes(-20),
            SessionId = Guid.NewGuid(),
            DurationSeconds = 200,
            ListenedSeconds = 190,
            Completed = true
        });
        await database.SaveChangesAsync();

        var radio = await new RecommendationService(database).GetRadioAsync(
            userId,
            [],
            count: 2);

        Assert.Equal(latinNext.Id, radio[0].Song.Id);
        Assert.NotEqual(oldRockNext.Id, radio[0].Song.Id);
    }

    [Fact]
    public async Task NotForMeHidesTheArtistFromRadioToo()
    {
        await using var database = CreateDatabase();
        var userId = Guid.NewGuid();
        var rejected = AddSong(database, "Rejected", "City Lights", genre: "Rock");
        var sibling = AddSong(database, "Rejected Sibling", "City Lights", genre: "Rock");
        AddSong(database, "Quiet Orbit", "Soft Circuits", genre: "Pop");
        await database.SaveChangesAsync();

        var service = new RecommendationService(database);
        Assert.True(await service.RecordFeedbackAsync(userId, rejected.Id, "less"));
        var radio = await service.GetRadioAsync(userId, [], count: 10);

        Assert.DoesNotContain(radio, item => item.Song.Id == rejected.Id);
        Assert.DoesNotContain(radio, item => item.Song.Id == sibling.Id);
    }

    private static Song AddSong(
        MusicDbContext database,
        string title,
        string artist,
        int? durationSeconds = 180,
        string? album = null,
        string? genre = null,
        string? country = null)
    {
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            Album = album,
            Genre = genre,
            Country = country,
            FilePath = $"/music/{title.Replace(' ', '-').ToLowerInvariant()}.mp3",
            Format = "mp3",
            DurationSeconds = durationSeconds,
            SizeBytes = 1024,
            ModifiedAt = DateTimeOffset.UtcNow,
            IndexedAt = DateTimeOffset.UtcNow
        };
        database.Songs.Add(song);
        database.SaveChanges();
        return song;
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class SmileyWikidataHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var json = "{\"search\":[{\"label\":\"Smiley\",\"description\":\"Romanian musician\"}]}";
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private static SongFeatures Features(
        Guid songId,
        double energy,
        double valence,
        double danceability,
        double brightness,
        double acousticness,
        double? bpm,
        double[]? mfccMean = null,
        double[]? mfccStd = null)
    {
        return new SongFeatures
        {
            SongId = songId,
            Bpm = bpm,
            Energy = energy,
            Valence = valence,
            Danceability = danceability,
            Brightness = brightness,
            Acousticness = acousticness,
            MfccMean = mfccMean,
            MfccStd = mfccStd,
            AnalyzedAt = DateTimeOffset.UtcNow,
            AnalyzerVersion = "2"
        };
    }

    private static MusicDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MusicDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
}
