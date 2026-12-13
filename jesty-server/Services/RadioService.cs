using System.Text.Json;
using System.Text.Json.Serialization;
using Jesty.Music.Api.Contracts;
using Microsoft.Extensions.Caching.Memory;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Searches the free Radio Browser directory (no API key). Nothing is stored:
/// the server proxies the search and the client plays the station's own stream,
/// so no audio is relayed through the Pi.
/// </summary>
public sealed class RadioService(HttpClient httpClient, IMemoryCache cache)
{
    private const int MaxLimit = 60;
    private const string CountryCacheKey = "radio:countries";
    private static readonly TimeSpan CountryCacheDuration = TimeSpan.FromHours(12);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<RadioStation>> SearchAsync(
        string? query,
        string? countryCode,
        string? tag,
        int limit,
        CancellationToken cancellationToken)
    {
        var parameters = new List<string>
        {
            "hidebroken=true",
            "order=clickcount",
            "reverse=true",
            $"limit={Math.Clamp(limit, 1, MaxLimit)}"
        };
        if (!string.IsNullOrWhiteSpace(query))
        {
            parameters.Add($"name={Uri.EscapeDataString(query.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(countryCode))
        {
            parameters.Add($"countrycode={Uri.EscapeDataString(countryCode.Trim().ToUpperInvariant())}");
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            parameters.Add($"tag={Uri.EscapeDataString(tag.Trim().ToLowerInvariant())}");
        }

        var json = await httpClient.GetStringAsync(
            $"/json/stations/search?{string.Join('&', parameters)}",
            cancellationToken);
        return ParseStations(json, limit);
    }

    public async Task<IReadOnlyList<RadioCountry>> GetCountriesAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CountryCacheKey, out IReadOnlyList<RadioCountry>? cached) && cached is not null)
        {
            return cached;
        }

        var json = await httpClient.GetStringAsync(
            "/json/countries?hidebroken=true&order=stationcount&reverse=true",
            cancellationToken);
        var countries = ParseCountries(json);
        cache.Set(CountryCacheKey, countries, CountryCacheDuration);
        return countries;
    }

    /// <summary>
    /// Keeps only playable stations (an absolute HTTP(S) stream URL) and drops the
    /// duplicates Radio Browser sometimes lists for mirrors of the same station.
    /// </summary>
    public static IReadOnlyList<RadioStation> ParseStations(string json, int limit)
    {
        RadioBrowserStation[]? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<RadioBrowserStation[]>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return [];
        }

        if (parsed is null || parsed.Length == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stations = new List<RadioStation>();
        foreach (var station in parsed)
        {
            if (string.IsNullOrWhiteSpace(station.Name)
                || string.IsNullOrWhiteSpace(station.UrlResolved)
                || !IsHttpUrl(station.UrlResolved)
                || !seen.Add(station.UrlResolved))
            {
                continue;
            }

            stations.Add(new RadioStation(
                string.IsNullOrWhiteSpace(station.StationUuid) ? station.UrlResolved : station.StationUuid,
                station.Name.Trim(),
                station.UrlResolved,
                IsHttpUrl(station.Favicon) ? station.Favicon : null,
                NullIfBlank(station.Tags),
                NullIfBlank(station.Country),
                NullIfBlank(station.CountryCode)?.ToUpperInvariant(),
                NullIfBlank(station.Language),
                Math.Max(station.Bitrate ?? 0, 0),
                NullIfBlank(station.Codec),
                IsHls(station.Hls)));

            if (stations.Count >= Math.Clamp(limit, 1, MaxLimit))
            {
                break;
            }
        }

        return stations;
    }

    public static IReadOnlyList<RadioCountry> ParseCountries(string json)
    {
        RadioBrowserCountry[]? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<RadioBrowserCountry[]>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return [];
        }

        if (parsed is null)
        {
            return [];
        }

        return parsed
            .Where(country => !string.IsNullOrWhiteSpace(country.Code) && !string.IsNullOrWhiteSpace(country.Name))
            .OrderByDescending(country => country.StationCount)
            .Take(120)
            .Select(country => new RadioCountry(
                country.Code!.Trim().ToUpperInvariant(),
                country.Name!.Trim(),
                Math.Max(country.StationCount, 0)))
            .ToArray();
    }

    private static bool IsHls(JsonElement? value) => value switch
    {
        null => false,
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.Number } number => number.TryGetInt32(out var flag) && flag > 0,
        { ValueKind: JsonValueKind.String } text =>
            bool.TryParse(text.GetString(), out var enabled) && enabled
            || (int.TryParse(text.GetString(), out var flag) && flag > 0),
        _ => false
    };

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed class RadioBrowserStation
    {
        [JsonPropertyName("stationuuid")] public string? StationUuid { get; init; }
        [JsonPropertyName("name")] public string? Name { get; init; }
        [JsonPropertyName("url_resolved")] public string? UrlResolved { get; init; }
        [JsonPropertyName("favicon")] public string? Favicon { get; init; }
        [JsonPropertyName("tags")] public string? Tags { get; init; }
        [JsonPropertyName("country")] public string? Country { get; init; }
        [JsonPropertyName("countrycode")] public string? CountryCode { get; init; }
        [JsonPropertyName("language")] public string? Language { get; init; }
        [JsonPropertyName("bitrate")] public int? Bitrate { get; init; }
        [JsonPropertyName("codec")] public string? Codec { get; init; }
        // Radio Browser sends 0/1 here, but older mirrors have used booleans.
        [JsonPropertyName("hls")] public JsonElement? Hls { get; init; }
    }

    private sealed class RadioBrowserCountry
    {
        [JsonPropertyName("name")] public string? Name { get; init; }
        [JsonPropertyName("iso_3166_1")] public string? Code { get; init; }
        [JsonPropertyName("stationcount")] public int StationCount { get; init; }
    }
}
