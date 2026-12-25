using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.ManagedFiles;

namespace Lunapack.Cli.Packs.Planning;

internal static class PackPlanFileJsonMapper
{
    private const string Preserved = "preserved";
    private const string Unmodified = "none";

    public static IReadOnlyList<CliJsonPackPlanResult.PlannedFile> MapFiles(PackUpdatePlan plan) =>
        Sort(
            plan.Actions.Select(MapAction)
                .Concat(
                    plan.SkippedExistingTargets.Select(target =>
                        Create(target, null, "skip", Preserved)
                    )
                )
                .Concat(
                    plan.KeptLocalChanges.Select(file =>
                        Create(file.TargetPathRelativeToProject, file.Owner, "keep", Preserved)
                    )
                )
        );

    public static IReadOnlyList<CliJsonPackPlanResult.PlannedFile> MapRemovals(
        IReadOnlyList<PlannedManagedFileRemoval> files
    ) =>
        Sort(
            files.Select(file =>
                Create(
                    file.ManagedFile.TargetPath,
                    file.Owner,
                    file.Action switch
                    {
                        ManagedFileRemovalAction.Delete => "delete",
                        ManagedFileRemovalAction.RemoveSection => "remove-section",
                        ManagedFileRemovalAction.Retain => "retain",
                        ManagedFileRemovalAction.Forget => "forget",
                        _ => throw new ArgumentOutOfRangeException(nameof(files)),
                    },
                    file.WasModified ? Preserved : Unmodified
                )
            )
        );

    public static IReadOnlyList<CliJsonPackPlanResult.Remapping> MapRemappings(
        IReadOnlyList<ManagedFileRemapping> remappings
    ) =>
        [
            .. remappings
                .Select(remapping => new CliJsonPackPlanResult.Remapping(
                    remapping.PackId,
                    ProjectPath.Normalize(remapping.DeclaredTarget),
                    string.Equals(
                        remapping.EffectiveTarget,
                        ManagedFileTargetRemapping.IgnoreTarget,
                        StringComparison.Ordinal
                    )
                        ? null
                        : ProjectPath.Normalize(remapping.EffectiveTarget),
                    remapping.Origin switch
                    {
                        ManagedFileRemappingOrigin.Command => "command",
                        ManagedFileRemappingOrigin.Pack => "pack",
                        ManagedFileRemappingOrigin.Project => "project",
                        ManagedFileRemappingOrigin.Composite => "composite",
                        ManagedFileRemappingOrigin.Lock => "lock",
                        _ => throw new ArgumentOutOfRangeException(nameof(remappings)),
                    }
                ))
                .OrderBy(remapping => remapping.PackId, StringComparer.Ordinal)
                .ThenBy(remapping => remapping.DeclaredTargetPath, StringComparer.Ordinal),
        ];

    internal static string MapLocalChange(LocalFileChange change) =>
        change switch
        {
            LocalFileChange.None => Unmodified,
            LocalFileChange.Overwritten => "overwritten",
            LocalFileChange.Deleted => "deleted",
            LocalFileChange.Merged => "merged",
            LocalFileChange.BackedUp => "backed-up",
            LocalFileChange.Preserved => Preserved,
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

    private static CliJsonPackPlanResult.PlannedFile MapAction(PlannedPackUpdateAction action)
    {
        var (kind, owner) = action switch
        {
            CreateManagedFileUpdateAction create => ("create", GetOwner(create.ManagedFile)),
            CopyManagedFileUpdateAction copy => ("overwrite", GetOwner(copy.ManagedFile)),
            BackupAndCopyManagedFileUpdateAction backup => (
                "backup-and-overwrite",
                GetOwner(backup.ManagedFile)
            ),
            MergeJsonManagedFileUpdateAction merge => ("merge-json", GetOwner(merge.ManagedFile)),
            MergeLinesManagedFileUpdateAction merge => ("merge-lines", GetOwner(merge.ManagedFile)),
            MergeSectionManagedFileUpdateAction merge => (
                "merge-section",
                GetOwner(merge.ManagedFile)
            ),
            SkipManagedFileUpdateAction skip => ("skip", GetOwner(skip.ManagedFile)),
            DeleteManagedFileUpdateAction delete => ("delete", delete.PreviousOwner),
            PreserveManagedFileUpdateAction preserve => ("preserve", preserve.PreviousOwner),
            WriteManagedRootFileUpdateAction write => ("write", write.Owner),
            _ => throw new ArgumentOutOfRangeException(
                nameof(action),
                action.GetType().Name,
                "Unsupported planned pack update action."
            ),
        };
        return Create(
            action.TargetPathRelativeToProject,
            owner,
            kind,
            MapLocalChange(action.LocalChange)
        ) with
        {
            PreviousTargetPath = action.PreviousTargetPath is { } previous
                ? ProjectPath.Normalize(previous)
                : null,
            BackupPath = action is BackupAndCopyManagedFileUpdateAction { BackupPath: var path }
                ? GetRelativeBackupPath(action, path)
                : null,
        };
    }

    /// <summary>
    /// Replaces the absolute target path that a backup path starts with.
    /// </summary>
    private static string GetRelativeBackupPath(
        PlannedPackUpdateAction action,
        string backupPath
    ) =>
        ProjectPath.Normalize(
            $"{action.TargetPathRelativeToProject}{backupPath[action.TargetPath.Length..]}"
        );

    private static ManagedRootOwner GetOwner(PlannedManagedFile file) =>
        new(ManagedRootKind.Pack, file.Pack.Manifest.Id, file.Pack.Manifest.Version);

    private static CliJsonPackPlanResult.PlannedFile Create(
        string targetPath,
        ManagedRootOwner? owner,
        string action,
        string localModification
    ) =>
        new(
            ProjectPath.Normalize(targetPath),
            null,
            owner is null ? null : CliJsonOwner.Create(owner),
            action,
            localModification,
            null
        );

    private static IReadOnlyList<CliJsonPackPlanResult.PlannedFile> Sort(
        IEnumerable<CliJsonPackPlanResult.PlannedFile> files
    ) =>
        [
            .. files
                .OrderBy(file => file.TargetPath, StringComparer.Ordinal)
                .ThenBy(file => file.Owner?.Name, StringComparer.Ordinal),
        ];
}
