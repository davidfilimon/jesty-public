using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jesty.Music.Api.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace Jesty.Music.Api.Services;

/// <summary>
/// The artist page's Deezer half: a photo and the full discography, so a library
/// with a handful of tracks still shows what else the act released.
///
/// Deezer needs no key. The result is cached per artist for half a day and a name
/// it cannot resolve is not asked again for a while, so opening the page a few
/// times costs almost nothing on a Raspberry Pi.
/// </summary>
public sealed class ArtistService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IMemoryCache cache,
    ILogger<ArtistService> logger)
{
    private const string HttpClientName = "deezer";
    private static readonly TimeSpan ProfileCache = TimeSpan.FromHours(12);
    private static readonly TimeSpan FailureCache = TimeSpan.FromMinutes(30);
    private static readonly string[] WantedRecordTypes = ["album", "ep", "single"];

    public async Task<ArtistProfile?> GetAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        var artist = name?.Trim();
        if (string.IsNullOrWhiteSpace(artist) || artist.Length > 300)
        {
            return null;
        }

        var key = CacheKey(artist);
        if (cache.TryGetValue<ArtistProfile?>(key, out var cached))
        {
            return cached;
        }

        var delay = RequestDelay();
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var found = await FindArtistAsync(client, artist, delay, cancellationToken);
            if (found is null)
            {
                cache.Set(key, (ArtistProfile?)null, FailureCache);
                cache.Set(PictureCacheKey(artist), (string?)null, FailureCache);
                return null;
            }

            await DelayAsync(delay, cancellationToken);
            var details = await client.GetFromJsonAsync<DeezerArtist>(
                $"/artist/{found.Id}",
                cancellationToken);

            await DelayAsync(delay, cancellationToken);
            var albums = await client.GetFromJsonAsync<DeezerArtistAlbums>(
                $"/artist/{found.Id}/albums?limit=100",
                cancellationToken);

            var picture = details?.PictureXl ?? details?.PictureBig
                ?? found.PictureXl ?? found.PictureBig;
            var profile = new ArtistProfile(
                details?.Name?.Trim() ?? found.Name?.Trim() ?? artist,
                picture,
                details?.Link ?? found.Link,
                details?.NbFan ?? found.NbFan,
                MapAlbums(albums?.Data));
            cache.Set(key, profile, ProfileCache);
            cache.Set(PictureCacheKey(artist), picture, ProfileCache);
            return profile;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogInformation(exception, "Could not look up the artist {Artist}.", artist);
            cache.Set(key, (ArtistProfile?)null, FailureCache);
            cache.Set(PictureCacheKey(artist), (string?)null, FailureCache);
            return null;
        }
    }

    /// <summary>
    /// The artist photo only when it is already cached: the search endpoint uses
    /// this so typing never waits on Deezer.
    /// </summary>
    public string? TryGetCachedPicture(string name)
    {
        var artist = name?.Trim();
        if (string.IsNullOrWhiteSpace(artist) || artist.Length > 300)
        {
            return null;
        }

        var profileKey = CacheKey(artist);
        if (cache.TryGetValue<ArtistProfile?>(profileKey, out var cachedProfile))
        {
            return cachedProfile?.PictureUrl;
        }

        var pictureKey = PictureCacheKey(artist);
        if (cache.TryGetValue<string?>(pictureKey, out var cachedPicture))
        {
            return cachedPicture;
        }

        return null;
    }

    /// <summary>
    /// Just the artist photo for search suggestions. The full profile would also
    /// fetch every release, which is unnecessary to render a row of results.
    /// </summary>
    public async Task<string?> GetPictureAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        var artist = name?.Trim();
        if (string.IsNullOrWhiteSpace(artist) || artist.Length > 300)
        {
            return null;
        }

        var profileKey = CacheKey(artist);
        if (cache.TryGetValue<ArtistProfile?>(profileKey, out var cachedProfile))
        {
            return cachedProfile?.PictureUrl;
        }

        var pictureKey = PictureCacheKey(artist);
        if (cache.TryGetValue<string?>(pictureKey, out var cachedPicture))
        {
            return cachedPicture;
        }

        var delay = RequestDelay();
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var found = await FindArtistAsync(client, artist, delay, cancellationToken);
            var picture = found?.PictureXl ?? found?.PictureBig;
            if (found is not null && string.IsNullOrWhiteSpace(picture))
            {
                await DelayAsync(delay, cancellationToken);
                var details = await client.GetFromJsonAsync<DeezerArtist>(
                    $"/artist/{found.Id}",
                    cancellationToken);
                picture = details?.PictureXl ?? details?.PictureBig;
            }

            cache.Set(pictureKey, picture, string.IsNullOrWhiteSpace(picture) ? FailureCache : ProfileCache);
            return picture;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A caller timeout (for example the quick search-photo budget) is
            // not a missing artist: leave the cache untouched so the next lookup
            // can still resolve and cache the real picture.
            throw;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogInformation(exception, "Could not look up the photo for {Artist}.", artist);
            cache.Set(pictureKey, (string?)null, FailureCache);
            return null;
        }
    }

    private TimeSpan RequestDelay() => TimeSpan.FromMilliseconds(Math.Clamp(
        configuration.GetValue("Artists:RequestDelayMilliseconds", 120),
        0,
        5_000));

    private static async Task<DeezerArtist?> FindArtistAsync(
        HttpClient client,
        string artist,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        await DelayAsync(delay, cancellationToken);
        var search = await client.GetFromJsonAsync<DeezerArtistSearch>(
            $"/search/artist?q={Uri.EscapeDataString(artist)}&limit=5",
            cancellationToken);
        var candidates = search?.Data ?? [];
        return candidates.FirstOrDefault(candidate => NameMatches(candidate.Name, artist))
            ?? candidates.FirstOrDefault(candidate =>
                Normalize(candidate.Name).Contains(Normalize(artist), StringComparison.Ordinal));
    }

    private static IReadOnlyList<ArtistAlbum> MapAlbums(IEnumerable<DeezerRelease>? releases)
    {
        var albums = new List<ArtistAlbum>();
        var indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var release in releases ?? [])
        {
            var title = release.Title?.Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var recordType = (release.RecordType ?? "album").Trim().ToLowerInvariant();
            if (!WantedRecordTypes.Contains(recordType, StringComparer.Ordinal))
            {
                continue;
            }

            // Deezer often lists the same release twice (a pre-release and the
            // final date, or explicit and clean); one tile is enough. The date
            // must not be part of the key, or the pair shows up twice.
            var key = $"{Normalize(title)}|{recordType}";
            var album = new ArtistAlbum(
                title,
                release.CoverBig ?? release.CoverMedium,
                ParseReleaseDate(release.ReleaseDate),
                recordType,
                release.Link);
            if (indexByKey.TryGetValue(key, out var index))
            {
                var existing = albums[index];
                if (existing.ReleaseDate is null
                    || (album.ReleaseDate is not null && album.ReleaseDate < existing.ReleaseDate))
                {
                    albums[index] = album;
                }

                continue;
            }

            indexByKey[key] = albums.Count;
            albums.Add(album);
        }

        return albums
            .OrderByDescending(album => album.ReleaseDate ?? DateOnly.MinValue)
            .Take(100)
            .ToList();
    }

    private static string CacheKey(string artist) =>
        $"artist:profile:{Normalize(artist)}";

    private static string PictureCacheKey(string artist) =>
        $"artist:picture:{Normalize(artist)}";

    private static string Normalize(string? value)
    {
        var words = (value ?? string.Empty)
            .ToLowerInvariant()
            .Replace('&', ' ')
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => new string(word.Where(char.IsLetterOrDigit).ToArray()))
            .Where(word => word.Length > 0);
        return string.Join(' ', words);
    }

    private static bool NameMatches(string? candidate, string wanted)
    {
        var left = Normalize(candidate);
        var right = Normalize(wanted);
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        if (left == right)
        {
            return true;
        }

        // "The Beatles" and "Beatles" are the same act.
        static string TrimArticle(string name) =>
            name.StartsWith("the ", StringComparison.Ordinal) ? name[4..] : name;
        return TrimArticle(left) == TrimArticle(right);
    }

    private static DateOnly? ParseReleaseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateOnly.TryParseExact(
            raw.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            && date.Year > 1
            ? date
            : null;
    }

    private static Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        delay > TimeSpan.Zero ? Task.Delay(delay, cancellationToken) : Task.CompletedTask;

    private sealed class DeezerArtistSearch
    {
        public DeezerArtist[]? Data { get; init; }
    }

    private sealed class DeezerArtist
    {
        public long Id { get; init; }
        public string? Name { get; init; }
        public string? Link { get; init; }

        [JsonPropertyName("nb_fan")]
        public int? NbFan { get; init; }

        [JsonPropertyName("picture_xl")]
        public string? PictureXl { get; init; }

        [JsonPropertyName("picture_big")]
        public string? PictureBig { get; init; }
    }

    private sealed class DeezerArtistAlbums
    {
        public DeezerRelease[]? Data { get; init; }
    }

    private sealed class DeezerRelease
    {
        public string? Title { get; init; }

        [JsonPropertyName("release_date")]
        public string? ReleaseDate { get; init; }

        [JsonPropertyName("record_type")]
        public string? RecordType { get; init; }

        [JsonPropertyName("cover_big")]
        public string? CoverBig { get; init; }

        [JsonPropertyName("cover_medium")]
        public string? CoverMedium { get; init; }

        public string? Link { get; init; }
    }
}
