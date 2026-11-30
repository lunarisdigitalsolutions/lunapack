namespace Lunapack.Cli.Cache;

internal sealed record CacheCleanupSelection(
    IReadOnlyList<CacheEntry> Entries,
    int ActiveEntryCount
)
{
    public long SizeBytes => Entries.Sum(entry => entry.SizeBytes);
}
