namespace Lunapack.Cli.Cache;

internal sealed record CacheCleanupSelection(
    IReadOnlyList<CacheEntry> Entries,
    int ActiveEntryCount,
    int? MinimumAgeDays = null
)
{
    public long SizeBytes => Entries.Sum(entry => entry.SizeBytes);
}
