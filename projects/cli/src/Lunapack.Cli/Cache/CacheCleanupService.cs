using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal sealed class CacheCleanupService(
    IFileSystem fileSystem,
    CacheInventoryService inventoryService,
    ICacheEntryRemover remover
)
{
    public CacheCleanupResult Remove(CacheCleanupSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var removed = new List<CacheEntry>();
        var active = new List<CacheEntry>();
        var changed = new List<CacheEntry>();
        var failures = new List<CacheCleanupFailure>();
        foreach (var entry in selection.Entries)
        {
            using var leaseAttempt = CacheEntryLease.TryAcquire(
                fileSystem,
                entry.Location,
                entry.CoordinatedPath,
                createIfMissing: true
            );
            if (leaseAttempt.Status is CacheEntryLeaseStatus.Active)
            {
                active.Add(entry);
                continue;
            }

            if (
                leaseAttempt.Status is not CacheEntryLeaseStatus.Acquired
                || leaseAttempt.Lease is null
            )
            {
                failures.Add(
                    new(entry, leaseAttempt.Error ?? "The cache entry lease could not be acquired.")
                );
                continue;
            }

            var validated = CachePathGuard.ValidateEntry(
                fileSystem,
                entry.Location.Root,
                entry.Path
            );
            if (validated.Value is not { } entryPath)
            {
                failures.Add(new(entry, validated.Error ?? "The cache entry path is invalid."));
                continue;
            }

            if (!fileSystem.File.Exists(entryPath) && !fileSystem.Directory.Exists(entryPath))
            {
                changed.Add(entry);
                continue;
            }

            var refreshed = inventoryService.RefreshEntry(entry);
            if (refreshed.Value is not { } current)
            {
                failures.Add(
                    new(entry, refreshed.Error ?? "The cache entry could not be re-inspected.")
                );
                continue;
            }

            var changedAfterPreview =
                current.SizeBytes != entry.SizeBytes
                || current.LastWriteTimeUtc != entry.LastWriteTimeUtc;
            var tooRecentForPrune =
                selection.MinimumAgeDays is { } minimumAgeDays
                && current.Age.TotalDays < minimumAgeDays;
            if (changedAfterPreview || tooRecentForPrune)
            {
                changed.Add(entry);
                continue;
            }

            var removedEntry = remover.Remove(entry.Location, entryPath);
            if (removedEntry.Value is true)
            {
                removed.Add(entry);
            }
            else if (!removedEntry.IsSuccess)
            {
                failures.Add(
                    new(entry, removedEntry.Error ?? "The cache entry could not be removed.")
                );
            }
        }

        return new(removed, active, changed, failures);
    }
}
