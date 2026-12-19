using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Resolves the country an artist comes from using Wikidata's public search.
/// Deezer's catalogue does not expose an artist's country, so the metadata job
/// asks Wikidata once per artist and stores the ISO code on every song by that
/// artist. A Romanian seed can then keep the station Romanian even when the
/// files carry only an English genre tag such as "Pop" or "Dance".
/// </summary>
public sealed class ArtistOriginLookupService(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<ArtistOriginLookupService> logger)
{
    private const string HttpClientName = "wikidata";
    private static readonly TimeSpan NegativeCacheDuration = TimeSpan.FromDays(7);

    private static readonly Regex FeaturedArtistSeparator = new(
        @"\s+(?:feat\.?|ft\.?|featuring|with)\s+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CreditSeparator = new(
        @"\s*(?:,|&|/|;|\bx\b)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> MusicWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "singer", "rapper", "musician", "band", "dj", "producer", "songwriter",
        "composer", "vocalist", "drummer", "guitarist", "pianist", "music",
        "musical", "recording artist", "record producer", "music project",
        "music group", "duo", "trio", "ensemble", "orchestra", "conductor",
        "entertainer", "performer"
    };

    // Nationality adjectives Wikidata uses in its one-line descriptions. The
    // first matching word picks the country; regional identities map to their
    // sovereign state so a Scottish artist and an English one share GB.
    private static readonly (string Country, string[] Adjectives)[] Nationalities =
    [
        ("RO", ["romanian"]),
        ("MD", ["moldovan", "moldavian"]),
        ("US", ["american"]),
        ("GB", ["british", "english", "scottish", "welsh", "northern irish"]),
        ("CA", ["canadian"]),
        ("AU", ["australian"]),
        ("NZ", ["new zealander", "new zealand"]),
        ("IE", ["irish"]),
        ("FR", ["french"]),
        ("DE", ["german"]),
        ("AT", ["austrian"]),
        ("CH", ["swiss"]),
        ("IT", ["italian"]),
        ("ES", ["spanish"]),
        ("PT", ["portuguese"]),
        ("NL", ["dutch"]),
        ("BE", ["belgian"]),
        ("SE", ["swedish"]),
        ("NO", ["norwegian"]),
        ("DK", ["danish"]),
        ("FI", ["finnish"]),
        ("IS", ["icelandic"]),
        ("PL", ["polish"]),
        ("CZ", ["czech"]),
        ("SK", ["slovak"]),
        ("HU", ["hungarian"]),
        ("GR", ["greek"]),
        ("TR", ["turkish"]),
        ("RU", ["russian"]),
        ("UA", ["ukrainian"]),
        ("RS", ["serbian"]),
        ("HR", ["croatian"]),
        ("SI", ["slovenian"]),
        ("BG", ["bulgarian"]),
        ("BR", ["brazilian"]),
        ("MX", ["mexican"]),
        ("AR", ["argentine", "argentinian"]),
        ("CL", ["chilean"]),
        ("CO", ["colombian"]),
        ("PE", ["peruvian"]),
        ("VE", ["venezuelan"]),
        ("CU", ["cuban"]),
        ("PR", ["puerto rican"]),
        ("DO", ["dominican"]),
        ("JM", ["jamaican"]),
        ("NG", ["nigerian"]),
        ("GH", ["ghanaian"]),
        ("ZA", ["south african"]),
        ("KE", ["kenyan"]),
        ("ET", ["ethiopian"]),
        ("EG", ["egyptian"]),
        ("MA", ["moroccan"]),
        ("DZ", ["algerian"]),
        ("TN", ["tunisian"]),
        ("IL", ["israeli"]),
        ("LB", ["lebanese"]),
        ("SA", ["saudi"]),
        ("AE", ["emirati"]),
        ("IR", ["iranian"]),
        ("PK", ["pakistani"]),
        ("IN", ["indian"]),
        ("BD", ["bangladeshi"]),
        ("LK", ["sri lankan"]),
        ("NP", ["nepalese"]),
        ("CN", ["chinese"]),
        ("TW", ["taiwanese"]),
        ("JP", ["japanese"]),
        ("KR", ["south korean", "korean"]),
        ("TH", ["thai"]),
        ("VN", ["vietnamese"]),
        ("ID", ["indonesian"]),
        ("PH", ["filipino"]),
        ("MY", ["malaysian"]),
        ("SG", ["singaporean"]),
        ("KZ", ["kazakh"]),
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, CachedOrigin> _cache = new(StringComparer.Ordinal);
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
    private TimeSpan Delay => TimeSpan.FromMilliseconds(Math.Clamp(
        configuration.GetValue("Origins:DelayMilliseconds", 400),
        0,
        5_000));

    /// <summary>
    /// The ISO 3166-1 alpha-2 country for an artist credit, or null when the
    /// lookup has no confident music-artist match.
    /// </summary>
    public async Task<string?> LookupCountryAsync(
        string? artist,
        CancellationToken cancellationToken = default)
    {
        foreach (var candidate in ArtistCandidates(artist))
        {
            var key = NormalizeKey(candidate);
            if (key.Length == 0)
            {
                continue;
            }

            if (_cache.TryGetValue(key, out var cached)
                && (cached.Country is not null || DateTimeOffset.UtcNow - cached.CheckedAt < NegativeCacheDuration))
            {
                if (cached.Country is not null)
                {
                    return cached.Country;
                }

                continue;
            }

            var country = await QueryAsync(candidate, cancellationToken);
            _cache[key] = new CachedOrigin(country, DateTimeOffset.UtcNow);
            if (country is not null)
            {
                return country;
            }
        }

        return null;
    }

    private async Task<string?> QueryAsync(string artist, CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        try
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                var wait = _lastRequest + Delay - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken);
                }

                _lastRequest = DateTimeOffset.UtcNow;
                var url = "w/api.php?action=wbsearchentities"
                    + $"&search={Uri.EscapeDataString(artist)}"
                    + "&language=en&uselang=en&format=json&limit=10";
                var response = await client.GetFromJsonAsync<WikidataSearchResponse>(
                    url,
                    cancellationToken);
                return PickCountry(artist, response?.Search);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or JsonException
                or NotSupportedException)
        {
            logger.LogInformation(
                exception,
                "Could not look up the origin of artist {Artist}.",
                artist);
            return null;
        }
    }

    private static string? PickCountry(string artist, IReadOnlyList<WikidataSearchItem>? items)
    {
        if (items is null || items.Count == 0)
        {
            return null;
        }

        var wanted = NormalizeKey(artist);
        WikidataSearchItem? fallback = null;
        foreach (var item in items)
        {
            var label = NormalizeKey(item.Label);
            if (label != wanted)
            {
                continue;
            }

            var country = CountryFromDescription(item.Description);
            if (country is null)
            {
                continue;
            }

            if (IsMusicDescription(item.Description))
            {
                return country;
            }

            fallback ??= item;
        }

        return fallback is null ? null : CountryFromDescription(fallback.Description);
    }

    private static bool IsMusicDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return false;
        }

        var text = description.ToLowerInvariant();
        return MusicWords.Any(word => ContainsWord(text, word));
    }

    private static string? CountryFromDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }

        var text = description.ToLowerInvariant();
        foreach (var (country, adjectives) in Nationalities)
        {
            foreach (var adjective in adjectives)
            {
                if (ContainsWord(text, adjective))
                {
                    return country;
                }
            }
        }

        return null;
    }

    private static bool ContainsWord(string value, string token)
    {
        var index = value.IndexOf(token, StringComparison.Ordinal);
        while (index >= 0)
        {
            var startsWord = index == 0 || !char.IsLetterOrDigit(value[index - 1]);
            var afterIndex = index + token.Length;
            var endsWord = afterIndex >= value.Length || !char.IsLetterOrDigit(value[afterIndex]);
            if (startsWord && endsWord)
            {
                return true;
            }

            index = value.IndexOf(token, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static IEnumerable<string> ArtistCandidates(string? artist)
    {
        var cleaned = SongTitle.CleanArtist(artist);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            yield break;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (seen.Add(cleaned))
        {
            yield return cleaned;
        }

        // "Puya, Kapushon" and "Artist feat. Guest" are billed under the lead
        // act, which is also the one whose country identifies the song.
        var withoutFeatured = FeaturedArtistSeparator.Split(cleaned, 2)[0].Trim();
        if (withoutFeatured.Length > 0 && seen.Add(withoutFeatured))
        {
            yield return withoutFeatured;
        }

        foreach (var part in CreditSeparator.Split(withoutFeatured))
        {
            var lead = part.Trim();
            if (lead.Length > 0 && seen.Add(lead))
            {
                yield return lead;
            }
        }
    }

    private static string NormalizeKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = value.Trim().ToLowerInvariant();
        var builder = new System.Text.StringBuilder(text.Length);
        var space = false;
        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
                space = false;
            }
            else if (!space)
            {
                builder.Append(' ');
                space = true;
            }
        }

        return builder.ToString().Trim();
    }

    private sealed record CachedOrigin(string? Country, DateTimeOffset CheckedAt);

    private sealed class WikidataSearchResponse
    {
        [JsonPropertyName("search")]
        public List<WikidataSearchItem>? Search { get; init; }
    }

    private sealed class WikidataSearchItem
    {
        [JsonPropertyName("label")]
        public string? Label { get; init; }

        [JsonPropertyName("description")]
        public string? Description { get; init; }
    }
}
