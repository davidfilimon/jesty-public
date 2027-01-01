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
        var affinity = userId is { } affinityUser
            ? await index.GetAffinityAsync(affinityUser, cancellationToken)
            : null;
        // Liked-only uses the complete, fresh like set rather than the capped
        // affinity window, so old likes are still found and a like/unlike shows
        // up on the very next search.
        IReadOnlySet<Guid>? allowed = null;
        if (likedOnly)
        {
            allowed = userId is { } likedUser
                ? await index.GetLikedSongIdsAsync(likedUser, cancellationToken)
                : new HashSet<Guid>();
        }

        // Fetch a few extra candidates so the ordering below (exact before fuzzy,
        // then score, then popularity) has room without a second query. The
        // popularity/affinity boost is already part of each candidate's score.
        var candidateLimit = Math.Max(maxSongs * 3, 60);
        var matches = snapshot.SearchSongs(
            normalized,
            tokens,
            candidateLimit,
            allowed,
            exactSufficient: maxSongs,
            affinity);
        var ranked = matches.Candidates
            .OrderByDescending(candidate => candidate.Fuzzy ? 0 : 1)
            .ThenByDescending(candidate => candidate.Score)
            .ThenByDescending(candidate => candidate.Popularity)
            .ThenBy(candidate => candidate.Title, StringComparer.OrdinalIgnoreCase)
            .Take(maxSongs)
            .ToList();

        var ids = ranked.Select(candidate => candidate.Id).ToArray();
        var songsById = ids.Length == 0
            ? new Dictionary<Guid, Song>()
            : await database.Songs
                .AsNoTracking()
                .Where(song => ids.Contains(song.Id))
                .ToDictionaryAsync(song => song.Id, cancellationToken);
        var songs = ranked
            .Where(candidate => songsById.ContainsKey(candidate.Id))
            .Select(candidate => songsById[candidate.Id])
            .ToArray();
        var hasMoreSongs = matches.TotalMatches > songs.Length;

        RankedArtist[] artistMatches = [];
        RankedAlbum[] albumMatches = [];
        UserSearchResult[] accounts = [];
        if (normalized.Length >= MinimumSuggestionLength)
        {
            artistMatches = snapshot.SearchArtists(normalized, tokens, ArtistLimit);
            albumMatches = snapshot.SearchAlbums(normalized, tokens, AlbumLimit);
            var found = await profiles.SearchAsync(trimmed, AccountLimit * 3, cancellationToken);
            // The profile search returns names alphabetically; the search bar
            // wants an exact or prefix username first.
            accounts = found
                .Select(account => (Account: account, Score: AccountScore(account.Username, trimmed)))
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Account.Username, StringComparer.OrdinalIgnoreCase)
                .Take(AccountLimit)
                .Select(item => item.Account)
                .ToArray();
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
            tokens.Length,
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

    private static int AccountScore(string username, string trimmedQuery)
    {
        if (string.Equals(username, trimmedQuery, StringComparison.OrdinalIgnoreCase))
        {
            return 110;
        }

        return username.StartsWith(trimmedQuery, StringComparison.OrdinalIgnoreCase) ? 70 : 30;
    }

    private static SearchTopResult? PickTopResult(
        string trimmedQuery,
        int tokenCount,
        List<RankedSong> rankedSongs,
        Dictionary<Guid, Song> songsById,
        RankedArtist[] artistMatches,
        RankedAlbum[] albumMatches,
        UserSearchResult[] accounts)
    {
        SearchTopResult? top = null;
        var topScore = 0;
        // Song scores add up over the query words while a name match is scored
        // as a whole, so name scores are multiplied by the word count to keep
        // the comparison fair: an exact artist beats any song of theirs.
        var words = Math.Max(1, tokenCount);

        if (rankedSongs.Count > 0
            && songsById.TryGetValue(rankedSongs[0].Id, out var song))
        {
            top = new SearchTopResult("song", song.Title, song.Artist ?? string.Empty, SongId: song.Id);
            topScore = rankedSongs[0].Score;
        }

        if (artistMatches.Length > 0 && artistMatches[0].Score * words >= topScore)
        {
            top = new SearchTopResult(
                "artist",
                artistMatches[0].Result.Name,
                "Artist",
                ArtistName: artistMatches[0].Result.Name);
            topScore = artistMatches[0].Score * words;
        }

        if (albumMatches.Length > 0 && albumMatches[0].Score * words > topScore)
        {
            top = new SearchTopResult(
                "album",
                albumMatches[0].Result.Name,
                albumMatches[0].Result.Artist ?? "Album",
                ArtistName: albumMatches[0].Result.Artist);
            topScore = albumMatches[0].Score * words;
        }

        if (accounts.Length > 0)
        {
            var account = accounts[0];
            var score = AccountScore(account.Username, trimmedQuery) * words;
            if (score > topScore)
            {
                top = new SearchTopResult("account", account.Username, "Account", UserId: account.UserId);
            }
        }

        return top;
    }
}
