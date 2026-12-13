using System.Text.RegularExpressions;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Titles from local files often keep the artist prefix, quotes, medley
/// slashes and featured artists ("21 Savage - \"No Debate\" / \"Big Sean\"").
/// Both the lyrics and the Deezer lookups need a cleaner version to search by,
/// and the song list should show the same cleaned title.
/// </summary>
public static class SongTitle
{
    // "Metro Boomin & Future", "Drake feat. Rihanna", "Jay-Z, Kanye West".
    private static readonly Regex ArtistSeparator = new(
        @"\s*(?:&|\+|,|\bx\b|\band\b|\bfeat\.?\b|\bft\.?\b|\bfeaturing\b)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "Artist - Song", "Artist – Song", "Artist | Song".
    private static readonly Regex ArtistPrefixSeparator = new(
        @"\s+(?:[-–—]|\|)\s+",
        RegexOptions.Compiled);

    // "(Official Video)", "[Official Music Video]", "(Lyrics)", "(Prod. X)".
    private static readonly Regex TrailingBracket = new(
        @"\s*[\(\[]([^\)\]]*)[\)\]]\s*$",
        RegexOptions.Compiled);

    private static readonly Regex MarkerWordSplit = new(
        @"[^\p{L}\p{N}]+",
        RegexOptions.Compiled);

    private static readonly HashSet<string> MarkerWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "official", "music", "lyric", "lyrics", "audio", "video", "visualizer",
        "visualiser", "mv", "hd", "hq", "4k", "8k", "1080p", "720p", "animated",
        "explicit", "uncensored"
    };

    // "Lil Baby Official", "NirvanaVEVO", "Artist - Topic".
    private static readonly Regex ArtistSuffix = new(
        @"\s*(?:[-–—]\s*topic|vevo|official(?:\s+(?:music|artist|channel|videos?|audio))?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// The raw title and, when different, a cleaned one. The raw title stays
    /// first so an exact tag match is still tried first.
    /// </summary>
    public static IReadOnlyList<string> Candidates(string? title, string? artist)
    {
        var raw = title?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return [];
        }

        var cleaned = raw
            .Replace("\"", string.Empty)
            .Replace("“", string.Empty)
            .Replace("”", string.Empty)
            .Replace("‘", string.Empty)
            .Replace("’", string.Empty)
            .Replace("'", string.Empty)
            .Trim();

        var artistName = artist?.Trim();
        if (!string.IsNullOrWhiteSpace(artistName))
        {
            var prefix = artistName + " - ";
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[prefix.Length..].Trim();
            }
        }

        var separator = cleaned.IndexOf(" / ", StringComparison.Ordinal);
        if (separator > 0)
        {
            cleaned = cleaned[..separator].Trim();
        }

        cleaned = Regex
            .Split(cleaned, @"\s+(?:feat\.?|ft\.?|featuring)\s+", RegexOptions.IgnoreCase)[0]
            .Trim();
        cleaned = Regex.Replace(cleaned, @"\s*[\(\[][^\)\]]*[\)\]]\s*$", string.Empty).Trim();
        cleaned = cleaned.Trim(' ', '-', '–', '—', '/', '|').Trim();

        if (cleaned.Length == 0
            || string.Equals(cleaned, raw, StringComparison.OrdinalIgnoreCase))
        {
            return [raw];
        }

        return [raw, cleaned];
    }

    /// <summary>
    /// The title as it should be shown: no artist prefix, no wrapping quotes and
    /// no "(Official Video)" style markers. Running it on a clean title is safe.
    /// </summary>
    public static string CleanTitle(string? title, string? artist)
    {
        var original = title?.Trim();
        if (string.IsNullOrEmpty(original))
        {
            return original ?? string.Empty;
        }

        var cleaned = original
            .Replace("\"", string.Empty)
            .Replace("“", string.Empty)
            .Replace("”", string.Empty)
            .Replace("«", string.Empty)
            .Replace("»", string.Empty)
            .Trim();

        // Only a wrapping pair of single quotes is punctuation; a title like
        // "'Til I Collapse" keeps its apostrophe.
        if (cleaned.Length > 2 && IsSingleQuote(cleaned[0]) && IsSingleQuote(cleaned[^1]))
        {
            cleaned = cleaned[1..^1].Trim();
        }

        cleaned = StripArtistPrefix(cleaned, CleanArtist(artist));
        cleaned = StripTrailingMarkers(cleaned);
        cleaned = Regex.Replace(cleaned, @"\s{2,}", " ");
        cleaned = cleaned.Trim(' ', '-', '–', '—', '/', '|', ',');

        // A title that was only punctuation or a stray separator keeps its old
        // value instead of becoming empty.
        return cleaned.Length == 0 ? original : cleaned;
    }

    /// <summary>
    /// Uploader names leak into the artist tag as "Lil Baby Official" or
    /// "Artist - Topic"; the real artist is the part before the suffix.
    /// </summary>
    public static string CleanArtist(string? artist)
    {
        var original = artist?.Trim();
        if (string.IsNullOrEmpty(original))
        {
            return original ?? string.Empty;
        }

        var cleaned = original;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var next = ArtistSuffix.Replace(cleaned, string.Empty).Trim();
            next = next.Trim(' ', '-', '–', '—', '|', ',').Trim();
            if (next.Length == 0 || string.Equals(next, cleaned, StringComparison.Ordinal))
            {
                break;
            }

            cleaned = next;
        }

        return cleaned;
    }

    /// <summary>
    /// Splits an upload title like "Chief Keef - Love Sosa" into the artist the
    /// uploader wrote in front of the dash and the rest. Returns a null artist when
    /// the title has no such separator.
    /// </summary>
    public static (string? Artist, string Remaining) SplitArtistPrefix(string? title)
    {
        var raw = title?.Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return (null, string.Empty);
        }

        var match = Regex.Match(raw, @"\s+[-–—]\s+");
        if (!match.Success)
        {
            return (null, raw);
        }

        var artist = raw[..match.Index].Trim();
        var rest = raw[(match.Index + match.Length)..].Trim();
        return artist.Length == 0 || rest.Length == 0 ? (null, raw) : (artist, rest);
    }

    private static bool IsSingleQuote(char value) => value is '\'' or '‘' or '’';

    private static string StripArtistPrefix(string title, string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
        {
            return title;
        }

        var offset = 0;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var match = ArtistPrefixSeparator.Match(title, offset);
            if (!match.Success)
            {
                break;
            }

            if (PrefixNamesArtist(title[..match.Index].Trim(), artist))
            {
                return title[(match.Index + match.Length)..].Trim();
            }

            offset = match.Index + match.Length;
        }

        return title;
    }

    private static bool PrefixNamesArtist(string prefix, string artist)
    {
        if (string.Equals(prefix, artist, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefixNames = SplitNames(prefix);
        if (prefixNames.Count == 0)
        {
            return false;
        }

        // The title usually lists the artist first ("Metro Boomin & Future - ..."),
        // so matching the first name is enough to know the prefix is the artist.
        if (string.Equals(prefixNames[0], artist, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // "Artist, Other Artist" in the artist column still matches a prefix
        // that joins the same names with "&".
        var artistNames = SplitNames(artist).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return artistNames.Count > 0 && prefixNames.All(artistNames.Contains);
    }

    private static List<string> SplitNames(string value) =>
        ArtistSeparator
            .Split(value)
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .ToList();

    private static string StripTrailingMarkers(string title)
    {
        while (true)
        {
            var match = TrailingBracket.Match(title);
            if (!match.Success || !IsJunkMarker(match.Groups[1].Value.Trim()))
            {
                return title;
            }

            title = title[..match.Index].TrimEnd();
        }
    }

    private static bool IsJunkMarker(string inner)
    {
        if (inner.Length == 0)
        {
            return false;
        }

        if (inner.StartsWith("prod.", StringComparison.OrdinalIgnoreCase)
            || inner.StartsWith("prod ", StringComparison.OrdinalIgnoreCase)
            || inner.StartsWith("produced by", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var words = MarkerWordSplit
            .Split(inner)
            .Where(word => word.Length > 0)
            .ToArray();
        return words.Length > 0 && words.All(MarkerWords.Contains);
    }
}
