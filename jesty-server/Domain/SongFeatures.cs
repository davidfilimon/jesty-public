namespace Jesty.Music.Api.Domain;

/// <summary>
/// Audio features computed from the file itself, so mood and energy work for any
/// track regardless of genre tags. Values are normalised to 0..1 where possible.
/// </summary>
public sealed class SongFeatures
{
    public Guid SongId { get; set; }
    public Song Song { get; set; } = null!;
    public double? Bpm { get; set; }
    public double Energy { get; set; }
    public double Valence { get; set; }
    public double Danceability { get; set; }
    public double Brightness { get; set; }
    public double Acousticness { get; set; }
    // 13 MFCC means and 13 deviations: the timbre, which the six scalars miss.
    // Null on rows analysed before the analyser extracted them.
    public double[]? MfccMean { get; set; }
    public double[]? MfccStd { get; set; }
    // EBU R128-style integrated loudness in LUFS and the sample peak (0..1+).
    // Null on rows analysed before the analyser measured them.
    public double? IntegratedLoudness { get; set; }
    public double? Peak { get; set; }
    public DateTimeOffset AnalyzedAt { get; set; }
    public string AnalyzerVersion { get; set; } = string.Empty;
}
