namespace Jesty.Music.Api.Contracts;

/// <summary>
/// One internet radio station from the public Radio Browser directory. Nothing is
/// persisted: the client streams <see cref="StreamUrl"/> directly.
/// </summary>
public sealed record RadioStation(
    string Id,
    string Name,
    string StreamUrl,
    string? Favicon,
    string? Tags,
    string? Country,
    string? CountryCode,
    string? Language,
    int Bitrate,
    string? Codec,
    bool Hls);

/// <summary>A country offered in the radio search filters.</summary>
public sealed record RadioCountry(string Code, string Name, int StationCount);
