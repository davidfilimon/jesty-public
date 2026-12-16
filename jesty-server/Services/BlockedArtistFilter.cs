using System.Text.RegularExpressions;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>
/// Matches library tracks against the artists a listener blocked ("Not for me").
/// A track is blocked when its artist, or any of its credited artists, matches
/// one of the blocked names, case-insensitively.
/// </summary>
internal static class BlockedArtistFilter
{
    /// <summary>Separators between credited artists on one track ("A, B", "A &amp; B", "A feat. B").</summary>
    private static readonly Regex ArtistCreditSeparator = new(
        @"\s*(?:,|&|/|;|\b(?:feat(?:uring)?|ft)\b\.?)\s*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static async Task<HashSet<string>?> LoadAsync(
        MusicDbContext database,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var blockedArtists = await database.BlockedArtists
            .AsNoTracking()
            .Where(row => row.UserId == userId)
            .Select(row => row.ArtistName)
            .ToListAsync(cancellationToken);
        return blockedArtists.Count == 0
            ? null
            : new HashSet<string>(blockedArtists, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsBlocked(string? artist, HashSet<string>? blocked)
    {
        if (blocked is null || blocked.Count == 0 || string.IsNullOrWhiteSpace(artist))
        {
            return false;
        }

        var trimmed = artist.Trim();
        if (blocked.Contains(trimmed))
        {
            return true;
        }

        foreach (var part in ArtistCreditSeparator.Split(trimmed))
        {
            var credit = part.Trim();
            if (credit.Length > 0 && blocked.Contains(credit))
            {
                return true;
            }
        }

        return false;
    }
}
