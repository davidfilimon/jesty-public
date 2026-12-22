using System.Globalization;
using System.Text.Json;
using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>The allow-lists a listener picked for discovery surfaces.</summary>
public sealed record UserTasteProfile(
    string[] Genres,
    string[] Origins,
    string[] Artists,
    bool Configured)
{
    public static readonly UserTasteProfile Empty = new([], [], [], false);

    public bool HasRestrictions => Genres.Length > 0 || Origins.Length > 0 || Artists.Length > 0;
}

/// <summary>
/// Stores the listener's taste allow-lists (genres, languages/scenes and artists)
/// and exposes the library facets the onboarding/profile picker shows. The lists
/// are deliberately allow-lists: an empty list means no restriction, so a new
/// listener sees everything until they choose otherwise.
/// </summary>
public sealed class TasteProfileService(MusicDbContext database)
{
    private const int MaxValues = 200;
    private const int MaxValueLength = 100;

    private static readonly Dictionary<string, string> GenreLabels =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["alternative"] = "Alternative",
            ["metal"] = "Metal",
            ["hiphop"] = "Hip-Hop / Rap",
            ["rnb"] = "R&B / Soul",
            ["electronic"] = "Electronic",
            ["jazz"] = "Jazz / Blues",
            ["classical"] = "Classical",
            ["folk"] = "Folk / Country",
            ["latin"] = "Latin",
            ["reggae"] = "Reggae",
            ["pop"] = "Pop",
            ["rock"] = "Rock",
        };

    private static readonly Dictionary<string, string> OriginLabels =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["romanian"] = "Romanian",
            ["latin"] = "Latin / Spanish",
            ["portuguese"] = "Portuguese",
            ["english"] = "English",
            ["french"] = "French",
            ["german"] = "German",
            ["italian"] = "Italian",
            ["dutch"] = "Dutch",
            ["nordic"] = "Nordic",
            ["greek"] = "Greek",
            ["turkish"] = "Turkish",
            ["russian"] = "Russian",
            ["ukrainian"] = "Ukrainian",
            ["polish"] = "Polish",
            ["korean"] = "Korean",
            ["japanese"] = "Japanese",
            ["chinese"] = "Chinese",
            ["arabic"] = "Arabic",
            ["indian"] = "Indian",
        };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string GenreLabel(string id) =>
        GenreLabels.TryGetValue(id, out var label)
            ? label
            : char.ToUpperInvariant(id.FirstOrDefault()) + id[1..];

    public static string OriginLabel(string id)
    {
        var value = id?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return string.Empty;
        }
        if (OriginLabels.TryGetValue(value, out var label))
        {
            return label;
        }
        // Countries outside the language groups keep their ISO code as the
        // origin id. Turn codes like "za" into "South Africa" instead of showing
        // two letters in the taste picker and Daily mix titles.
        if (value.Length == 2 && value.All(char.IsLetter))
        {
            try
            {
                var region = new RegionInfo(value.ToUpperInvariant());
                if (!string.IsNullOrWhiteSpace(region.EnglishName))
                {
                    return region.EnglishName;
                }
            }
            catch (ArgumentException)
            {
                // Unknown region code: fall through to the capitalised code.
            }
        }
        return char.ToUpperInvariant(value[0]) + value[1..];
    }

    public async Task<UserTasteProfile> LoadAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var row = await database.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new
            {
                user.TasteGenresJson,
                user.TasteOriginsJson,
                user.TasteArtistsJson,
                user.TasteConfigured,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return UserTasteProfile.Empty;
        }

        return new UserTasteProfile(
            Decode(row.TasteGenresJson),
            Decode(row.TasteOriginsJson),
            Decode(row.TasteArtistsJson),
            row.TasteConfigured);
    }

    public async Task<TasteProfile> GetAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var taste = await LoadAsync(userId, cancellationToken);
        var songs = await database.Songs
            .AsNoTracking()
            .Select(song => new { song.Genre, song.Country, song.Artist })
            .ToListAsync(cancellationToken);

        var genreCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var originCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var artistCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var song in songs)
        {
            if (GenreFamilies.Of(song.Genre) is { } family)
            {
                genreCounts[family] = genreCounts.GetValueOrDefault(family) + 1;
            }

            if (OriginFamilies.EffectiveGroup(song.Country, song.Genre) is { } origin)
            {
                originCounts[origin] = originCounts.GetValueOrDefault(origin) + 1;
            }

            var artist = song.Artist?.Trim();
            if (!string.IsNullOrEmpty(artist))
            {
                artistCounts[artist] = artistCounts.GetValueOrDefault(artist) + 1;
            }
        }

        var availableGenres = genreCounts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => GenreLabel(pair.Key), StringComparer.OrdinalIgnoreCase)
            .Select(pair => new TasteFacet(pair.Key, GenreLabel(pair.Key), pair.Value))
            .ToArray();
        var availableOrigins = originCounts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => OriginLabel(pair.Key), StringComparer.OrdinalIgnoreCase)
            .Select(pair => new TasteFacet(pair.Key, OriginLabel(pair.Key), pair.Value))
            .ToArray();
        var availableArtists = artistCounts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(500)
            .Select(pair => new TasteArtistFacet(pair.Key, pair.Value))
            .ToArray();

        return new TasteProfile(
            taste.Configured,
            taste.Genres,
            taste.Origins,
            taste.Artists,
            availableGenres,
            availableOrigins,
            availableArtists);
    }

    public async Task<TasteProfile> SaveAsync(
        Guid userId,
        UpdateTasteProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        var account = await database.Users.SingleOrDefaultAsync(
            user => user.Id == userId,
            cancellationToken);
        if (account is null)
        {
            throw new InvalidOperationException("That account no longer exists.");
        }

        var genres = Normalize(request.Genres);
        var origins = Normalize(request.Origins);
        var artists = Normalize(request.Artists);
        account.TasteGenresJson = Encode(genres);
        account.TasteOriginsJson = Encode(origins);
        account.TasteArtistsJson = Encode(artists);
        account.TasteConfigured = true;
        await database.SaveChangesAsync(cancellationToken);
        return await GetAsync(userId, cancellationToken);
    }

    public static bool Matches(Song song, UserTasteProfile taste)
    {
        if (!taste.HasRestrictions || !taste.Configured)
        {
            return true;
        }

        return MatchesGenre(song, taste.Genres)
            && MatchesOrigin(song, taste.Origins)
            && MatchesArtist(song, taste.Artists);
    }

    public static bool MatchesGenre(Song song, IReadOnlyList<string>? selected)
    {
        if (selected is not { Count: > 0 })
        {
            return true;
        }

        var raw = song.Genre?.Trim();
        var family = GenreFamilies.Of(song.Genre);
        foreach (var value in selected)
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            if (string.Equals(trimmed, raw, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (family is not null
                && (string.Equals(trimmed, family, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(
                        GenreFamilies.Of(trimmed),
                        family,
                        StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    public static bool MatchesOrigin(Song song, IReadOnlyList<string>? selected)
    {
        if (selected is not { Count: > 0 })
        {
            return true;
        }

        var origin = OriginFamilies.EffectiveGroup(song.Country, song.Genre);
        if (string.IsNullOrEmpty(origin))
        {
            return false;
        }

        foreach (var value in selected)
        {
            var normalized = OriginFamilies.NormalizeFilter(value);
            if (normalized is not null
                && string.Equals(normalized, origin, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool MatchesArtist(Song song, IReadOnlyList<string>? selected)
    {
        if (selected is not { Count: > 0 })
        {
            return true;
        }

        var artist = song.Artist?.Trim();
        if (string.IsNullOrEmpty(artist))
        {
            return false;
        }

        foreach (var value in selected)
        {
            var trimmed = value?.Trim();
            if (!string.IsNullOrEmpty(trimmed)
                && string.Equals(trimmed, artist, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static SmartPlaylistRules NormalizeRules(SmartPlaylistRules? rules)
    {
        var genres = Normalize(rules?.Genres);
        var origins = Normalize(rules?.Origins);
        var artists = Normalize(rules?.Artists);
        var yearFrom = rules?.YearFrom is >= 1 and <= 3000 ? rules.YearFrom : null;
        var yearTo = rules?.YearTo is >= 1 and <= 3000 ? rules.YearTo : null;
        if (yearFrom is { } from && yearTo is { } to && from > to)
        {
            (yearFrom, yearTo) = (to, from);
        }

        var minRating = rules?.MinRating is >= 1 and <= 5 ? rules.MinRating : null;
        var sort = rules?.Sort?.Trim().ToLowerInvariant() is { } value
            && value is "newest" or "title" or "artist" or "year" or "rating"
            ? value
            : "newest";
        return new SmartPlaylistRules(
            genres,
            origins,
            artists,
            yearFrom,
            yearTo,
            minRating,
            rules?.LikedOnly ?? false,
            rules?.UnplayedOnly ?? false,
            sort);
    }

    public static string SerializeRules(SmartPlaylistRules rules) =>
        JsonSerializer.Serialize(rules, JsonOptions);

    public static SmartPlaylistRules DeserializeRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return NormalizeRules(null);
        }

        try
        {
            return NormalizeRules(JsonSerializer.Deserialize<SmartPlaylistRules>(json, JsonOptions));
        }
        catch (JsonException)
        {
            return NormalizeRules(null);
        }
    }

    private static string[] Decode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return Normalize(JsonSerializer.Deserialize<string[]>(json, JsonOptions));
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Encode(string[] values) =>
        JsonSerializer.Serialize(values, JsonOptions);

    private static string[] Normalize(IReadOnlyList<string>? values)
    {
        if (values is not { Count: > 0 })
        {
            return [];
        }

        return values
            .Select(value => value?.Trim())
            .Where(value => !string.IsNullOrEmpty(value) && value.Length <= MaxValueLength)
            .Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxValues)
            .ToArray();
    }
}
