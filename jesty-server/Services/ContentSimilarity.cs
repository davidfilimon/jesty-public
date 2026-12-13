namespace Jesty.Music.Api.Services;

/// <summary>
/// Content similarity for the hybrid scorer. Each analysed track becomes a small
/// vector of normalised audio descriptors; the vectors are centred on the library
/// mean before the cosine, because all descriptors are positive and raw cosine of
/// two loud tracks stays near 0.9 even when they sound nothing alike.
/// </summary>
public static class ContentSimilarity
{
    /// <summary>
    /// Six mood/tempo scalars and 24 timbre dimensions (MFCC means and deviations
    /// without c0, which mostly tracks loudness). The timbre is what separates a
    /// fuzzed guitar from an 808 even when both are slow and quiet.
    /// </summary>
    public const int Dimensions = 30;
    private const int MoodDimensions = 6;
    private const int TimbreMeans = 12;
    private const int TimbreDeviations = 12;

    /// <summary>
    /// Normalised audio vector, or an empty array when the track has not been
    /// analysed. Missing values stay <see cref="double.NaN"/> so the similarity
    /// skips those dimensions instead of pretending they are zero.
    /// </summary>
    public static double[] Vector(RecommendationFeatures? features)
    {
        if (features is null)
        {
            return [];
        }

        // BPM sits on a very different scale from the 0..1 descriptors; fold the
        // common 60..180 range into 0..1 so tempo cannot dominate the cosine.
        var tempo = features.Bpm is { } bpm
            ? Math.Clamp((bpm - 60d) / 120d, 0d, 1d)
            : double.NaN;

        var vector = new double[Dimensions];
        vector[0] = Clamp01(features.Energy);
        vector[1] = Clamp01(features.Valence);
        vector[2] = Clamp01(features.Danceability);
        vector[3] = Clamp01(features.Brightness);
        vector[4] = Clamp01(features.Acousticness);
        vector[5] = tempo;

        // MFCCs are unbounded; a tanh keeps an outlier from setting the cosine
        // direction. c0 is skipped because it mostly measures loudness.
        for (var index = 0; index < TimbreMeans; index++)
        {
            var value = features.MfccMean is { } means && means.Length > index + 1
                ? means[index + 1]
                : double.NaN;
            vector[6 + index] = double.IsFinite(value) ? Math.Tanh(value / 8) : double.NaN;
        }

        for (var index = 0; index < TimbreDeviations; index++)
        {
            var value = features.MfccStd is { } deviations && deviations.Length > index + 1
                ? deviations[index + 1]
                : double.NaN;
            vector[18 + index] = double.IsFinite(value) ? Math.Tanh(value / 8) : double.NaN;
        }

        return vector;
    }

    /// <summary>
    /// Cosine over the dimensions both vectors have, clamped to 0..1 so a centred
    /// score can be added to the other (non-negative) signals. Dimensions marked
    /// <see cref="double.NaN"/> are skipped.
    /// </summary>
    public static double Cosine(double[] left, double[] right) =>
        CosineRange(left, right, 0, left.Length).Value;

    /// <summary>
    /// Content similarity as a blend of mood and timbre. Timbre carries more
    /// dimensions and a wider range, so a single cosine over the whole vector
    /// would let it swamp energy/valence; scoring the two blocks separately and
    /// weighting them 45/55 keeps both audible. When one block is missing (an old
    /// row without MFCC, or a track without mood values) the other decides, so the
    /// fallback is a plain cosine rather than a zero.
    /// </summary>
    public static double Similarity(double[] left, double[] right)
    {
        if (left.Length == 0 || left.Length != right.Length)
        {
            return 0;
        }

        var mood = CosineRange(left, right, 0, Math.Min(MoodDimensions, left.Length));
        var timbre = CosineRange(
            left,
            right,
            MoodDimensions,
            Math.Max(0, left.Length - MoodDimensions));

        var hasMood = mood.Dimensions >= 2;
        var hasTimbre = timbre.Dimensions >= 2;
        if (hasMood && hasTimbre)
        {
            return 0.45 * mood.Value + 0.55 * timbre.Value;
        }

        return hasTimbre ? timbre.Value : hasMood ? mood.Value : 0;
    }

    private static (double Value, int Dimensions) CosineRange(
        double[] left,
        double[] right,
        int start,
        int count)
    {
        if (left.Length == 0 || left.Length != right.Length || count <= 0)
        {
            return (0, 0);
        }

        var end = Math.Min(left.Length, start + count);
        double dot = 0, leftNorm = 0, rightNorm = 0;
        var dimensions = 0;
        for (var index = start; index < end; index++)
        {
            if (double.IsNaN(left[index]) || double.IsNaN(right[index]))
            {
                continue;
            }

            dot += left[index] * right[index];
            leftNorm += left[index] * left[index];
            rightNorm += right[index] * right[index];
            dimensions++;
        }

        // Two points are not a direction; fall back to "no similarity".
        if (dimensions < 2 || leftNorm <= 0 || rightNorm <= 0)
        {
            return (0, dimensions);
        }

        return (Math.Clamp(dot / Math.Sqrt(leftNorm * rightNorm), 0d, 1d), dimensions);
    }

    /// <summary>
    /// Per-dimension mean of the analysed library, ignoring missing values. Returns
    /// an empty array when nothing has been analysed.
    /// </summary>
    public static double[] Centroid(IEnumerable<double[]> vectors)
    {
        var sum = new double[Dimensions];
        var counts = new int[Dimensions];
        foreach (var vector in vectors)
        {
            if (vector.Length != Dimensions)
            {
                continue;
            }

            for (var index = 0; index < Dimensions; index++)
            {
                if (!double.IsNaN(vector[index]))
                {
                    sum[index] += vector[index];
                    counts[index]++;
                }
            }
        }

        if (counts.All(count => count == 0))
        {
            return [];
        }

        var centroid = new double[Dimensions];
        for (var index = 0; index < Dimensions; index++)
        {
            centroid[index] = counts[index] > 0 ? sum[index] / counts[index] : double.NaN;
        }

        return centroid;
    }

    /// <summary>
    /// Subtracts the library centroid so the cosine measures above/below-average
    /// agreement instead of the shared magnitude all positive vectors have.
    /// </summary>
    public static double[] Center(double[] vector, double[] centroid)
    {
        if (vector.Length == 0 || centroid.Length != vector.Length)
        {
            return vector;
        }

        var centered = new double[vector.Length];
        for (var index = 0; index < vector.Length; index++)
        {
            centered[index] = double.IsNaN(vector[index]) || double.IsNaN(centroid[index])
                ? double.NaN
                : vector[index] - centroid[index];
        }

        return centered;
    }

    private static double Clamp01(double value) =>
        Math.Clamp(double.IsFinite(value) ? value : 0d, 0d, 1d);
}
