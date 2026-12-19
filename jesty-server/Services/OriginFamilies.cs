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
    ];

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
