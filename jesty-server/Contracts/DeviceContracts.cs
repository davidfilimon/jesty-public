namespace Jesty.Music.Api.Contracts;

/// <summary>One signed-in client of the account, as shown in the device menu.</summary>
public sealed record DeviceInfo(
    string ClientId,
    string? Name,
    Guid? SongId,
    string? SongTitle,
    string? SongArtist,
    string? RadioName,
    bool IsPlaying,
    DateTimeOffset LastSeenAt,
    bool CanTransfer);

/// <summary>
/// A one-shot instruction delivered to a device on its next poll: play a track at
/// a position, or pause. The server keeps only the newest command per device.
/// </summary>
public sealed record DeviceCommand(
    string Type,
    Guid? SongId,
    double? PositionSeconds);

public sealed record DevicesResponse(
    IReadOnlyList<DeviceInfo> Devices,
    string? ActiveClientId,
    bool ShouldPause,
    DeviceCommand? Command);

public sealed record DeviceTransferRequest(
    string TargetClientId,
    Guid? SongId = null,
    double? PositionSeconds = null,
    bool IsPlaying = true);
