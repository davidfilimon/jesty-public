namespace Jesty.Music.Api.Contracts;

/// <summary>
/// Asks for tracks to continue playback with once a queue runs out. `Exclude`
/// holds the songs already in the queue, so the radio does not repeat them.
/// `SeedSongId` is the track the queue started from: its genre and sound lead the
/// next picks, along with the tracks this listener usually plays after it.
/// `Filters` are the Home controls, applied here too so the radio keeps the mix
/// the listener picked.
/// </summary>
public sealed record RadioRequest(
    IReadOnlyList<Guid>? Exclude = null,
    int Count = 12,
    Guid? SeedSongId = null,
    RecommendationFilters? Filters = null,
    // When the client started the station. The first radio request can reach the
    // server before the seed's play row, so the DB alone cannot tell a new
    // station from an old one.
    DateTimeOffset? StationStartedAt = null);

/// <summary>
/// Optional controls for the Home shelves. The preset shapes which tracks are
/// eligible; familiarity slides between discovery and the listener's habits.
/// </summary>
public sealed record RecommendationFilters(
    string? Preset = null,
    double? Familiarity = null,
    bool HideRecent = false,
    bool LikedArtistsOnly = false,
    string? Genre = null,
    int? YearFrom = null,
    int? YearTo = null,
    double? Energy = null,
    double? Valence = null,
    /// <summary>An origin group such as "romanian" or "latin", or an ISO country
    /// code that is folded into its group. Groups countries by shared language.</summary>
    string? Origin = null,
    /// <summary>Radio only: keep the queue strictly on the seed's genre and scene
    /// until those tracks run out.</summary>
    bool SameType = false);

/// <summary>"more" asks for more like this track; "less" hides it and its neighbours.</summary>
public sealed record RecommendationFeedbackRequest(Guid SongId, string? Kind);

/// <summary>The artist to block from the Home shelf and the radio.</summary>
public sealed record BlockArtistRequest(string? Artist);
