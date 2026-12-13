namespace Jesty.Music.Api.Services;

/// <summary>
/// Groups free-text genre tags into a handful of families. A library tagged by
/// hand mixes "Shoegaze", "Dream Pop" and "Alternative Rock"; comparing the raw
/// strings treats them as unrelated, so the content term matches on the family as
/// a fallback and the seed lane accepts a sibling genre.
/// </summary>
public static class GenreFamilies
{
    private static readonly (string Family, string[] Tokens)[] Map =
    [
        ("alternative", ["alternative", "indie", "shoegaze", "dream pop", "post-rock", "grunge", "britpop", "emo", "gothic"]),
        ("metal", ["metal", "metalcore", "hardcore", "deathcore", "djent"]),
        ("hiphop", ["hip hop", "hip-hop", "rap", "trap", "drill", "grime", "phonk"]),
        ("rnb", ["r&b", "rnb", "soul", "funk", "neo soul"]),
        ("electronic", ["electronic", "electronica", "house", "techno", "trance", "dubstep", "edm", "ambient", "idm", "drum and bass"]),
        ("jazz", ["jazz", "blues", "swing", "bebop"]),
        ("classical", ["classical", "orchestral", "opera", "baroque", "chamber"]),
        ("folk", ["folk", "acoustic", "singer-songwriter", "country", "americana"]),
        ("latin", ["latin", "reggaeton", "salsa", "bachata", "cumbia"]),
        ("reggae", ["reggae", "ska", "dancehall"]),
        ("pop", ["pop", "synthpop", "disco", "k-pop", "j-pop"]),
        ("rock", ["rock", "punk", "garage", "psychedelic"]),
    ];

    /// <summary>The family for a free-text genre, or null when it is missing or a placeholder.</summary>
    public static string? Of(string? genre)
    {
        var value = genre?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(value) || GenreTags.IsPlaceholder(value))
        {
            return null;
        }

        foreach (var (family, tokens) in Map)
        {
            foreach (var token in tokens)
            {
                if (ContainsWord(value, token))
                {
                    return family;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Matches a token only on word boundaries, so "emo" does not fire on "Demo"
    /// and "rap" does not fire on "Therapy". Hyphens, spaces and ampersands are
    /// boundaries, which keeps multi-word tags such as "hip hop" and "k-pop" working.
    /// </summary>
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
