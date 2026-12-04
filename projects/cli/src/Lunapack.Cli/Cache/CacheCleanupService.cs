using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;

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
            var result = RemoveEntry(entry, selection.MinimumAgeDays);
            if (!result.IsSuccess)
            {
                failures.Add(new(entry, result.Error ?? "The cache entry could not be removed."));
                continue;
            }

            switch (result.Value)
            {
                case CacheEntryRemovalStatus.Removed:
                    removed.Add(entry);
                    break;
                case CacheEntryRemovalStatus.Active:
                    active.Add(entry);
                    break;
                case CacheEntryRemovalStatus.Changed:
                    changed.Add(entry);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unsupported cache entry removal status '{result.Value}'."
                    );
            }
        }

        return new(removed, active, changed, failures);
    }

    private ManifestOperationResult<CacheEntryRemovalStatus> RemoveEntry(
        CacheEntry entry,
        int? minimumAgeDays
    )
    {
        using var leaseAttempt = CacheEntryLease.TryAcquire(
            fileSystem,
            entry.Location,
            entry.CoordinatedPath,
            createIfMissing: true
        );
        if (leaseAttempt.Status is CacheEntryLeaseStatus.Active)
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Success(
                CacheEntryRemovalStatus.Active
            );
        }

        if (leaseAttempt.Status is not CacheEntryLeaseStatus.Acquired || leaseAttempt.Lease is null)
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Failure(
                leaseAttempt.Error ?? "The cache entry lease could not be acquired."
            );
        }

        var validated = CachePathGuard.ValidateEntry(
            fileSystem,
            entry.Location.Root,
            entry.Path,
            entry.Location.RejectRootAliases
        );
        if (validated.Value is not { } entryPath)
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Failure(
                validated.Error ?? "The cache entry path is invalid."
            );
        }

        if (!fileSystem.File.Exists(entryPath) && !fileSystem.Directory.Exists(entryPath))
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Success(
                CacheEntryRemovalStatus.Changed
            );
        }

        var refreshed = inventoryService.RefreshEntry(entry);
        if (refreshed.Value is not { } current)
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Failure(
                refreshed.Error ?? "The cache entry could not be re-inspected."
            );
        }

        var changedAfterPreview =
            current.SizeBytes != entry.SizeBytes
            || current.LastWriteTimeUtc != entry.LastWriteTimeUtc
            || !Equals(current.PackContentInspection, entry.PackContentInspection);
        var tooRecentForPrune = minimumAgeDays is { } days && current.Age.TotalDays < days;
        if (changedAfterPreview || tooRecentForPrune)
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Success(
                CacheEntryRemovalStatus.Changed
            );
        }

        var removedEntry = remover.Remove(entry.Location, entryPath);
        if (removedEntry.Value is true)
        {
            return ManifestOperationResult<CacheEntryRemovalStatus>.Success(
                CacheEntryRemovalStatus.Removed
            );
        }

        return removedEntry.IsSuccess
            ? ManifestOperationResult<CacheEntryRemovalStatus>.Success(
                CacheEntryRemovalStatus.Changed
            )
            : ManifestOperationResult<CacheEntryRemovalStatus>.Failure(
                removedEntry.Error ?? "The cache entry could not be removed."
            );
    }
}
