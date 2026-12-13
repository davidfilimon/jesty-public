using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Removes the playlists a synced server offered but whose offer stopped being
/// refreshed.
///
/// Every sync stamps <c>SyncedAt</c> on the playlists it still sees, so an offer
/// expires only when the peer removed it or the sync stopped running for the
/// whole retention window. Playlists someone added or dismissed are kept: their
/// rows are what remember "already added" and "not for me", and deleting them
/// would make the bell ask again after the next sync.
/// </summary>
public sealed class SharedPlaylistCleanupService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<SharedPlaylistCleanupService> logger) : BackgroundService
{
    public const int DefaultRetentionDays = 7;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = configuration.GetValue("Sync:SharedPlaylistRetentionDays", DefaultRetentionDays);
        if (retentionDays <= 0)
        {
            // 0 turns the expiry off; the offers stay until a sync removes them.
            return;
        }

        var hours = Math.Clamp(configuration.GetValue("Sync:CleanupIntervalHours", 6), 1, 168);
        var initialMinutes = Math.Clamp(
            configuration.GetValue("Sync:CleanupInitialDelayMinutes", 1),
            0,
            60);

        try
        {
            // Let the server finish starting before touching the database.
            if (initialMinutes > 0)
            {
                await Task.Delay(TimeSpan.FromMinutes(initialMinutes), stoppingToken);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    await CleanupAsync(
                        scope.ServiceProvider.GetRequiredService<MusicDbContext>(),
                        retentionDays,
                        stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Cleaning up shared playlists failed.");
                }

                await Task.Delay(TimeSpan.FromHours(hours), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    /// <summary>Deletes the offers that nobody touched and nobody refreshed.</summary>
    public async Task<int> CleanupAsync(
        MusicDbContext database,
        int retentionDays,
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-retentionDays);
        var stale = await database.SharedPlaylists
            .Where(playlist => playlist.SyncedAt < cutoff
                && !database.SharedPlaylistImports.Any(item => item.SharedPlaylistId == playlist.Id)
                && !database.SharedPlaylistDismissals.Any(item => item.SharedPlaylistId == playlist.Id))
            .ToListAsync(cancellationToken);
        if (stale.Count == 0)
        {
            return 0;
        }

        database.SharedPlaylists.RemoveRange(stale);
        await database.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "Removed {Count} shared playlists that were not refreshed for {Days} days.",
            stale.Count,
            retentionDays);
        return stale.Count;
    }
}
