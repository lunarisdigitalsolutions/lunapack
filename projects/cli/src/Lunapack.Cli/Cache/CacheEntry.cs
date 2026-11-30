namespace Lunapack.Cli.Cache;

internal sealed record CacheEntry(
    CacheLocation Location,
    string Path,
    long SizeBytes,
    DateTimeOffset LastWriteTimeUtc,
    TimeSpan Age,
    bool IsActive
);
