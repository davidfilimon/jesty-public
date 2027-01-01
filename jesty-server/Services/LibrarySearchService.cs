using Jesty.Music.Api.Contracts;
using Jesty.Music.Api.Domain;
using Jesty.Music.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Jesty.Music.Api.Services;

/// <summary>Where the query points best, the way Spotify puts one card on top.</summary>
public sealed record SearchTopResult(
    string Kind,
    string Title,
    string Subtitle,
    Guid? SongId = null,
    string? ArtistName = null,
    Guid? UserId = null);

public sealed record AlbumSearchResult(
    string Name,
    string? Artist,
    int SongCount,
    Guid? CoverSongId,
    long Popularity);

/// <summary>
/// One round trip for the search bar: relevance-ranked songs plus the top
/// artists, albums and accounts. Songs come from <see cref="LibrarySearchIndex"/>
/// (in-memory, no SQL scan), so a keystroke only costs a few row lookups for the
/// songs that are actually shown.
/// </summary>
public sealed record UnifiedSearchResponse(
    string Query,
    SearchTopResult? TopResult,
    Song[] Songs,
    bool HasMoreSongs,
    ArtistSearchResult[] Artists,
    AlbumSearchResult[] Albums,
    UserSearchResult[] Accounts);

public sealed class LibrarySearchService(
    MusicDbContext database,
    LibrarySearchIndex index,
    UserProfileService profiles,
    ArtistService artists)
{
    public const int DefaultSongLimit = 20;
    public const int MaxSongLimit = 50;
    private const int ArtistLimit = 6;
    private const int AlbumLimit = 6;
    private const int AccountLimit = 6;
    private const int MinimumSuggestionLength = 2;

    public async Task<UnifiedSearchResponse> SearchAsync(
        string? query,
        int limit = DefaultSongLimit,
        Guid? userId = null,
        bool likedOnly = false,
        CancellationToken cancellationToken = default)
    {
        var trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length > 100)
        {
            trimmed = trimmed[..100];
        }

        var normalized = MusicDbContext.SearchNormalize(trimmed);
        if (normalized.Length == 0)
        {
            return new UnifiedSearchResponse(trimmed, null, [], false, [], [], []);
        }

        var maxSongs = Math.Clamp(limit, 1, MaxSongLimit);
        var tokens = normalized
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var snapshot = await index.GetSnapshotAsync(cancellationToken);
        var affinity = userId is { } uid
            ? await index.GetAffinityAsync(uid, cancellationToken)
            : null;
        IReadOnlySet<Guid>? allowed = likedOnly
            ? affinity?.LikedSongIds ?? new HashSet<Guid>()
            : null;

        // Fetch a few extra candidates so the boosts below can reorder within
        // the window without ever needing a second query.
        var candidateLimit = Math.Max(maxSongs * 3, 60);
        var matches = snapshot.SearchSongs(normalized, tokens, candidateLimit, allowed);
        var ranked = matches.Candidates
            .Select(candidate => (
                Candidate: candidate,
                Score: candidate.Score
                    + PopularityBoost(candidate.Popularity)
                    + AffinityBoost(candidate, affinity)))
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Candidate.Popularity)
            .ThenBy(item => item.Candidate.Title, StringComparer.OrdinalIgnoreCase)
            .Take(maxSongs)
            .ToList();

        var ids = ranked.Select(item => item.Candidate.Id).ToArray();
        var songsById = ids.Length == 0
            ? new Dictionary<Guid, Song>()
            : await database.Songs
                .AsNoTracking()
                .Where(song => ids.Contains(song.Id))
                .ToDictionaryAsync(song => song.Id, cancellationToken);
        var songs = ranked
            .Where(item => songsById.ContainsKey(item.Candidate.Id))
            .Select(item => songsById[item.Candidate.Id])
            .ToArray();
        var hasMoreSongs = matches.TotalMatches > songs.Length;

        RankedArtist[] artistMatches = [];
        RankedAlbum[] albumMatches = [];
        UserSearchResult[] accounts = [];
        if (normalized.Length >= MinimumSuggestionLength)
        {
            artistMatches = snapshot.SearchArtists(normalized, tokens, ArtistLimit);
            albumMatches = snapshot.SearchAlbums(normalized, tokens, AlbumLimit);
            accounts = await profiles.SearchAsync(trimmed, AccountLimit, cancellationToken);
        }

        // Pictures come from the artist cache only: asking Deezer for every row
        // on every keystroke would bring the old latency back.
        var artistResults = artistMatches
            .Select(match => match.Result with
            {
                PictureUrl = artists.TryGetCachedPicture(match.Result.Name),
            })
            .ToArray();
        var albumResults = albumMatches.Select(match => match.Result).ToArray();

        var topResult = PickTopResult(
            trimmed,
            ranked,
            songsById,
            artistMatches,
            albumMatches,
            accounts);

        return new UnifiedSearchResponse(
            trimmed,
            topResult,
            songs,
            hasMoreSongs,
            artistResults,
            albumResults,
            accounts);
    }

    /// <summary>Deezer's track rank (0–1,000,000) as a small tie-break boost.</summary>
    private static int PopularityBoost(long popularity) =>
        (int)Math.Min(10, Math.Max(0, popularity) / 100_000);

    private static int AffinityBoost(RankedSong song, UserAffinity? affinity)
    {
        if (affinity is null)
        {
            return 0;
        }

        var boost = affinity.LikedSongIds.Contains(song.Id) ? 6 : 0;
        if (song.PrimaryArtistNorm is { Length: > 0 } artist
            && affinity.ArtistWeights.TryGetValue(artist, out var weight))
        {
            boost += Math.Min(10, weight);
        }

        return boost;
    }

    private static SearchTopResult? PickTopResult(
        string trimmedQuery,
        List<(RankedSong Candidate, int Score)> rankedSongs,
        Dictionary<Guid, Song> songsById,
        RankedArtist[] artistMatches,
        RankedAlbum[] albumMatches,
        UserSearchResult[] accounts)
    {
        SearchTopResult? top = null;
        var topScore = 0;

        if (rankedSongs.Count > 0
            && songsById.TryGetValue(rankedSongs[0].Candidate.Id, out var song))
        {
            top = new SearchTopResult("song", song.Title, song.Artist ?? string.Empty, SongId: song.Id);
            topScore = rankedSongs[0].Score;
        }

        if (artistMatches.Length > 0 && artistMatches[0].Score >= topScore)
        {
            top = new SearchTopResult(
                "artist",
                artistMatches[0].Result.Name,
                "Artist",
                ArtistName: artistMatches[0].Result.Name);
            topScore = artistMatches[0].Score;
        }

        if (albumMatches.Length > 0 && albumMatches[0].Score > topScore)
        {
            top = new SearchTopResult(
                "album",
                albumMatches[0].Result.Name,
                albumMatches[0].Result.Artist ?? "Album",
                ArtistName: albumMatches[0].Result.Artist);
            topScore = albumMatches[0].Score;
        }

        if (accounts.Length > 0)
        {
            var account = accounts[0];
            var score = string.Equals(account.Username, trimmedQuery, StringComparison.OrdinalIgnoreCase)
                ? 110
                : account.Username.StartsWith(trimmedQuery, StringComparison.OrdinalIgnoreCase)
                    ? 70
                    : 30;
            if (score > topScore)
            {
                top = new SearchTopResult("account", account.Username, "Account", UserId: account.UserId);
            }
        }

        return top;
    }
}
