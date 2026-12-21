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
    int SongCount,
    bool Custom = false,
    SmartPlaylistRules? Rules = null);

public sealed record SmartPlaylistDetails(
    string Id,
    string Name,
    string Description,
    Song[] Songs,
    bool Custom = false,
    SmartPlaylistRules? Rules = null);

/// <summary>The rule set of a listener-defined smart playlist. Empty lists mean no restriction.</summary>
public sealed record SmartPlaylistRules(
    IReadOnlyList<string>? Genres = null,
    IReadOnlyList<string>? Origins = null,
    IReadOnlyList<string>? Artists = null,
    int? YearFrom = null,
    int? YearTo = null,
    int? MinRating = null,
    bool LikedOnly = false,
    bool UnplayedOnly = false,
    string? Sort = null);

public sealed record UserSmartPlaylistRequest(
    string? Name,
    SmartPlaylistRules? Rules);

/// <summary>A genre, language or artist facet the taste picker can offer.</summary>
public sealed record TasteFacet(string Id, string Label, int SongCount);

public sealed record TasteArtistFacet(string Name, int SongCount);

/// <summary>The listener's chosen allow-lists; empty lists mean everything is welcome.</summary>
public sealed record TasteProfile(
    bool Configured,
    string[] Genres,
    string[] Origins,
    string[] Artists,
    TasteFacet[] AvailableGenres,
    TasteFacet[] AvailableOrigins,
    TasteArtistFacet[] AvailableArtists);

public sealed record UpdateTasteProfileRequest(
    IReadOnlyList<string>? Genres,
    IReadOnlyList<string>? Origins,
    IReadOnlyList<string>? Artists);

/// <summary>One automatically built collection that changes once a day.</summary>
public sealed record DailyMix(
    string Id,
    string Title,
    string Subtitle,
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
