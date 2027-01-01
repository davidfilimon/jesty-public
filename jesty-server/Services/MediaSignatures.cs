namespace Jesty.Music.Api.Services;

/// <summary>Checks the first bytes of uploaded media against the declared type/extension.</summary>
public static class MediaSignatures
{
    private static readonly HashSet<string> AllowedPlaylistCoverTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png",
        "image/jpeg",
        "image/webp",
        "image/gif"
    };

    /// <summary>Whitelists a stored playlist-cover content type before serving it.</summary>
    public static string? NormalizePlaylistCoverContentType(string? contentType)
    {
        var normalized = contentType?.Trim().ToLowerInvariant();
        return normalized is not null
            && normalized.Length <= 64
            && AllowedPlaylistCoverTypes.Contains(normalized)
                ? normalized
                : null;
    }

    public static bool ImageMatches(string? contentType, ReadOnlySpan<byte> data)
    {
        var type = contentType?.Trim().ToLowerInvariant();
        return type switch
        {
            "image/png" => data.Length >= 8
                && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "image/jpeg" => data.Length >= 3
                && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            "image/gif" => data.Length >= 6
                && (data[..6].SequenceEqual("GIF87a"u8) || data[..6].SequenceEqual("GIF89a"u8)),
            "image/webp" => data.Length >= 12
                && data[..4].SequenceEqual("RIFF"u8)
                && data[8..12].SequenceEqual("WEBP"u8),
            _ => false
        };
    }

    public static bool AudioMatches(string? extension, ReadOnlySpan<byte> data)
    {
        var ext = extension?.Trim().ToLowerInvariant();
        return ext switch
        {
            ".wav" => data.Length >= 12
                && data[..4].SequenceEqual("RIFF"u8)
                && data[8..12].SequenceEqual("WAVE"u8),
            "wav" => data.Length >= 12
                && data[..4].SequenceEqual("RIFF"u8)
                && data[8..12].SequenceEqual("WAVE"u8),
            ".flac" or "flac" => data.Length >= 4 && data[..4].SequenceEqual("fLaC"u8),
            ".ogg" or "ogg" or ".opus" or "opus" =>
                data.Length >= 4 && data[..4].SequenceEqual("OggS"u8),
            ".mp3" or "mp3" => data.Length >= 3
                && (data[..3].SequenceEqual("ID3"u8)
                    || (data[0] == 0xFF && (data[1] & 0xE0) == 0xE0)),
            ".aac" or "aac" => data.Length >= 3
                && (data[..3].SequenceEqual("ID3"u8)
                    || (data[0] == 0xFF && (data[1] & 0xF0) == 0xF0)),
            ".m4a" or "m4a" => data.Length >= 8 && data[4..8].SequenceEqual("ftyp"u8),
            _ => false
        };
    }
}
