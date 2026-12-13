namespace Jesty.Music.Api.Contracts;

/// <summary>
/// Context sent when a track starts playing. Everything is optional so an older
/// client can post nothing and still count the play.
/// </summary>
/// <param name="SessionId">Groups the tracks played in one sitting.</param>
/// <param name="Source">home, library, liked, playlist, album, profile or search.</param>
/// <param name="SourceId">The playlist or collection the play started from.</param>
/// <param name="RecommendationReason">The reason the listener was shown, when this came from a recommendation.</param>
/// <param name="RecommendationRank">Zero-based position in the shelf that was shown.</param>
/// <param name="Device">web, desktop or ios.</param>
public sealed record PlayStartRequest(
    Guid? SessionId = null,
    string? Source = null,
    Guid? SourceId = null,
    string? RecommendationReason = null,
    int? RecommendationRank = null,
    string? Device = null);

/// <summary>
/// What happened to a play, sent when the track ends, is skipped or the app
/// closes. Without it the row only records that playback started.
/// </summary>
/// <param name="SessionId">Same value as the start, so the right row is completed.</param>
/// <param name="ListenedSeconds">Seconds actually heard, not the final position after a seek.</param>
/// <param name="Completed">Whether the track was listened to past the completion threshold.</param>
/// <param name="Skipped">Whether the listener moved on before that threshold.</param>
public sealed record PlayResultRequest(
    Guid? SessionId = null,
    int ListenedSeconds = 0,
    bool Completed = false,
    bool Skipped = false);
