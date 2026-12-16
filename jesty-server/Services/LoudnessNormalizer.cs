namespace Jesty.Music.Api.Services;

/// <summary>
/// Turns analysed loudness into a volume gain so quiet and loud masters play at
/// a similar level. The target follows the streaming convention of -14 LUFS;
/// boosts are capped and limited by the measured peak so the stream never clips.
/// </summary>
public static class LoudnessNormalizer
{
    public const double TargetLoudness = -14.0;
    public const double MaxBoostDb = 12.0;
    public const double MaxCutDb = -12.0;
    // Leave a little headroom below full scale for the player's own processing.
    private const double PeakCeiling = 0.98;

    /// <summary>The gain in dB to apply, or null when loudness has not been analysed.</summary>
    public static double? GainDb(double? integratedLoudness, double? peak)
    {
        if (integratedLoudness is not { } loudness
            || !double.IsFinite(loudness)
            || loudness <= -70.0
            || loudness > 0.0)
        {
            return null;
        }

        var gain = Math.Clamp(TargetLoudness - loudness, MaxCutDb, MaxBoostDb);
        if (peak is { } measuredPeak && double.IsFinite(measuredPeak) && measuredPeak > 0)
        {
            var peakLimit = 20.0 * Math.Log10(PeakCeiling / measuredPeak);
            gain = Math.Min(gain, peakLimit);
            gain = Math.Max(gain, MaxCutDb);
        }

        return Math.Round(gain, 2);
    }

    /// <summary>Linear volume (0..1-ish) for a gain in dB, safe for HTMLAudio/AVPlayer.</summary>
    public static double Volume(double? gainDb)
    {
        if (gainDb is not { } gain || !double.IsFinite(gain))
        {
            return 1.0;
        }

        return Math.Clamp(Math.Pow(10.0, gain / 20.0), 0.0, 1.0);
    }
}
