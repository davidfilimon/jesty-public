using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>Aggregates the listening log of one account into a year-in-review.</summary>
public sealed class RecapService(MusicDbContext database)
{
    public async Task<YearRecap> GetAsync(
        Guid userId,
        int year,
        CancellationToken cancellationToken = default)
    {
        var start = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var end = start.AddYears(1);
        var plays = await database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.PlayedAt >= start && play.PlayedAt < end)
            .Include(play => play.Song)
            .ToListAsync(cancellationToken);

        var monthly = new int[12];
        foreach (var play in plays)
        {
            monthly[play.PlayedAt.UtcDateTime.Month - 1]++;
        }

        var totalListening = plays.Sum(playedSeconds);
        var topSongs = plays
            .GroupBy(play => play.SongId)
            .Select(group => new
            {
                Song = group.First().Song,
                PlayCount = group.Count(),
                ListeningSeconds = group.Sum(playedSeconds)
            })
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListeningSeconds)
            .ThenBy(item => item.Song.Title, StringComparer.OrdinalIgnoreCase)
            .Take(5)
            .Select(item => new RecapSong(item.Song, item.PlayCount, item.ListeningSeconds))
            .ToArray();

        var topArtists = plays
            .Where(play => !string.IsNullOrWhiteSpace(play.Song.Artist))
            .GroupBy(play => play.Song.Artist!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Name = group.First().Song.Artist!.Trim(),
                PlayCount = group.Count(),
                ListeningSeconds = group.Sum(playedSeconds)
            })
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListeningSeconds)
            .Take(5)
            .Select(item => new RecapArtist(item.Name, item.PlayCount, item.ListeningSeconds))
            .ToArray();

        var topGenres = plays
            .Where(play => !string.IsNullOrWhiteSpace(play.Song.Genre))
            .GroupBy(play => play.Song.Genre!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new { Name = group.First().Song.Genre!.Trim(), PlayCount = group.Count() })
            .OrderByDescending(item => item.PlayCount)
            .Take(5)
            .Select(item => new RecapGenre(item.Name, item.PlayCount))
            .ToArray();

        var uniqueArtists = plays
            .Select(play => play.Song.Artist?.Trim())
            .Where(artist => !string.IsNullOrWhiteSpace(artist))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        return new YearRecap(
            year,
            plays.Count,
            plays.Count(play => play.Completed == true),
            totalListening,
            plays.Select(play => play.SongId).Distinct().Count(),
            uniqueArtists,
            monthly,
            topSongs,
            topArtists,
            topGenres);
    }

    private static int playedSeconds(Domain.PlayEvent play)
    {
        if (play.ListenedSeconds is { } listened)
        {
            return Math.Max(0, listened);
        }

        return play.Completed == true ? Math.Max(0, play.DurationSeconds ?? 0) : 0;
    }
}
