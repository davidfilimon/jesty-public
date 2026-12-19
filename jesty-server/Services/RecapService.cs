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
        var plays = database.PlayEvents
            .AsNoTracking()
            .Where(play => play.UserId == userId && play.PlayedAt >= start && play.PlayedAt < end);

        var monthly = new int[12];
        for (var month = 0; month < 12; month++)
        {
            var monthStart = start.AddMonths(month);
            var monthEnd = monthStart.AddMonths(1);
            monthly[month] = await plays.CountAsync(
                play => play.PlayedAt >= monthStart && play.PlayedAt < monthEnd,
                cancellationToken);
        }

        var totalPlays = monthly.Sum();
        var completedPlays = await plays.CountAsync(
            play => play.Completed == true,
            cancellationToken);
        var totalListening = await plays.SumAsync(
            play => play.ListenedSeconds == null
                ? (play.Completed == true ? (play.DurationSeconds ?? 0) : 0)
                : (play.ListenedSeconds > 0 ? play.ListenedSeconds.Value : 0),
            cancellationToken);
        var uniqueSongs = await plays
            .Select(play => play.SongId)
            .Distinct()
            .CountAsync(cancellationToken);
        var uniqueArtists = await plays
            .Select(play => play.Song.Artist)
            .Where(artist => artist != null && artist.Trim() != "")
            .Select(artist => artist!.Trim().ToLower())
            .Distinct()
            .CountAsync(cancellationToken);

        var topSongRows = await plays
            .GroupBy(play => play.SongId)
            .Select(group => new
            {
                SongId = group.Key,
                PlayCount = group.Count(),
                ListeningSeconds = group.Sum(play => play.ListenedSeconds == null
                    ? (play.Completed == true ? (play.DurationSeconds ?? 0) : 0)
                    : (play.ListenedSeconds > 0 ? play.ListenedSeconds.Value : 0))
            })
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListeningSeconds)
            .Take(5)
            .ToArrayAsync(cancellationToken);
        var topSongIds = topSongRows.Select(item => item.SongId).ToArray();
        var topSongMap = await database.Songs
            .AsNoTracking()
            .Where(song => topSongIds.Contains(song.Id))
            .ToDictionaryAsync(song => song.Id, cancellationToken);
        var topSongs = topSongRows
            .Where(item => topSongMap.ContainsKey(item.SongId))
            .Select(item => new RecapSong(
                topSongMap[item.SongId],
                item.PlayCount,
                item.ListeningSeconds))
            .ToArray();

        var topArtists = await plays
            .Where(play => play.Song.Artist != null && play.Song.Artist.Trim() != "")
            .GroupBy(play => play.Song.Artist!.Trim().ToLower())
            .Select(group => new
            {
                Name = group.Max(play => play.Song.Artist!.Trim()) ?? string.Empty,
                PlayCount = group.Count(),
                ListeningSeconds = group.Sum(play => play.ListenedSeconds == null
                    ? (play.Completed == true ? (play.DurationSeconds ?? 0) : 0)
                    : (play.ListenedSeconds > 0 ? play.ListenedSeconds.Value : 0))
            })
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListeningSeconds)
            .Take(5)
            .Select(item => new RecapArtist(item.Name, item.PlayCount, item.ListeningSeconds))
            .ToArrayAsync(cancellationToken);

        var topGenres = await plays
            .Where(play => play.Song.Genre != null && play.Song.Genre.Trim() != "")
            .GroupBy(play => play.Song.Genre!.Trim().ToLower())
            .Select(group => new
            {
                Name = group.Max(play => play.Song.Genre!.Trim()) ?? string.Empty,
                PlayCount = group.Count()
            })
            .OrderByDescending(item => item.PlayCount)
            .Take(5)
            .Select(item => new RecapGenre(item.Name, item.PlayCount))
            .ToArrayAsync(cancellationToken);

        return new YearRecap(
            year,
            totalPlays,
            completedPlays,
            totalListening,
            uniqueSongs,
            uniqueArtists,
            monthly,
            topSongs,
            topArtists,
            topGenres);
    }
}
