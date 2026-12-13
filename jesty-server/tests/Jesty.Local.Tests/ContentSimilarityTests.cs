using Jesty.Music.Api.Services;

namespace Jesty.Local.Tests;

public sealed class ContentSimilarityTests
{
    [Fact]
    public void Unanalysed_tracks_have_no_vector()
    {
        Assert.Empty(ContentSimilarity.Vector(null));
    }

    [Fact]
    public void Vector_folds_tempo_into_the_unit_range()
    {
        var fast = ContentSimilarity.Vector(Features(bpm: 180));
        var slow = ContentSimilarity.Vector(Features(bpm: 60));

        Assert.Equal(ContentSimilarity.Dimensions, fast.Length);
        Assert.Equal(1.0, fast[5], 3);
        Assert.Equal(0.0, slow[5], 3);
    }

    [Fact]
    public void Cosine_is_one_for_identical_vectors_and_zero_for_empty()
    {
        var vector = ContentSimilarity.Vector(Features());

        Assert.Equal(1.0, ContentSimilarity.Cosine(vector, vector), 3);
        Assert.Equal(0.0, ContentSimilarity.Cosine([], vector), 3);
    }

    [Fact]
    public void Cosine_is_higher_for_more_similar_sound()
    {
        var target = ContentSimilarity.Vector(Features(
            energy: 0.90, valence: 0.50, danceability: 0.80, brightness: 0.70,
            acousticness: 0.10, bpm: 120));
        var near = ContentSimilarity.Vector(Features(
            energy: 0.88, valence: 0.52, danceability: 0.78, brightness: 0.68,
            acousticness: 0.12, bpm: 118));
        var far = ContentSimilarity.Vector(Features(
            energy: 0.10, valence: 0.90, danceability: 0.20, brightness: 0.30,
            acousticness: 0.90, bpm: 70));

        Assert.True(ContentSimilarity.Cosine(target, near) > ContentSimilarity.Cosine(target, far));
    }

    [Fact]
    public void Vector_skips_c0_in_both_mfcc_blocks()
    {
        var vector = ContentSimilarity.Vector(Features(
            mfccMean: Coefficients(99),
            mfccStd: Coefficients(-99)));

        // c0 mostly tracks loudness, so neither mean nor deviation may enter.
        var expected = Math.Tanh(1d / 8);
        Assert.Equal(expected, vector[6], 3);
        Assert.Equal(expected, vector[18], 3);
    }

    [Fact]
    public void Similarity_blends_mood_and_timbre_separately()
    {
        // Same mood, opposite timbre: only the mood block can match.
        Assert.Equal(0.45, ContentSimilarity.Similarity(Block(1, 1), Block(1, -1)), 3);
        // Same timbre, opposite mood: only the timbre block can match.
        Assert.Equal(0.55, ContentSimilarity.Similarity(Block(1, 1), Block(-1, 1)), 3);
        Assert.Equal(1.0, ContentSimilarity.Similarity(Block(1, 1), Block(1, 1)), 3);
    }

    [Fact]
    public void Similarity_falls_back_to_mood_without_mfcc()
    {
        var loud = ContentSimilarity.Vector(Features(energy: 0.9, bpm: 120));
        var quiet = ContentSimilarity.Vector(Features(energy: 0.2, bpm: 90));

        Assert.Equal(
            ContentSimilarity.Cosine(loud, quiet),
            ContentSimilarity.Similarity(loud, quiet),
            3);
    }

    [Fact]
    public void Centroid_averages_and_ignores_empty_vectors()
    {
        var centroid = ContentSimilarity.Centroid(
        [
            ContentSimilarity.Vector(Features(bpm: 60)),
            ContentSimilarity.Vector(Features(bpm: 180)),
            [],
        ]);

        Assert.Equal(ContentSimilarity.Dimensions, centroid.Length);
        Assert.Equal(0.5, centroid[5], 3);
    }

    [Fact]
    public void Missing_bpm_leaves_tempo_out_of_the_vector()
    {
        var vector = ContentSimilarity.Vector(Features(bpm: null));

        Assert.True(double.IsNaN(vector[5]));
    }

    [Fact]
    public void Cosine_skips_a_dimension_either_vector_lacks()
    {
        var withTempo = ContentSimilarity.Vector(Features(bpm: 120));
        var withoutTempo = ContentSimilarity.Vector(Features(bpm: null));

        // The five shared descriptors still give a full match.
        Assert.Equal(1.0, ContentSimilarity.Cosine(withTempo, withoutTempo), 3);
    }

    [Fact]
    public void Center_subtracts_the_library_mean()
    {
        var centered = ContentSimilarity.Center(
            [1, 1, 1, 1, 1, 1],
            [0.5, 0.5, 0.5, 0.5, 0.5, 0.5]);

        Assert.All(centered, value => Assert.Equal(0.5, value, 3));
    }

    [Fact]
    public void Centering_keeps_unrelated_sounds_further_apart()
    {
        var loud = ContentSimilarity.Vector(Features(
            energy: 0.90, valence: 0.60, danceability: 0.80, brightness: 0.70,
            acousticness: 0.20, bpm: 120));
        var quiet = ContentSimilarity.Vector(Features(
            energy: 0.70, valence: 0.90, danceability: 0.60, brightness: 0.80,
            acousticness: 0.30, bpm: 120));
        var mean = ContentSimilarity.Centroid([loud, quiet]);

        var raw = ContentSimilarity.Cosine(loud, quiet);
        var centered = ContentSimilarity.Cosine(
            ContentSimilarity.Center(loud, mean),
            ContentSimilarity.Center(quiet, mean));

        // Two near-opposite tracks still have a high raw cosine because every
        // descriptor is positive; centring is what separates them.
        Assert.True(raw > 0.5);
        Assert.True(centered < raw);
    }

    private static RecommendationFeatures Features(
        double energy = 0.5,
        double valence = 0.5,
        double danceability = 0.5,
        double brightness = 0.5,
        double acousticness = 0.5,
        double? bpm = 120,
        double[]? mfccMean = null,
        double[]? mfccStd = null)
    {
        return new RecommendationFeatures(
            Guid.NewGuid(), bpm, energy, valence, danceability, brightness, acousticness,
            mfccMean, mfccStd);
    }

    private static double[] Coefficients(double first, double rest = 1) =>
        [first, rest, rest, rest, rest, rest, rest, rest, rest, rest, rest, rest, rest];

    private static double[] Block(double mood, double timbre)
    {
        var vector = new double[ContentSimilarity.Dimensions];
        for (var index = 0; index < 6; index++)
        {
            vector[index] = mood;
        }

        for (var index = 6; index < vector.Length; index++)
        {
            vector[index] = timbre;
        }

        return vector;
    }
}
