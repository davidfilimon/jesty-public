using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Microsoft.Extensions.Caching.Memory;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Looks up lyrics on LRCLIB (free, no API key). Tries the exact-match endpoint
/// first and falls back to a search, preferring synced lyrics close to the
/// track duration.
/// </summary>
public sealed class LyricsService(
    HttpClient httpClient,
    IMemoryCache cache,
    ILogger<LyricsService> logger)
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);
    private const double DurationToleranceSeconds = 5;

    public async Task<SongLyrics?> GetAsync(Song song, CancellationToken cancellationToken)
    {
        var cacheKey = string.Join(
            ':',
            "lyrics",
            song.Id,
            song.Title,
            song.Artist,
            song.Album,
            song.DurationSeconds);

        if (cache.TryGetValue(cacheKey, out SongLyrics? cached))
        {
            return cached;
        }

        SongLyrics? result;
        try
        {
            result = await FetchAsync(song, cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(
                exception,
                "Could not fetch lyrics for {Artist} - {Title}.",
                song.Artist,
                song.Title);
            return null;
        }

        cache.Set(cacheKey, result, CacheDuration);
        return result;
    }

    private async Task<SongLyrics?> FetchAsync(Song song, CancellationToken cancellationToken)
    {
        var trackName = song.Title?.Trim();
        var artistName = song.Artist?.Trim();
        if (string.IsNullOrWhiteSpace(trackName) || string.IsNullOrWhiteSpace(artistName))
        {
            return null;
        }

        // Imported titles often keep the artist prefix, quotes and featured
        // artists ("21 Savage - \"No Debate\" / \"Big Sean\""). Try the tagged
        // title first, then a cleaned one before giving up.
        var titles = TitleCandidates(trackName, artistName);
        foreach (var candidate in titles.Take(2))
        {
            var exact = await TryExactAsync(candidate, artistName, song, cancellationToken);
            if (exact is not null)
            {
                return exact;
            }
        }

        var searchTitle = titles[^1];
        var searchQuery =
            $"/api/search?track_name={Uri.EscapeDataString(searchTitle)}"
            + $"&artist_name={Uri.EscapeDataString(artistName)}";
        var candidates = await httpClient.GetFromJsonAsync<LrclibTrack[]>(searchQuery, cancellationToken);
        return ToLyrics(PickBest(candidates, song));
    }

    private async Task<SongLyrics?> TryExactAsync(
        string trackName,
        string artistName,
        Song song,
        CancellationToken cancellationToken)
    {
        var exactQuery = new List<string>
        {
            $"track_name={Uri.EscapeDataString(trackName)}",
            $"artist_name={Uri.EscapeDataString(artistName)}"
        };
        if (!string.IsNullOrWhiteSpace(song.Album))
        {
            exactQuery.Add($"album_name={Uri.EscapeDataString(song.Album.Trim())}");
        }

        if (song.DurationSeconds is int seconds and > 0)
        {
            exactQuery.Add($"duration={seconds}");
        }

        using var response = await httpClient.GetAsync(
            $"/api/get?{string.Join('&', exactQuery)}",
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            logger.LogInformation("LRCLIB rate limited a lyrics lookup for {Title}.", trackName);
            return null;
        }

        if (response.StatusCode != HttpStatusCode.OK)
        {
            return null;
        }

        var match = await response.Content.ReadFromJsonAsync<LrclibTrack>(cancellationToken);
        return ToLyrics(match);
    }

    /// <summary>
    /// The raw title and a cleaned version: artist prefix, quotes, medley slashes,
    /// featured artists and trailing bracketed qualifiers removed.
    /// </summary>
    public static IReadOnlyList<string> TitleCandidates(string? title, string? artist) =>
        SongTitle.Candidates(title, artist);

    private static LrclibTrack? PickBest(LrclibTrack[]? candidates, Song song)
    {
        if (candidates is null || candidates.Length == 0)
        {
            return null;
        }

        var useful = candidates
            .Where(candidate =>
                !string.IsNullOrWhiteSpace(candidate.SyncedLyrics)
                || !string.IsNullOrWhiteSpace(candidate.PlainLyrics)
                || candidate.Instrumental)
            .ToArray();
        if (useful.Length == 0)
        {
            return null;
        }

        static bool HasSynced(LrclibTrack candidate) =>
            !string.IsNullOrWhiteSpace(candidate.SyncedLyrics);

        double Distance(LrclibTrack candidate) =>
            song.DurationSeconds is int seconds && candidate.Duration is double duration
                ? Math.Abs(duration - seconds)
                : double.MaxValue;

        var syncedNearDuration = useful
            .Where(candidate => HasSynced(candidate) && Distance(candidate) <= DurationToleranceSeconds)
            .OrderBy(Distance)
            .FirstOrDefault();
        if (syncedNearDuration is not null)
        {
            return syncedNearDuration;
        }

        var syncedAny = useful
            .Where(HasSynced)
            .OrderBy(Distance)
            .FirstOrDefault();

        return syncedAny ?? useful.OrderBy(Distance).First();
    }

    private static SongLyrics? ToLyrics(LrclibTrack? track)
    {
        if (track is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(track.SyncedLyrics)
            && string.IsNullOrWhiteSpace(track.PlainLyrics)
            && !track.Instrumental)
        {
            return null;
        }

        return new SongLyrics(
            string.IsNullOrWhiteSpace(track.SyncedLyrics) ? null : track.SyncedLyrics,
            string.IsNullOrWhiteSpace(track.PlainLyrics) ? null : track.PlainLyrics,
            track.Instrumental,
            "LRCLIB");
    }

    private sealed class LrclibTrack
    {
        public double? Duration { get; init; }
        public bool Instrumental { get; init; }
        public string? PlainLyrics { get; init; }
        public string? SyncedLyrics { get; init; }
    }
}
