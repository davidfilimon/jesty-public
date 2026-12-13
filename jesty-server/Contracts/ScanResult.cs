namespace Jesty.Music.Api.Contracts;

public sealed record ScanResult(
    int DiscoveredCount,
    int AddedCount,
    int UpdatedCount,
    int RemovedCount);
