namespace Jesty.Music.Api.Contracts;

/// <summary>One analysed track, keyed by its absolute file path.</summary>
public sealed record AudioFeaturePoint(
    string FilePath,
    double? Bpm,
    double Energy,
    double Valence,
    double Danceability,
    double Brightness,
    double Acousticness,
    // The timbre snapshot: 13 MFCC means and deviations. Older analysers omit them.
    double[]? MfccMean = null,
    double[]? MfccStd = null);

public sealed record AudioFeatureImport(IReadOnlyList<AudioFeaturePoint> Songs);

public sealed record AudioAnalysisStatus(
    bool Running,
    int Processed,
    int Total,
    int Analyzed,
    string? Message,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt);
