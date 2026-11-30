namespace Lunapack.Cli.Cache;

internal sealed record CacheCleanupResult(
    IReadOnlyList<CacheEntry> RemovedEntries,
    IReadOnlyList<CacheEntry> ActiveEntries,
    IReadOnlyList<CacheCleanupFailure> Failures
)
{
    public bool IsSuccess => Failures.Count == 0;
}
