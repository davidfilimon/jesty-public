using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class SimilarSongsTests
{
    private static readonly DateTimeOffset IndexedAt = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ranks_a_close_sound_before_a_different_one_and_keeps_the_seed_out()
    {
        var seed = Song("Seed", "Artist A", "Seed Album", "Rock");
        var close = Song("Close", "Artist B", "Other Album", "Rock");
        var far = Song("Far", "Artist C", "Far Album", "Classical");
        var sameArtist = Song("Same artist", "Artist A", "Another Album", "Ambient");
        var features = new Dictionary<Guid, RecommendationFeatures>
        {
            [seed.Id] = Audio(seed.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
            [close.Id] = Audio(close.Id, 118, 0.78, 0.62, 0.68, 0.72, 0.12),
            [far.Id] = Audio(far.Id, 70, 0.10, 0.20, 0.20, 0.20, 0.90),
            [sameArtist.Id] = Audio(sameArtist.Id, 65, 0.15, 0.25, 0.25, 0.25, 0.85),
        };

        var results = RecommendationCore.RankSimilar(
            seed.Id,
            [seed, close, far, sameArtist],
            features,
            count: 10);

        Assert.Equal(close.Id, results[0].SongId);
        Assert.DoesNotContain(seed.Id, results.Select(result => result.SongId));
        var artistMatch = Assert.Single(results, result => result.SongId == sameArtist.Id);
        Assert.Equal("Same artist", artistMatch.Reason);
        Assert.Equal($"Similar to {seed.Title}", results[0].Reason);
    }

    [Fact]
    public void Falls_back_to_the_artist_when_no_audio_features_exist()
    {
        var seed = Song("Seed", "Artist A", "Seed Album", genre: null);
        var sameArtist = Song("Same artist", "Artist A", "Another Album", genre: null);
        var otherArtist = Song("Other", "Artist B", "Other Album", genre: null);

        var results = RecommendationCore.RankSimilar(
            seed.Id,
            [seed, sameArtist, otherArtist],
            new Dictionary<Guid, RecommendationFeatures>(),
            count: 10);

        var only = Assert.Single(results);
        Assert.Equal(sameArtist.Id, only.SongId);
        Assert.Equal("Same artist", only.Reason);
    }

    [Fact]
    public void Prefers_the_seeds_origin_when_the_sound_is_equally_close()
    {
        var seed = Song("Seed", "Artist A", "Seed Album", "Romanian trap");
        var romanian = Song("Romanian", "Artist B", "Other Album", "Trap românesc");
        var english = Song("English", "Artist C", "Other Album", "Trap");
        var features = new Dictionary<Guid, RecommendationFeatures>
        {
            [seed.Id] = Audio(seed.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
            [romanian.Id] = Audio(romanian.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
            [english.Id] = Audio(english.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
        };

        var results = RecommendationCore.RankSimilar(
            seed.Id,
            [seed, english, romanian],
            features,
            count: 2);

        Assert.Equal(romanian.Id, results[0].SongId);
    }

    [Fact]
    public void Groups_the_seeds_language_so_spanish_and_argentinian_tracks_match()
    {
        var seed = Song("Seed", "Artist A", "Seed Album", "Pop", country: "ES");
        var argentinian = Song("Argentinian", "Artist B", "Other Album", "Pop", country: "AR");
        var american = Song("American", "Artist C", "Other Album", "Pop", country: "US");
        var features = new Dictionary<Guid, RecommendationFeatures>
        {
            [seed.Id] = Audio(seed.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
            [argentinian.Id] = Audio(argentinian.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
            [american.Id] = Audio(american.Id, 120, 0.80, 0.60, 0.70, 0.70, 0.10),
        };

        var results = RecommendationCore.RankSimilar(
            seed.Id,
            [seed, american, argentinian],
            features,
            count: 2);

        Assert.Equal(argentinian.Id, results[0].SongId);
    }

    [Fact]
    public void Returns_nothing_for_an_unknown_seed()
    {
        var song = Song("Song", "Artist A", "Album", "Rock");

        var results = RecommendationCore.RankSimilar(
            Guid.NewGuid(),
            [song],
            new Dictionary<Guid, RecommendationFeatures>(),
            count: 10);

        Assert.Empty(results);
    }

    private static RecommendationSong Song(
        string title,
        string artist,
        string album,
        string? genre,
        string? country = null) =>
        new(Guid.NewGuid(), title, artist, album, genre, 2024, IndexedAt, country);

    private static RecommendationFeatures Audio(
        Guid songId,
        double? bpm,
        double energy,
        double valence,
        double danceability,
        double brightness,
        double acousticness) =>
        new(songId, bpm, energy, valence, danceability, brightness, acousticness);
}
