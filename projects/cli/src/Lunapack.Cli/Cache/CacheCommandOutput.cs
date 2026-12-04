using System.Globalization;
using Lunapack.Cli.Application;
using Lunapack.Cli.Cache.PackContent;

namespace Lunapack.Cli.Cache;

internal sealed class CacheCommandOutput(CliConsole console)
{
    public void WriteInventory(CacheInventory inventory, CacheCleanupSelection? selection = null)
    {
        var selected = selection?.Entries.ToHashSet();
        foreach (var location in inventory.Locations)
        {
            var state = location.Exists ? "available" : "absent";
            console.Info(
                $"{GetLocationName(location.Location.Kind)} [{state}]: {location.Location.Root}"
            );
            console.Info(
                $"  {location.Entries.Count} entries, {FormatBytes(location.SizeBytes)}, {location.UnmanagedCount} unmanaged"
            );
            foreach (var entry in location.Entries)
            {
                var entryState =
                    entry.IsActive ? "active"
                    : selected is null ? "inactive"
                    : selected.Contains(entry) ? "selected"
                    : "not selected";
                var packContent = entry.PackContentInspection is { } inspection
                    ? $", provider={inspection.Provider}, identity={inspection.Identity ?? "unknown"}, format={inspection.FormatVersion?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}, validation={FormatValidationState(inspection.ValidationState)}"
                    : string.Empty;
                console.Info(
                    $"  [{entryState}] {entry.Path} ({FormatBytes(entry.SizeBytes)}, {FormatAge(entry.Age)} old{packContent})"
                );
            }

            foreach (var error in location.Errors)
            {
                console.Error($"Cache inspection failed: {error}");
            }
        }
    }

    public void WriteCleanupResult(CacheCleanupResult result)
    {
        foreach (var entry in result.RemovedEntries)
        {
            console.Success($"Removed {entry.Path}");
        }

        foreach (var entry in result.ActiveEntries)
        {
            console.Warning($"Skipped active cache entry: {entry.Path}");
        }

        foreach (var entry in result.ChangedEntries)
        {
            console.Warning($"Skipped changed cache entry: {entry.Path}");
        }

        foreach (var failure in result.Failures)
        {
            console.Error($"Unable to remove '{failure.Entry.Path}': {failure.Error}");
        }

        console.Info(
            $"Cache cleanup complete: {result.RemovedEntries.Count} removed, {result.ActiveEntries.Count} active, {result.ChangedEntries.Count} changed, {result.Failures.Count} failed."
        );
    }

    public static string FormatBytes(long byteCount)
    {
        if (byteCount < 1024)
        {
            return $"{byteCount} B";
        }

        const double kibibyte = 1024;
        const double mebibyte = kibibyte * 1024;
        const double gibibyte = mebibyte * 1024;
        return byteCount switch
        {
            < (long)mebibyte => $"{byteCount / kibibyte:0.0} KiB",
            < (long)gibibyte => $"{byteCount / mebibyte:0.0} MiB",
            _ => $"{byteCount / gibibyte:0.0} GiB",
        };
    }

    public static string FormatAge(TimeSpan age)
    {
        if (age.TotalDays >= 1)
        {
            return $"{Math.Floor(age.TotalDays):0}d {age.Hours}h";
        }

        if (age.TotalHours >= 1)
        {
            return $"{Math.Floor(age.TotalHours):0}h";
        }

        if (age.TotalMinutes >= 1)
        {
            return $"{Math.Floor(age.TotalMinutes):0}m";
        }

        return $"{Math.Floor(age.TotalSeconds):0}s";
    }

    private static string FormatValidationState(PackContentCacheValidationState state) =>
        state switch
        {
            PackContentCacheValidationState.ResourceLimit => "resource-limit",
            _ => state.ToString().ToLowerInvariant(),
        };

    private static string GetLocationName(CacheLocationKind kind) =>
        CacheLocationDefinitions.Default.Get(kind).DisplayName;
}
