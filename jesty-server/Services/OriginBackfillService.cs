using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Fills the artist country for songs that were indexed before origin metadata
/// existed, without asking the listener to run the full metadata job. The work
/// runs once in the background after startup, respects Wikidata's rate limit
/// through <see cref="ArtistOriginLookupService"/>, and only touches songs with
/// no country yet.
/// </summary>
public sealed class OriginBackfillService(
    IServiceScopeFactory scopeFactory,
    ArtistOriginLookupService origins,
    IConfiguration configuration,
    ILogger<OriginBackfillService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Origins:BackfillOnStartup", true))
        {
            return;
        }

        var delaySeconds = Math.Clamp(
            configuration.GetValue("Origins:BackfillDelaySeconds", 3),
            0,
            300);
        try
        {
            if (delaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await RunAsync(stoppingToken);
    }

    /// <summary>Resolves missing countries by artist and returns how many songs were filled.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<MusicDbContext>();
            var songs = await database.Songs
                .Where(song => string.IsNullOrEmpty(song.Country)
                    && song.Artist != null
                    && song.Artist != "")
                .ToListAsync(cancellationToken);

            var groups = songs
                .GroupBy(
                    song => SongTitle.CleanArtist(song.Artist).Trim().ToLowerInvariant(),
                    StringComparer.Ordinal)
                .Where(group => group.Key.Length > 0)
                .ToList();

            var tagged = 0;
            var unsaved = 0;
            foreach (var group in groups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var songsInGroup = group.ToList();
                var known = songsInGroup
                    .Select(song => OriginFamilies.NormalizeCountry(song.Country)
                        ?? OriginFamilies.CountryForGenre(song.Genre))
                    .FirstOrDefault(country => country is not null);
                var artist = SongTitle.CleanArtist(songsInGroup[0].Artist);
                var country = known ?? await origins.LookupCountryAsync(artist, cancellationToken);
                if (country is null)
                {
                    continue;
                }

                foreach (var song in songsInGroup.Where(song => string.IsNullOrWhiteSpace(song.Country)))
                {
                    song.Country = country;
                    song.MetadataUpdatedAt = DateTimeOffset.UtcNow;
                    tagged++;
                    unsaved++;
                }

                if (unsaved >= 10)
                {
                    await database.SaveChangesAsync(cancellationToken);
                    unsaved = 0;
                }
            }

            if (unsaved > 0)
            {
                await database.SaveChangesAsync(cancellationToken);
            }

            if (tagged > 0)
            {
                logger.LogInformation("Backfilled the origin of {Count} song(s).", tagged);
            }

            return tagged;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Origin backfill failed.");
            return 0;
        }
    }
}
