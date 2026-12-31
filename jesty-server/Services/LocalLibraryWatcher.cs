using Jesty.Music.Api.Contracts;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Watches the local music folder for every listener, not only when an admin has
/// the app open. Each interval runs the cheap path-presence scan; when files
/// were added or changed it starts the same follow-up jobs an upload triggers
/// (audio analysis and metadata/genre/popularity lookup), so clients can pick
/// the new tracks up from <c>/api/library/meta</c>.
/// </summary>
public sealed class LocalLibraryWatcher(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<LocalLibraryWatcher> logger,
    AudioAnalysisService? analysis = null,
    GenreLookupService? genres = null) : BackgroundService
{
    public const int DefaultIntervalSeconds = 90;
    private const int MinimumIntervalSeconds = 15;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configuredSeconds = configuration.GetValue("Library:ScanIntervalSeconds", DefaultIntervalSeconds);
        var interval = TimeSpan.FromSeconds(
            Math.Clamp(configuredSeconds, MinimumIntervalSeconds, 3600));
        var initialDelay = TimeSpan.FromSeconds(Math.Min(interval.TotalSeconds, 5));

        try
        {
            // Let the web host finish starting before touching the music folder.
            await Task.Delay(initialDelay, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ScanOnceAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "The background library scan failed.");
                }

                await Task.Delay(interval, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    internal async Task ScanOnceAsync(CancellationToken cancellationToken)
    {
        ScanResult result;
        await LibrarySync.Gate.WaitAsync(cancellationToken);
        try
        {
            using var scope = scopeFactory.CreateScope();
            var scanner = scope.ServiceProvider.GetRequiredService<LocalMusicScanner>();
            if (!scanner.HasMusicRoot())
            {
                // A missing or unmounted folder must stay quiet and must not be
                // treated as an empty library that removes every indexed song.
                return;
            }

            result = await scanner.ScanIfCountChangedAsync(cancellationToken);
        }
        finally
        {
            LibrarySync.Gate.Release();
        }

        if (result.AddedCount <= 0 && result.UpdatedCount <= 0)
        {
            return;
        }

        logger.LogInformation(
            "Background scan found changes: {Added} added, {Updated} updated, {Removed} removed.",
            result.AddedCount,
            result.UpdatedCount,
            result.RemovedCount);

        // Same follow-up as the upload path: features for recommendations and
        // the Deezer genre/cover/popularity lookup. Both queue a second run if
        // one is already in progress.
        LibraryScanFollowUp.Request(result, analysis, genres);
    }
}
