using Lunapack.Cli.Cache.PackContent;

namespace Lunapack.Cli.Cache;

internal sealed record CacheEntry(
    CacheLocation Location,
    string Path,
    long SizeBytes,
    DateTimeOffset LastWriteTimeUtc,
    TimeSpan Age,
    bool IsActive,
    string? LeasePath = null,
    PackContentCacheEntryInspection? PackContentInspection = null
)
{
    public string CoordinatedPath => LeasePath ?? Path;
}
