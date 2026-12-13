namespace Jesty.Music.Api.Services;

/// <summary>
/// Tag writers often fill the genre with a placeholder that carries no
/// information — an upstream service reports its category, literally "Music",
/// for every track. Those values would surface as fake filter options on Home,
/// so they are treated as "no genre".
/// </summary>
public static class GenreTags
{
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "music",
        "audio",
        "unknown",
        "unknown genre",
        "unknown genres",
        "none",
        "n/a",
        "na",
        "other",
        "other genre",
        "other genres",
        "misc",
        "miscellaneous"
    };

    public static bool IsPlaceholder(string? genre)
    {
        var trimmed = genre?.Trim();
        return !string.IsNullOrEmpty(trimmed) && Placeholders.Contains(trimmed);
    }

    /// <summary>
    /// Returns the first genre that carries information, so a file tagged with
    /// ["Music", "Trap"] still keeps "Trap".
    /// </summary>
    public static string? Pick(IEnumerable<string>? genres)
    {
        if (genres is null)
        {
            return null;
        }

        foreach (var genre in genres)
        {
            var trimmed = genre?.Trim();
            if (!string.IsNullOrEmpty(trimmed) && !Placeholders.Contains(trimmed))
            {
                return trimmed;
            }
        }

        return null;
    }
}
