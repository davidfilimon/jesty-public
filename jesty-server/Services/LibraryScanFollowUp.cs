using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Starts the work that follows a scan which indexed new or changed files:
/// audio features for recommendations and the Deezer genre/cover/popularity
/// lookup. Shared by uploads, the admin scan endpoint, server sync and the
/// background watcher so every entry point behaves the same.
/// </summary>
public static class LibraryScanFollowUp
{
    public static void Request(
        ScanResult result,
        AudioAnalysisService? analysis,
        GenreLookupService? genres)
    {
        if (result.AddedCount <= 0 && result.UpdatedCount <= 0)
        {
            return;
        }

        analysis?.RequestRun();
        genres?.RequestRun();
    }
}
