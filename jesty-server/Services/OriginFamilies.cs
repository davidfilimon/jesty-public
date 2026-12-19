using System.Globalization;
using System.Text;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Scene/origin cues in free-text genre tags. A hand-tagged library mixes
/// "Romanian trap" with "Trap" and "Latin pop" with "Pop"; the genre family says
/// they are the same kind of music, which is right, but a listener who just put
/// on a Romanian track expects Romanian company first, and a Latin mood expects
/// Latin company. Matching the origin token keeps that scene intact without
/// inventing metadata the library does not store.
/// </summary>
public static class OriginFamilies
{
    private static readonly (string Origin, string[] Tokens)[] Map =
    [
        ("romanian", ["romanian", "romania", "romanesc", "romaneasca", "romanesti", "manele", "manea"]),
        ("latin", ["latin", "latino", "latina", "latine", "reggaeton", "salsa", "bachata", "cumbia", "merengue", "spanish", "espanol"]),
        ("portuguese", ["portuguese", "portugues", "brazilian", "brasil", "bossa nova", "sertanejo", "mpb", "fado"]),
        ("english", ["english", "british"]),
        ("french", ["french", "francais", "chanson"]),
        ("german", ["german", "deutsch", "schlager"]),
        ("italian", ["italian", "italiano"]),
    ];

    // Listening habits follow the language more than the passport: a Spanish
    // track belongs with an Argentine one, and Moldova's Romanian-language scene
    // belongs with Romania's. Countries that are not listed fall back to their
    // own code, so ungrouped scenes still match themselves exactly.
    private static readonly (string Group, string[] Countries)[] Groups =
    [
        ("romanian", ["RO", "MD"]),
        ("latin", ["ES", "AR", "MX", "CO", "CL", "PE", "VE", "CU", "PR", "DO", "UY", "PY", "EC", "BO", "GT", "HN", "SV", "NI", "CR", "PA", "GQ"]),
        ("portuguese", ["BR", "PT", "AO", "MZ", "CV", "GW", "ST", "TL"]),
        ("english", ["US", "GB", "CA", "AU", "NZ", "IE"]),
        ("french", ["FR", "LU", "MC", "SN", "CI", "ML", "BF", "NE", "TG", "BJ", "CM", "GA"]),
        ("german", ["DE", "AT", "LI"]),
        ("italian", ["IT", "SM"]),
        ("dutch", ["NL"]),
        ("nordic", ["SE", "NO", "DK", "FI", "IS"]),
        ("greek", ["GR", "CY"]),
        ("turkish", ["TR"]),
        ("russian", ["RU", "BY"]),
        ("ukrainian", ["UA"]),
        ("polish", ["PL"]),
        ("korean", ["KR"]),
        ("japanese", ["JP"]),
        ("chinese", ["CN", "TW", "HK"]),
        ("arabic", ["EG", "SA", "AE", "MA", "DZ", "TN", "LB", "JO", "IQ", "KW", "QA", "BH", "OM", "YE", "SD", "LY", "SY"]),
        ("indian", ["IN", "PK", "BD", "LK", "NP"]),
    ];

    private static readonly Dictionary<string, string> CountryGroups = Groups
        .SelectMany(group => group.Countries.Select(country => (country, group.Group)))
        .ToDictionary(pair => pair.country, pair => pair.Group, StringComparer.OrdinalIgnoreCase);

    /// <summary>The origin for a free-text genre, or null when it carries no cue.</summary>
    public static string? Of(string? genre)
    {
        var value = Normalize(genre);
        if (string.IsNullOrEmpty(value) || GenreTags.IsPlaceholder(value))
        {
            return null;
        }

        foreach (var (origin, tokens) in Map)
        {
            foreach (var token in tokens)
            {
                if (ContainsWord(value, token))
                {
                    return origin;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The ISO country a genre tag names directly, when there is one. "Manele"
    /// and "Trap românesc" are Romanian even without a separate country lookup.
    /// </summary>
    public static string? CountryForGenre(string? genre) =>
        Of(genre) switch
        {
            "romanian" => "RO",
            _ => null
        };

    /// <summary>Normalises an ISO country code stored in tags or returned by lookup.</summary>
    public static string? NormalizeCountry(string? value)
    {
        var trimmed = value?.Trim().ToUpperInvariant();
        return trimmed is { Length: 2 } && trimmed.All(character => character is >= 'A' and <= 'Z')
            ? trimmed
            : null;
    }

    /// <summary>
    /// The broader scene a country belongs to, usually by shared language:
    /// Spain and Argentina are both "latin", Romania and Moldova are both
    /// "romanian". A country outside the map keeps its own lower-case code.
    /// </summary>
    public static string? GroupForCountry(string? country)
    {
        var normalized = NormalizeCountry(country);
        if (normalized is null)
        {
            return null;
        }

        return CountryGroups.TryGetValue(normalized, out var group)
            ? group
            : normalized.ToLowerInvariant();
    }

    /// <summary>
    /// The origin group for a song: an explicit genre cue wins because tags such
    /// as "Manele" or "Trap românesc" name the scene directly and a release
    /// country can be wrong, otherwise the artist's country decides.
    /// </summary>
    public static string? EffectiveGroup(string? country, string? genre) =>
        Of(genre) ?? GroupForCountry(country);

    /// <summary>
    /// Normalises a user-supplied origin filter. An ISO code is folded into its
    /// group so filtering by "RO" keeps Moldova's Romanian tracks, while a group
    /// name is lower-cased.
    /// </summary>
    public static string? NormalizeFilter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        var country = NormalizeCountry(trimmed);
        if (country is not null)
        {
            return GroupForCountry(country);
        }

        var normalized = Normalize(trimmed);
        return normalized.Length is > 0 and <= 32 ? normalized : null;
    }

    /// <summary>
    /// Lower-cases and folds diacritics, so "Trap românesc" and "Trap romanesc"
    /// are the same tag. Genre tags are copied from files and services that do
    /// not agree on accents.
    /// </summary>
    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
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
}
