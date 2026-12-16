using Jesty.Music.Api.Domain;

namespace Jesty.Music.Api.Contracts;

/// <summary>Sets a listener's 1–5 star rating for a song.</summary>
public sealed record RateSongRequest(int Rating);

/// <summary>One star rating, sent in bulk so the client can merge it into its library.</summary>
public sealed record SongRatingInfo(Guid SongId, int Rating);

/// <summary>One computed collection. Smart playlists are queries, never stored rows.</summary>
public sealed record SmartPlaylistSummary(
    string Id,
    string Name,
    string Description,
    int SongCount);

public sealed record SmartPlaylistDetails(
    string Id,
    string Name,
    string Description,
    Song[] Songs);

/// <summary>A song in the annual recap with the numbers that put it there.</summary>
public sealed record RecapSong(Song Song, int PlayCount, int ListeningSeconds);

public sealed record RecapArtist(string Name, int PlayCount, int ListeningSeconds);

public sealed record RecapGenre(string Name, int PlayCount);

/// <summary>Everything a listener played in one calendar year (UTC).</summary>
public sealed record YearRecap(
    int Year,
    int TotalPlays,
    int CompletedPlays,
    int ListeningSeconds,
    int UniqueSongs,
    int UniqueArtists,
    int[] MonthlyPlays,
    RecapSong[] TopSongs,
    RecapArtist[] TopArtists,
    RecapGenre[] TopGenres);
