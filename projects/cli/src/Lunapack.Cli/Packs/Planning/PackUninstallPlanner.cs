using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Decides what an uninstall removes. The command executes this plan, and a dry run renders it.
/// </summary>
internal sealed class PackUninstallPlanner(IFileSystem fileSystem)
{
    /// <param name="inspectRetainedFiles">
    /// Whether to read files that stay in the project. Only a preview needs their state, so the
    /// command does not depend on whether they are readable.
    /// </param>
    public ManifestOperationResult<PackUninstallPlan> Plan(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration.RequestedPack requestedRoot,
        bool inspectRetainedFiles,
        PackPlanTrace? trace = null
    )
    {
        var nextConfiguration = state.Configuration with
        {
            Packs =
            [
                .. state.Configuration.Packs.Where(pack =>
                    !string.Equals(pack.Id, requestedRoot.Id, StringComparison.Ordinal)
                ),
            ],
        };
        var nextLockFile = CreateRemainingLockFile(nextConfiguration.Packs, state.LockFile);
        if (nextLockFile.Value is not { } lockFile)
        {
            return ManifestOperationResult<PackUninstallPlan>.Failure(
                nextLockFile.Error ?? "Unable to create the remaining lock state."
            );
        }

        var removedPacks = GetRemovedPacks(state.LockFile, lockFile);
        trace?.RemovedPacks = removedPacks;
        var files = new List<PlannedManagedFileRemoval>();
        foreach (
            var file in PlanFiles(projectDirectory, removedPacks, lockFile, inspectRetainedFiles)
        )
        {
            if (file is { Kind: not null, WasModified: true })
            {
                return ManifestOperationResult<PackUninstallPlan>.Failure(
                    $"Managed target '{file.ManagedFile.TargetPath}' has changed.",
                    new PackPlanRejection(
                        PackPlanRejectionKind.ModifiedTarget,
                        ProjectPath.Normalize(file.ManagedFile.TargetPath),
                        file.Owner
                    )
                );
            }

            files.Add(file);
        }

        var plan = new PackUninstallPlan(
            requestedRoot,
            state with
            {
                Configuration = nextConfiguration,
                LockFile = lockFile,
            },
            removedPacks,
            files,
            GetUnusedExternalSources(state.Configuration, removedPacks, lockFile)
        );
        trace?.KeptDependency = plan.KeptDependency;
        return ManifestOperationResult<PackUninstallPlan>.Success(plan);
    }

    private IEnumerable<PlannedManagedFileRemoval> PlanFiles(
        string projectDirectory,
        List<ProjectLockFile.ResolvedPack> removedPacks,
        ProjectLockFile remainingLockFile,
        bool inspectRetainedFiles
    )
    {
        var remainingTargets = remainingLockFile
            .Packs.SelectMany(pack => pack.ManagedFiles)
            .Select(managedFile => ProjectPath.Normalize(managedFile.TargetPath))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var pack in removedPacks)
        {
            var owner = new ManagedRootOwner(ManagedRootKind.Pack, pack.Id, pack.Version);
            foreach (var managedFile in pack.ManagedFiles)
            {
                var isShared = remainingTargets.Contains(
                    ProjectPath.Normalize(managedFile.TargetPath)
                );
                var kind = GetRemovalKind(managedFile);
                if (isShared && kind == ManagedFileRemovalKind.Delete)
                {
                    kind = null;
                }

                var inspect = kind is not null || inspectRetainedFiles;
                var targetPath = fileSystem.Path.GetFullPath(
                    managedFile.TargetPath,
                    projectDirectory
                );
                var exists = !inspect || fileSystem.File.Exists(targetPath);
                var wasModified =
                    inspect
                    && exists
                    && !string.Equals(
                        FileSha256.Compute(fileSystem, targetPath),
                        managedFile.Sha256,
                        StringComparison.OrdinalIgnoreCase
                    );
                yield return new PlannedManagedFileRemoval(
                    owner,
                    managedFile,
                    kind,
                    isShared,
                    exists,
                    wasModified
                );
            }
        }
    }

    private static List<string> GetUnusedExternalSources(
        ProjectConfiguration configuration,
        IReadOnlyList<ProjectLockFile.ResolvedPack> removedPacks,
        ProjectLockFile remainingLockFile
    )
    {
        var remainingConsumers = remainingLockFile
            .Packs.Select(pack => pack.SourceName)
            .Concat(
                remainingLockFile.Packs.SelectMany(pack =>
                    pack.ExternalSources.Values.Select(source => source.SourceName)
                )
            )
            .ToHashSet(StringComparer.Ordinal);
        var configuredGitSources = configuration
            .Sources.OfType<ProjectConfiguration.GitSource>()
            .Select(source => source.Name)
            .ToHashSet(StringComparer.Ordinal);
        return
        [
            .. removedPacks
                .SelectMany(pack => pack.ExternalSources.Values)
                .Select(source => source.SourceName)
                .Where(configuredGitSources.Contains)
                .Where(sourceName => !remainingConsumers.Contains(sourceName))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(sourceName => sourceName, StringComparer.Ordinal),
        ];
    }

    private static ManifestOperationResult<ProjectLockFile> CreateRemainingLockFile(
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedRoots,
        ProjectLockFile previousLockFile
    )
    {
        var packsById = previousLockFile.Packs.ToDictionary(
            pack => pack.Id,
            StringComparer.Ordinal
        );
        var remainingIds = new HashSet<string>(StringComparer.Ordinal);
        var pendingIds = new Stack<string>(requestedRoots.Select(pack => pack.Id));
        while (pendingIds.TryPop(out var packId))
        {
            if (!remainingIds.Add(packId))
            {
                continue;
            }

            if (!packsById.TryGetValue(packId, out var resolvedPack))
            {
                return ManifestOperationResult<ProjectLockFile>.Failure(
                    $"Lock file does not contain resolved pack '{packId}'."
                );
            }

            foreach (var dependency in resolvedPack.Packs)
            {
                var dependencyIsMissingOrMismatched =
                    !packsById.TryGetValue(dependency.Id, out var resolvedDependency)
                    || !string.Equals(
                        dependency.Version,
                        resolvedDependency.Version,
                        StringComparison.Ordinal
                    );
                if (dependencyIsMissingOrMismatched)
                {
                    return ManifestOperationResult<ProjectLockFile>.Failure(
                        $"Lock file does not contain resolved pack '{dependency.Id}@{dependency.Version}'."
                    );
                }

                pendingIds.Push(dependency.Id);
            }
        }

        return ManifestOperationResult<ProjectLockFile>.Success(
            new ProjectLockFile
            {
                SchemaVersion = 1,
                Links = new(previousLockFile.Links, StringComparer.Ordinal),
                Packs = [.. previousLockFile.Packs.Where(pack => remainingIds.Contains(pack.Id))],
            }
        );
    }

    private static List<ProjectLockFile.ResolvedPack> GetRemovedPacks(
        ProjectLockFile previousLockFile,
        ProjectLockFile remainingLockFile
    ) =>
        [
            .. previousLockFile.Packs.Where(lockPack =>
                !remainingLockFile.Packs.Exists(pack =>
                    string.Equals(pack.Id, lockPack.Id, StringComparison.Ordinal)
                )
            ),
        ];

    private static ManagedFileRemovalKind? GetRemovalKind(ProjectLockFile.ManagedFile managedFile)
    {
        if (managedFile.Strategy is not { } strategy)
        {
            return ManagedFileRemovalKind.Delete;
        }

        if (
            ManagedFileStrategies.Default.TryGet(strategy.Type, strategy.Method, out var registered)
        )
        {
            return registered.RemovalKind;
        }

        return string.Equals(strategy.Type, "merge", StringComparison.Ordinal)
            ? null
            : ManagedFileRemovalKind.Delete;
    }
}
