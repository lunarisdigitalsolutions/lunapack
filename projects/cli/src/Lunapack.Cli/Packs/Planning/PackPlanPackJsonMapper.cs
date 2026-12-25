using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

internal static class PackPlanPackJsonMapper
{
    /// <summary>
    /// Lists the packs that an install adds. An install plan does not contain the other installed
    /// packs, so the entries that mark them as removed do not count.
    /// </summary>
    public static IReadOnlyList<CliJsonPackPlanResult.PlannedPack> MapInstall(
        PackPlanTrace trace,
        IReadOnlyList<PackLifecyclePlan.Entry> changes
    ) => Complete(trace, changes.Where(change => change.IncomingPack is not null).Select(MapEntry));

    public static IReadOnlyList<CliJsonPackPlanResult.PlannedPack> MapUpdate(
        PackPlanTrace trace,
        IReadOnlyList<PackLifecyclePlan.Entry> changes,
        bool isRejected
    ) =>
        Complete(
            trace,
            changes.Count > 0 || isRejected ? changes.Select(MapEntry) : MapUnchanged(trace.State)
        );

    public static IReadOnlyList<CliJsonPackPlanResult.PlannedPack> MapUninstall(
        PackPlanTrace trace,
        PackReference requested
    )
    {
        var rootId = PackRenameMigrator.Translate(requested, trace.State?.Renames ?? []).Id;
        var packs = trace.RemovedPacks.Select(pack => new CliJsonPackPlanResult.PlannedPack(
            pack.Id,
            null,
            "remove",
            pack.Version,
            null,
            string.Equals(pack.Id, rootId, StringComparison.Ordinal)
        ));
        if (trace.KeptDependency is { } dependency)
        {
            packs = packs.Append(
                new CliJsonPackPlanResult.PlannedPack(
                    dependency.Id,
                    null,
                    "keep-as-dependency",
                    dependency.Version,
                    dependency.Version,
                    true
                )
            );
        }

        return Complete(trace, packs);
    }

    private static CliJsonPackPlanResult.PlannedPack MapEntry(PackLifecyclePlan.Entry entry) =>
        new(
            entry.IncomingPack?.Manifest.Id
                ?? entry.PreviousPack?.Id
                ?? throw new InvalidOperationException("A pack change must name a pack."),
            null,
            entry.Kind switch
            {
                PackLifecyclePlan.ChangeKind.Install => "install",
                PackLifecyclePlan.ChangeKind.Update => "update",
                PackLifecyclePlan.ChangeKind.Unchanged => "unchanged",
                PackLifecyclePlan.ChangeKind.Removed => "remove",
                _ => throw new ArgumentOutOfRangeException(nameof(entry)),
            },
            entry.PreviousPack?.Version,
            entry.IncomingPack?.Manifest.Version,
            entry.IsDirectRoot
        );

    private static IEnumerable<CliJsonPackPlanResult.PlannedPack> MapUnchanged(
        ProjectState? state
    ) =>
        (state?.LockFile.Packs ?? []).Select(pack => new CliJsonPackPlanResult.PlannedPack(
            pack.Id,
            null,
            "unchanged",
            pack.Version,
            pack.Version,
            IsRequested(state, pack.Id)
        ));

    /// <summary>
    /// Adds renames, which every lifecycle command saves for all installed packs, and sorts.
    /// </summary>
    private static List<CliJsonPackPlanResult.PlannedPack> Complete(
        PackPlanTrace trace,
        IEnumerable<CliJsonPackPlanResult.PlannedPack> packs
    )
    {
        var renames = trace.State?.Renames ?? [];
        var changed = packs.Select(pack => ApplyRename(pack, renames)).ToList();
        var listedIds = changed.Select(pack => pack.Id).ToHashSet(StringComparer.Ordinal);
        changed.AddRange(
            renames
                .Where(rename =>
                    trace.State?.LockFile.Packs.Exists(pack =>
                        string.Equals(pack.Id, rename.NewId, StringComparison.Ordinal)
                    )
                        is true
                    && listedIds.Add(rename.NewId)
                )
                .Select(rename => new CliJsonPackPlanResult.PlannedPack(
                    rename.NewId,
                    rename.OldId,
                    "rename",
                    rename.Version,
                    rename.Version,
                    IsRequested(trace.State, rename.NewId)
                ))
        );
        return [.. changed.OrderBy(pack => pack.Id, StringComparer.Ordinal)];
    }

    private static CliJsonPackPlanResult.PlannedPack ApplyRename(
        CliJsonPackPlanResult.PlannedPack pack,
        IReadOnlyList<PackRename> renames
    ) =>
        renames.FirstOrDefault(rename =>
            string.Equals(rename.NewId, pack.Id, StringComparison.Ordinal)
        )
            is { } rename
            ? pack with
            {
                PreviousId = rename.OldId,
                Change = string.Equals(pack.Change, "unchanged", StringComparison.Ordinal)
                    ? "rename"
                    : pack.Change,
            }
            : pack;

    private static bool IsRequested(ProjectState? state, string packId) =>
        state?.Configuration.Packs.Exists(root =>
            string.Equals(root.Id, packId, StringComparison.Ordinal)
        )
            is true;
}
