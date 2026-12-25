namespace Jesty.Music.Api.Contracts;

/// <summary>Server capabilities for the local AI Radio DJ.</summary>
public sealed record RadioDjStatusResponse(
    bool Enabled,
    bool TtsConfigured,
    bool LlmConfigured,
    bool Ready,
    bool TtsReachable,
    bool LlmReachable,
    string StationName);

/// <summary>Admin-facing Radio DJ server configuration.</summary>
public sealed record AdminRadioDjSettingsResponse(
    bool Enabled,
    string StationName,
    string Voice,
    string Style,
    bool TtsConfigured,
    bool LlmConfigured);

/// <summary>Admin update payload for server-wide Radio DJ settings.</summary>
public sealed record AdminRadioDjSettingsUpdate(
    bool? Enabled,
    string? StationName,
    string? Voice,
    string? Style);

/// <summary>Request to generate a spoken DJ transition into the next queued track.</summary>
public sealed record RadioDjIntroRequest(
    Guid NextSongId,
    Guid? PreviousSongId,
    string? Voice,
    int? LocalHour);

/// <summary>Request to preview the DJ voice.</summary>
public sealed record RadioDjPreviewRequest(
    string? Voice,
    int? LocalHour);

/// <summary>The signed-in listener's optional custom Radio DJ voice.</summary>
public sealed record RadioDjUserVoiceStatus(
    bool HasCustomVoice,
    bool UseCustomVoice,
    string? RefText,
    double? DurationSeconds,
    DateTimeOffset? UpdatedAt);

/// <summary>Switch between the server's default host voice and the listener's upload.</summary>
public sealed record UpdateRadioDjVoicePreferenceRequest(bool UseCustom);

/// <summary>Generated DJ script and optional server-synthesised audio clip reference.</summary>
public sealed record RadioDjIntroResponse(
    string Script,
    string Voice,
    string VoiceLabel,
    bool UsedLlm,
    bool HasAudio,
    Guid? ClipId,
    string? AudioUrl);
