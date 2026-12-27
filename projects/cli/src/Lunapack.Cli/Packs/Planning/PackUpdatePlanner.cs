using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

internal sealed class PackUpdatePlanner(IFileSystem fileSystem)
{
    public ManifestOperationResult<PackUpdatePlan> Plan(
        string projectDirectory,
        ProjectLockFile previousLockFile,
        PackInstallationPlan installationPlan,
        bool removeUnplannedManagedFiles = true,
        bool removeModified = false
    )
    {
        var previousTargets = CreatePreviousTargetMap(previousLockFile);
        if (previousTargets.Value is not { } previousTargetMap)
        {
            return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                previousTargets,
                "Unable to read lock-file ownership."
            );
        }

        var plannedTargets = CreatePlannedTargetMap(installationPlan);
        if (plannedTargets.Value is null)
        {
            return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                plannedTargets,
                "Unable to read planned target ownership."
            );
        }

        var commandRemappedTargets = installationPlan
            .Remappings.Where(remapping => remapping.Origin == ManagedFileRemappingOrigin.Command)
            .Select(remapping => new PackTargetKey(
                remapping.PackId,
                ProjectPath.Normalize(remapping.DeclaredTarget)
            ))
            .ToHashSet();
        var localChanges = new LocalFileChangeTracker(
            fileSystem,
            previousTargetMap.Values.Select(target => target.ManagedFile)
        );

        var updateActions = CreateActions(
            projectDirectory,
            previousTargetMap,
            installationPlan.ManagedFiles,
            installationPlan.IgnoredDeclaredTargets,
            commandRemappedTargets,
            localChanges,
            removeUnplannedManagedFiles,
            removeModified
        );
        if (updateActions.Value is not { } actions)
        {
            return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                updateActions,
                "Unable to plan managed-file updates."
            );
        }

        return ManifestOperationResult<PackUpdatePlan>.Success(
            new PackUpdatePlan(actions)
            {
                KeptLocalChanges = localChanges.KeptFiles,
                Remappings = CreateEffectiveRemappings(previousTargetMap, installationPlan),
                SkippedExistingTargets = installationPlan.SkippedExistingTargets,
            }
        );
    }

    private static IReadOnlyList<ManagedFileRemapping> CreateEffectiveRemappings(
        IReadOnlyDictionary<PackTargetKey, PreviousManagedTarget> previousTargets,
        PackInstallationPlan installationPlan
    )
    {
        var remappings = installationPlan.Remappings.ToDictionary(remapping => new PackTargetKey(
            remapping.PackId,
            ProjectPath.Normalize(remapping.DeclaredTarget)
        ));
        foreach (var managedFile in installationPlan.ManagedFiles)
        {
            var declaredTarget = ProjectPath.Normalize(managedFile.DeclaredTargetPath);
            var key = new PackTargetKey(managedFile.Pack.Manifest.Id, declaredTarget);
            if (
                remappings.TryGetValue(key, out var configuredRemapping)
                && configuredRemapping.Origin == ManagedFileRemappingOrigin.Command
            )
            {
                continue;
            }

            if (!previousTargets.TryGetValue(key, out var previousTarget))
            {
                continue;
            }

            var lockedTarget = ProjectPath.Normalize(previousTarget.ManagedFile.TargetPath);
            if (string.Equals(declaredTarget, lockedTarget, StringComparison.Ordinal))
            {
                remappings.Remove(key);
                continue;
            }

            remappings[key] = new ManagedFileRemapping(
                managedFile.Pack.Manifest.Id,
                declaredTarget,
                lockedTarget,
                ManagedFileRemappingOrigin.Lock
            );
        }

        return
        [
            .. remappings
                .Values.OrderBy(remapping => remapping.PackId, StringComparer.Ordinal)
                .ThenBy(remapping => remapping.DeclaredTarget, StringComparer.Ordinal),
        ];
    }

    private ManifestOperationResult<List<PlannedPackUpdateAction>> CreateActions(
        string projectDirectory,
        Dictionary<PackTargetKey, PreviousManagedTarget> previousTargetMap,
        IReadOnlyList<PlannedManagedFile> plannedManagedFiles,
        IReadOnlySet<string> ignoredDeclaredTargets,
        IReadOnlySet<PackTargetKey> commandRemappedTargets,
        LocalFileChangeTracker localChanges,
        bool removeUnplannedManagedFiles,
        bool removeModified
    )
    {
        var actions = new List<PlannedPackUpdateAction>();
        var plannedResultingContents = new Dictionary<string, byte[]>(
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );

        var plannedUpdates = PlanManagedFileUpdates(
            projectDirectory,
            previousTargetMap,
            plannedManagedFiles,
            actions,
            plannedResultingContents,
            commandRemappedTargets,
            localChanges
        );
        if (!plannedUpdates.IsSuccess)
        {
            return ManifestOperationResult<List<PlannedPackUpdateAction>>.FailureFrom(
                plannedUpdates,
                "Unable to plan managed-file update."
            );
        }

        if (removeUnplannedManagedFiles)
        {
            var plannedRemovals = PlanManagedFileRemovals(
                projectDirectory,
                previousTargetMap,
                plannedManagedFiles,
                ignoredDeclaredTargets,
                commandRemappedTargets,
                actions,
                removeModified
            );
            if (!plannedRemovals.IsSuccess)
            {
                return ManifestOperationResult<List<PlannedPackUpdateAction>>.FailureFrom(
                    plannedRemovals,
                    "Unable to plan managed-file removals."
                );
            }
        }

        return ManifestOperationResult<List<PlannedPackUpdateAction>>.Success(actions);
    }

    private ManifestOperationResult<bool> PlanManagedFileUpdates(
        string projectDirectory,
        Dictionary<PackTargetKey, PreviousManagedTarget> previousTargetMap,
        IReadOnlyList<PlannedManagedFile> plannedManagedFiles,
        List<PlannedPackUpdateAction> actions,
        Dictionary<string, byte[]> plannedResultingContents,
        IReadOnlySet<PackTargetKey> commandRemappedTargets,
        LocalFileChangeTracker localChanges
    )
    {
        foreach (var managedFile in plannedManagedFiles)
        {
            var plannedUpdate = PlanManagedFileUpdate(
                projectDirectory,
                previousTargetMap,
                managedFile,
                actions,
                plannedResultingContents,
                commandRemappedTargets,
                localChanges
            );
            if (!plannedUpdate.IsSuccess)
            {
                return ManifestOperationResult<bool>.FailureFrom(
                    plannedUpdate,
                    "Unable to plan managed-file update."
                );
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<bool> PlanManagedFileUpdate(
        string projectDirectory,
        Dictionary<PackTargetKey, PreviousManagedTarget> previousTargetMap,
        PlannedManagedFile managedFile,
        List<PlannedPackUpdateAction> actions,
        Dictionary<string, byte[]> plannedResultingContents,
        IReadOnlySet<PackTargetKey> commandRemappedTargets,
        LocalFileChangeTracker localChanges
    )
    {
        var key = new PackTargetKey(
            managedFile.Pack.Manifest.Id,
            ProjectPath.Normalize(managedFile.DeclaredTargetPath)
        );
        previousTargetMap.TryGetValue(key, out var previousTarget);
        var effectiveManagedFile = GetEffectiveManagedFile(
            projectDirectory,
            managedFile,
            previousTarget,
            commandRemappedTargets.Contains(key)
        );
        var normalizedTargetPath = ProjectPath.NormalizeProjectRelativePath(
            fileSystem,
            projectDirectory,
            effectiveManagedFile.TargetPathRelativeToProject
        );
        if (normalizedTargetPath.Value is not { } targetPath)
        {
            return ManifestOperationResult<bool>.FailureFrom(
                normalizedTargetPath,
                $"Invalid managed target '{effectiveManagedFile.TargetPathRelativeToProject}'."
            );
        }

        var targetContents = plannedResultingContents.GetValueOrDefault(targetPath)
            ?? ReadTarget(effectiveManagedFile.TargetPath);
        localChanges.Observe(targetPath, targetContents, managedFile.Contents);

        var relocation = TargetWasRelocated(projectDirectory, previousTarget, targetPath);
        if (!relocation.IsSuccess)
        {
            return ManifestOperationResult<bool>.FailureFrom(
                relocation,
                "Unable to compare managed target paths."
            );
        }

        var managedFileDoesNotRequireUpdate =
            previousTarget is not null
            && !relocation.Value
            && targetContents is not null
            && string.Equals(
                ComputeSha256(managedFile.Contents),
                previousTarget.ManagedFile.Sha256,
                StringComparison.OrdinalIgnoreCase
            );
        if (managedFileDoesNotRequireUpdate)
        {
            localChanges.KeepIfChanged(targetPath, effectiveManagedFile);
            return ManifestOperationResult<bool>.Success(true);
        }

        var plannedAction = CreateUpdateAction(
            effectiveManagedFile,
            previousTarget,
            targetContents
        );
        if (plannedAction.Value is not { } action)
        {
            return ManifestOperationResult<bool>.FailureFrom(
                plannedAction,
                "Unable to plan managed-file update."
            );
        }

        actions.Add(
            localChanges.Describe(
                action,
                targetPath,
                targetContents,
                relocation.Value ? previousTarget?.ManagedFile : null
            )
        );
        if (action.ResultingContents is { } contents)
        {
            plannedResultingContents[targetPath] = contents;
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private byte[]? ReadTarget(string targetPath) =>
        fileSystem.File.Exists(targetPath) ? fileSystem.File.ReadAllBytes(targetPath) : null;

    private ManifestOperationResult<bool> TargetWasRelocated(
        string projectDirectory,
        PreviousManagedTarget? previousTarget,
        string targetPath
    )
    {
        if (previousTarget is null)
        {
            return ManifestOperationResult<bool>.Success(false);
        }

        var previousTargetPath = ProjectPath.NormalizeProjectRelativePath(
            fileSystem,
            projectDirectory,
            previousTarget.ManagedFile.TargetPath
        );
        return previousTargetPath.Value is { } normalizedPreviousTargetPath
            ? ManifestOperationResult<bool>.Success(
                !ProjectPath
                    .ProjectRelativePathComparer(fileSystem)
                    .Equals(normalizedPreviousTargetPath, targetPath)
            )
            : ManifestOperationResult<bool>.Failure(
                previousTargetPath.Error
                    ?? $"Invalid locked managed target '{previousTarget.ManagedFile.TargetPath}'."
            );
    }

    private ManifestOperationResult<bool> PlanManagedFileRemovals(
        string projectDirectory,
        Dictionary<PackTargetKey, PreviousManagedTarget> previousTargetMap,
        IReadOnlyList<PlannedManagedFile> plannedManagedFiles,
        IReadOnlySet<string> ignoredDeclaredTargets,
        IReadOnlySet<PackTargetKey> commandRemappedTargets,
        List<PlannedPackUpdateAction> actions,
        bool removeModified
    )
    {
        var plannedTargets = CreatePlannedTargetPathMap(
            projectDirectory,
            previousTargetMap,
            plannedManagedFiles,
            commandRemappedTargets
        );
        if (plannedTargets.Value is not { } plannedEffectiveTargets)
        {
            return ManifestOperationResult<bool>.Failure(
                plannedTargets.Error ?? "Unable to normalize planned managed targets."
            );
        }

        var previousTargets = CreatePreviousTargetPathGroups(projectDirectory, previousTargetMap);
        if (previousTargets.Value is not { } previousTargetsByPath)
        {
            return ManifestOperationResult<bool>.Failure(
                previousTargets.Error ?? "Unable to normalize previous managed targets."
            );
        }

        var plannedTargetPaths = plannedEffectiveTargets.Values.ToHashSet(
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );
        foreach (
            var previousTargetsForPath in previousTargetsByPath.OrderBy(
                entry => entry.Key,
                StringComparer.Ordinal
            )
        )
        {
            if (
                previousTargetsForPath.Value.Any(entry =>
                    TargetIsStillPlannedOrIgnored(
                        entry.Key,
                        previousTargetsForPath.Key,
                        plannedEffectiveTargets,
                        plannedTargetPaths,
                        ignoredDeclaredTargets,
                        commandRemappedTargets
                    )
                )
            )
            {
                continue;
            }

            var plannedRemoval = PlanManagedFileRemoval(
                projectDirectory,
                previousTargetsForPath.Key,
                previousTargetsForPath.Value,
                actions,
                removeModified
            );
            if (!plannedRemoval.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(
                    plannedRemoval.Error ?? "Unable to plan managed-file removal."
                );
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<bool> PlanManagedFileRemoval(
        string projectDirectory,
        string previousTargetPath,
        IReadOnlyList<KeyValuePair<PackTargetKey, PreviousManagedTarget>> previousTargets,
        List<PlannedPackUpdateAction> actions,
        bool removeModified
    )
    {
        var previousTarget = previousTargets[0].Value;
        var targetPath = fileSystem.Path.GetFullPath(previousTargetPath, projectDirectory);
        try
        {
            ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, projectDirectory, targetPath);
            if (!fileSystem.File.Exists(targetPath))
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            var plannedTargetSha256 = FileSha256.Compute(fileSystem, targetPath);
            var wasModified = previousTargets.Any(entry =>
                !string.Equals(
                    entry.Value.ManagedFile.Sha256,
                    plannedTargetSha256,
                    StringComparison.OrdinalIgnoreCase
                )
            );
            var previousOwner = new ManagedRootOwner(
                ManagedRootKind.Pack,
                previousTarget.Pack.Id,
                previousTarget.Pack.Version
            );
            var previousFile = new ManagedRootFile(
                previousTarget.Pack.PackPath,
                previousTarget.ManagedFile.DeclaredTargetPath
                    ?? previousTarget.ManagedFile.TargetPath,
                previousTargetPath,
                previousTarget.ManagedFile.Sha256
            );
            if (wasModified && !removeModified)
            {
                actions.Add(
                    new PreserveManagedFileUpdateAction(previousOwner, previousFile, targetPath)
                    {
                        LocalChange = LocalFileChange.Preserved,
                    }
                );
                return ManifestOperationResult<bool>.Success(true);
            }

            actions.Add(
                new DeleteManagedFileUpdateAction(
                    previousOwner,
                    previousFile,
                    targetPath,
                    plannedTargetSha256,
                    wasModified
                )
                {
                    LocalChange = wasModified ? LocalFileChange.Deleted : LocalFileChange.None,
                }
            );
            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to inspect obsolete managed target '{previousTargetPath}': {exception.Message}"
            );
        }
    }

    private static bool TargetIsStillPlannedOrIgnored(
        PackTargetKey key,
        string previousTargetPath,
        IReadOnlyDictionary<PackTargetKey, string> plannedEffectiveTargets,
        HashSet<string> plannedTargetPaths,
        IReadOnlySet<string> ignoredDeclaredTargets,
        IReadOnlySet<PackTargetKey> commandRemappedTargets
    )
    {
        var plannedTargetRetainsPreviousPath =
            plannedEffectiveTargets.TryGetValue(key, out var plannedTargetPath)
            && (
                !commandRemappedTargets.Contains(key)
                || plannedTargetPaths.Comparer.Equals(plannedTargetPath, previousTargetPath)
            );
        return plannedTargetRetainsPreviousPath
            || plannedTargetPaths.Contains(previousTargetPath)
            || ignoredDeclaredTargets.Contains(key.TargetPath);
    }

    private ManifestOperationResult<Dictionary<PackTargetKey, string>> CreatePlannedTargetPathMap(
        string projectDirectory,
        IReadOnlyDictionary<PackTargetKey, PreviousManagedTarget> previousTargets,
        IReadOnlyList<PlannedManagedFile> plannedManagedFiles,
        IReadOnlySet<PackTargetKey> commandRemappedTargets
    )
    {
        var targets = new Dictionary<PackTargetKey, string>();
        foreach (var managedFile in plannedManagedFiles)
        {
            var key = new PackTargetKey(
                managedFile.Pack.Manifest.Id,
                ProjectPath.Normalize(managedFile.DeclaredTargetPath)
            );
            previousTargets.TryGetValue(key, out var previousTarget);
            var effectiveManagedFile = GetEffectiveManagedFile(
                projectDirectory,
                managedFile,
                previousTarget,
                commandRemappedTargets.Contains(key)
            );
            var normalized = ProjectPath.NormalizeProjectRelativePath(
                fileSystem,
                projectDirectory,
                effectiveManagedFile.TargetPathRelativeToProject
            );
            if (normalized.Value is not { } targetPath)
            {
                return ManifestOperationResult<Dictionary<PackTargetKey, string>>.Failure(
                    normalized.Error
                        ?? $"Invalid managed target '{managedFile.TargetPathRelativeToProject}'."
                );
            }

            targets.Add(key, targetPath);
        }

        return ManifestOperationResult<Dictionary<PackTargetKey, string>>.Success(targets);
    }

    private ManifestOperationResult<
        Dictionary<string, List<KeyValuePair<PackTargetKey, PreviousManagedTarget>>>
    > CreatePreviousTargetPathGroups(
        string projectDirectory,
        IReadOnlyDictionary<PackTargetKey, PreviousManagedTarget> previousTargets
    )
    {
        var groups = new Dictionary<
            string,
            List<KeyValuePair<PackTargetKey, PreviousManagedTarget>>
        >(ProjectPath.ProjectRelativePathComparer(fileSystem));
        foreach (var entry in previousTargets)
        {
            var normalized = ProjectPath.NormalizeProjectRelativePath(
                fileSystem,
                projectDirectory,
                entry.Value.ManagedFile.TargetPath
            );
            if (normalized.Value is not { } targetPath)
            {
                return ManifestOperationResult<
                    Dictionary<string, List<KeyValuePair<PackTargetKey, PreviousManagedTarget>>>
                >.Failure(
                    normalized.Error
                        ?? $"Invalid locked managed target '{entry.Value.ManagedFile.TargetPath}'."
                );
            }

            if (!groups.TryGetValue(targetPath, out var group))
            {
                group = [];
                groups.Add(targetPath, group);
            }

            group.Add(entry);
        }

        return ManifestOperationResult<
            Dictionary<string, List<KeyValuePair<PackTargetKey, PreviousManagedTarget>>>
        >.Success(groups);
    }

    private ManifestOperationResult<PlannedPackUpdateAction> CreateUpdateAction(
        PlannedManagedFile managedFile,
        PreviousManagedTarget? previousTarget,
        byte[]? targetContents
    )
    {
        if (targetContents is null)
        {
            return ManifestOperationResult<PlannedPackUpdateAction>.Success(
                new CreateManagedFileUpdateAction(managedFile)
            );
        }

        if (
            !ManagedFileStrategies.Default.TryGet(
                managedFile.Strategy.Type,
                managedFile.Strategy.Method,
                out var strategy
            )
        )
        {
            return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                $"Managed target '{managedFile.TargetPathRelativeToProject}' uses unsupported strategy '{managedFile.Strategy.Type}/{managedFile.Strategy.Method}'."
            );
        }

        var action = strategy.CreateUpdateAction(
            managedFile,
            previousTarget?.ManagedFile,
            targetContents,
            CreateBackupPath
        );
        return action.IsSuccess
            ? action
            : action with
            {
                Rejection = new PackPlanRejection(
                    strategy.IsMerge
                        ? PackPlanRejectionKind.FailedMerge
                        : PackPlanRejectionKind.ExistingTarget,
                    managedFile.TargetPathRelativeToProject,
                    previousTarget is null
                        ? null
                        : new ManagedRootOwner(
                            ManagedRootKind.Pack,
                            previousTarget.Pack.Id,
                            previousTarget.Pack.Version
                        )
                ),
            };
    }

    private PlannedManagedFile GetEffectiveManagedFile(
        string projectDirectory,
        PlannedManagedFile managedFile,
        PreviousManagedTarget? previousTarget,
        bool commandRemapped
    ) =>
        previousTarget is null || commandRemapped
            ? managedFile
            : managedFile with
            {
                TargetPath = fileSystem.Path.GetFullPath(
                    previousTarget.ManagedFile.TargetPath,
                    projectDirectory
                ),
                TargetPathRelativeToProject = ProjectPath.Normalize(
                    previousTarget.ManagedFile.TargetPath
                ),
            };

    private string CreateBackupPath(string targetPath)
    {
        var suffix = 1;
        var backupPath = $"{targetPath}.{suffix}";
        while (fileSystem.File.Exists(backupPath))
        {
            suffix++;
            backupPath = $"{targetPath}.{suffix}";
        }

        return backupPath;
    }

    private static ManifestOperationResult<
        Dictionary<PackTargetKey, PreviousManagedTarget>
    > CreatePreviousTargetMap(ProjectLockFile lockFile)
    {
        var targets = new Dictionary<PackTargetKey, PreviousManagedTarget>();
        foreach (var pack in lockFile.Packs)
        {
            foreach (var managedFile in pack.ManagedFiles)
            {
                var key = new PackTargetKey(
                    pack.Id,
                    ProjectPath.Normalize(managedFile.DeclaredTargetPath ?? managedFile.TargetPath)
                );
                if (!targets.TryAdd(key, new PreviousManagedTarget(pack, managedFile)))
                {
                    return ManifestOperationResult<
                        Dictionary<PackTargetKey, PreviousManagedTarget>
                    >.Failure(
                        $"Lock file assigns target '{managedFile.TargetPath}' more than once for pack '{pack.Id}'."
                    );
                }
            }
        }

        return ManifestOperationResult<Dictionary<PackTargetKey, PreviousManagedTarget>>.Success(
            targets
        );
    }

    private static ManifestOperationResult<
        Dictionary<PackTargetKey, PlannedManagedFile>
    > CreatePlannedTargetMap(PackInstallationPlan installationPlan)
    {
        var targets = new Dictionary<PackTargetKey, PlannedManagedFile>();
        foreach (var managedFile in installationPlan.ManagedFiles)
        {
            var key = new PackTargetKey(
                managedFile.Pack.Manifest.Id,
                ProjectPath.Normalize(managedFile.DeclaredTargetPath)
            );
            if (!targets.TryAdd(key, managedFile))
            {
                return ManifestOperationResult<
                    Dictionary<PackTargetKey, PlannedManagedFile>
                >.Failure(
                    $"Update plan assigns target '{managedFile.TargetPathRelativeToProject}' more than once for pack '{managedFile.Pack.Manifest.Id}'."
                );
            }
        }

        return ManifestOperationResult<Dictionary<PackTargetKey, PlannedManagedFile>>.Success(
            targets
        );
    }

    private static string ComputeSha256(byte[] contents) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(contents));

    private sealed record PackTargetKey(string PackId, string TargetPath);

    private sealed record PreviousManagedTarget(
        ProjectLockFile.ResolvedPack Pack,
        ProjectLockFile.ManagedFile ManagedFile
    );
}
