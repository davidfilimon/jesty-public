namespace Jesty.Music.Api.Services;

/// <summary>
/// Warms the release cache once a day (configurable) and pushes the albums that
/// appeared since the last check. It runs off the request path, so the Home bell
/// never waits on Deezer and the Pi only makes a handful of calls per day.
/// </summary>
public sealed class ReleaseRefreshService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ReleaseRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Releases:Enabled", true))
        {
            return;
        }

        var hours = Math.Clamp(configuration.GetValue("Releases:RefreshHours", 24), 1, 168);
        var initialMinutes = Math.Clamp(
            configuration.GetValue("Releases:InitialDelayMinutes", 2), 0, 120);

        try
        {
            // Let the server finish starting before the first outbound call.
            if (initialMinutes > 0)
            {
                await Task.Delay(TimeSpan.FromMinutes(initialMinutes), stoppingToken);
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    await scope.ServiceProvider
                        .GetRequiredService<ReleaseNotificationService>()
                        .RefreshAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "The daily release check failed.");
                }

                await Task.Delay(TimeSpan.FromHours(hours), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }
}
