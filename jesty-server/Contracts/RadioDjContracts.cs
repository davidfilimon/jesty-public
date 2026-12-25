namespace Jesty.Music.Api.Contracts;

/// <summary>One selectable Radio DJ persona offered in the listener settings.</summary>
public sealed record RadioDjVoiceProfile(
    string Id,
    string Label,
    string StationTag,
    string Description,
    string SampleLine);

/// <summary>Server and per-account capabilities for the AI Radio DJ.</summary>
public sealed record RadioDjStatusResponse(
    bool Enabled,
    string? Provider,
    bool TtsConfigured,
    bool PersonalKeyConfigured,
    bool ServerKeyConfigured,
    bool LlmConfigured,
    string StationName,
    IReadOnlyList<RadioDjVoiceProfile> Voices);

/// <summary>Listener update payload for saving or removing their own Gemini API key.</summary>
public sealed record UpdatePersonalRadioDjKeyRequest(string? GeminiApiKey);

/// <summary>Admin-facing Radio DJ configuration (never returns the raw API key).</summary>
public sealed record AdminRadioDjSettingsResponse(
    bool Enabled,
    bool GeminiConfigured,
    string GeminiModel,
    string StationName,
    bool LocalTtsConfigured,
    bool LlmConfigured);

/// <summary>Admin update payload for server-wide Radio DJ settings.</summary>
public sealed record AdminRadioDjSettingsUpdate(
    bool? Enabled,
    string? GeminiApiKey,
    bool ClearGeminiApiKey,
    string? GeminiModel,
    string? StationName);

/// <summary>Request to generate a spoken DJ transition into the next queued track.</summary>
public sealed record RadioDjIntroRequest(
    Guid NextSongId,
    Guid? PreviousSongId,
    string? Voice,
    int? LocalHour);

/// <summary>Request to preview a DJ voice in settings.</summary>
public sealed record RadioDjPreviewRequest(
    string? Voice,
    int? LocalHour);

/// <summary>Generated DJ script and optional server-synthesised audio clip reference.</summary>
public sealed record RadioDjIntroResponse(
    string Script,
    string Voice,
    string VoiceLabel,
    bool UsedLlm,
    bool HasAudio,
    Guid? ClipId,
    string? AudioUrl);
