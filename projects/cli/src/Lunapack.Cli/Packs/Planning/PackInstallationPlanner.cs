using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;
using Microsoft.Extensions.FileSystemGlobbing;

namespace Lunapack.Cli.Packs.Planning;

internal sealed class PackInstallationPlanner(
    IFileSystem fileSystem,
    PackTemplateRenderer templateRenderer
)
{
    public ManifestOperationResult<PackInstallationPlan> Plan(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectLockFile lockFile,
        ProjectConfiguration configuration,
        PackInstallationRequest installationRequest,
        ResolvedPackParameters parameters,
        ExternalContentRoots? externalContentRoots = null,
        ResourceLimits? resourceLimits = null
    )
    {
        var limits = resourceLimits ?? ResourceLimits.Default;
        var ignoredDeclaredTargets = new HashSet<string>(StringComparer.Ordinal);
        var existingManagedTargets = CreateExistingManagedTargetMap(lockFile);
        if (existingManagedTargets.Value is not { } managedTargetMap)
        {
            return ManifestOperationResult<PackInstallationPlan>.FailureFrom(
                existingManagedTargets,
                "Unable to read lock-file ownership."
            );
        }

        var previousManagedTargets = CreatePreviousManagedTargetMap(lockFile);
        var plannedManagedFiles = PlanManagedFiles(
            projectDirectory,
            graph,
            managedTargetMap,
            configuration,
            configuration.Packs,
            installationRequest,
            parameters,
            externalContentRoots ?? ExternalContentRoots.Empty,
            limits,
            ignoredDeclaredTargets,
            previousManagedTargets
        );
        if (plannedManagedFiles.Value is not { } plan)
        {
            return ManifestOperationResult<PackInstallationPlan>.FailureFrom(
                plannedManagedFiles,
                "Unable to plan managed files.",
                plannedManagedFiles.ErrorKind
            );
        }

        return ManifestOperationResult<PackInstallationPlan>.Success(
            plan with
            {
                IgnoredDeclaredTargets = ignoredDeclaredTargets,
            }
        );
    }

    private ManifestOperationResult<
        Dictionary<string, List<ManagedRootOwner>>
    > CreateExistingManagedTargetMap(ProjectLockFile lockFile) =>
        ManifestOperationResult<Dictionary<string, List<ManagedRootOwner>>>.Success(
            ManagedRootInventory.CreateOwnershipMap(lockFile, fileSystem)
        );

    private static Dictionary<
        (string PackId, string DeclaredTarget),
        string
    > CreatePreviousManagedTargetMap(ProjectLockFile lockFile) =>
        lockFile
            .Packs.SelectMany(pack =>
                pack.ManagedFiles.Select(file =>
                    (
                        Key: (
                            pack.Id,
                            ProjectPath.Normalize(file.DeclaredTargetPath ?? file.TargetPath)
                        ),
                        Value: ProjectPath.Normalize(file.TargetPath)
                    )
                )
            )
            .ToDictionary(entry => entry.Key, entry => entry.Value);

    private ManifestOperationResult<PackInstallationPlan> PlanManagedFiles(
        string projectDirectory,
        ResolvedPackGraph graph,
        Dictionary<string, List<ManagedRootOwner>> existingManagedTargets,
        ProjectConfiguration configuration,
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedPacks,
        PackInstallationRequest installationRequest,
        ResolvedPackParameters parameters,
        ExternalContentRoots externalContentRoots,
        ResourceLimits resourceLimits,
        HashSet<string> ignoredDeclaredTargets,
        IReadOnlyDictionary<(string PackId, string DeclaredTarget), string> previousManagedTargets
    )
    {
        var selectionBudget = new ManagedFileSelectionBudget(resourceLimits);
        var renderedOutputBudget = new RenderedOutputBudget(resourceLimits);
        var expandedCandidates = CreateManagedFileCandidates(
            graph,
            configuration,
            requestedPacks,
            installationRequest,
            parameters,
            externalContentRoots,
            selectionBudget,
            previousManagedTargets
        );
        if (expandedCandidates.Value is not { } candidates)
        {
            return ManifestOperationResult<PackInstallationPlan>.FailureFrom(
                expandedCandidates,
                "Unable to expand managed files.",
                expandedCandidates.ErrorKind
            );
        }
        var remappings = CreateManagedFileRemappings(candidates);
        candidates = FilterIgnoredCandidates(candidates, ignoredDeclaredTargets);
        var effectiveTargets = CreateEffectiveTargetMap(candidates);
        var diagnostics = new List<ManagedFileTemplateDiagnostic>();
        var skippedExistingTargets = new List<string>();
        var plannedTargets = new Dictionary<string, List<PlannedManagedFile>>(
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );
        foreach (var candidate in candidates)
        {
            var added = AddManagedFilePlan(
                projectDirectory,
                candidate,
                effectiveTargets,
                plannedTargets,
                existingManagedTargets,
                installationRequest,
                parameters,
                diagnostics,
                skippedExistingTargets,
                resourceLimits,
                renderedOutputBudget
            );
            if (!added.IsSuccess)
            {
                return ManifestOperationResult<PackInstallationPlan>.FailureFrom(
                    added,
                    "Unable to plan managed file.",
                    added.ErrorKind
                );
            }
        }

        return ManifestOperationResult<PackInstallationPlan>.Success(
            new PackInstallationPlan([
                .. plannedTargets.Values.SelectMany(managedFiles => managedFiles),
            ])
            {
                Diagnostics = diagnostics,
                Remappings = remappings,
                SkippedExistingTargets = skippedExistingTargets,
                RenderedOutputBytes = renderedOutputBudget.BytesWritten,
            }
        );
    }

    private ManifestOperationResult<bool> AddManagedFilePlan(
        string projectDirectory,
        ManagedFilePlanCandidate candidate,
        IReadOnlyDictionary<string, string> effectiveTargets,
        Dictionary<string, List<PlannedManagedFile>> plannedTargets,
        Dictionary<string, List<ManagedRootOwner>> existingManagedTargets,
        PackInstallationRequest installationRequest,
        ResolvedPackParameters parameters,
        List<ManagedFileTemplateDiagnostic> diagnostics,
        List<string> skippedExistingTargets,
        ResourceLimits resourceLimits,
        RenderedOutputBudget renderedOutputBudget
    )
    {
        var managedFilePlan = CreateManagedFilePlan(
            projectDirectory,
            candidate.Pack,
            candidate.ContentRoot,
            candidate.SourcePath,
            candidate.Target,
            candidate.DeclaredTarget,
            candidate.Strategy,
            candidate.TemplateMode,
            existingManagedTargets,
            installationRequest,
            parameters,
            new ManagedFileTemplateContext(candidate.Target, effectiveTargets),
            diagnostics,
            resourceLimits,
            renderedOutputBudget
        );
        if (managedFilePlan.Value is not { } planning)
        {
            return ManifestOperationResult<bool>.FailureFrom(
                managedFilePlan,
                "Unable to plan managed file.",
                managedFilePlan.ErrorKind
            );
        }

        var plan = planning.ManagedFile;
        if (planning.KeepsUnmanagedTarget)
        {
            // Leaving the file out of the plan keeps it out of the lock file, so no later
            // update or uninstall can treat the user's file as pack-owned.
            skippedExistingTargets.Add(plan.TargetPathRelativeToProject);
            return ManifestOperationResult<bool>.Success(true);
        }

        if (plannedTargets.TryGetValue(plan.TargetPathRelativeToProject, out var existingTargets))
        {
            if (!CanShareTarget(existingTargets, plan))
            {
                return ManifestOperationResult<bool>.Failure(
                    $"Target '{plan.TargetPathRelativeToProject}' is claimed by both '{existingTargets[0].Pack.Manifest.Id}' and '{candidate.Pack.Manifest.Id}'.",
                    new PackPlanRejection(
                        PackPlanRejectionKind.OwnedTarget,
                        plan.TargetPathRelativeToProject,
                        new ManagedRootOwner(
                            ManagedRootKind.Pack,
                            existingTargets[0].Pack.Manifest.Id,
                            existingTargets[0].Pack.Manifest.Version
                        )
                    )
                );
            }

            existingTargets.Add(plan);
            return ManifestOperationResult<bool>.Success(true);
        }

        plannedTargets.Add(plan.TargetPathRelativeToProject, [plan]);
        return ManifestOperationResult<bool>.Success(true);
    }

    private static List<ManagedFilePlanCandidate> FilterIgnoredCandidates(
        IReadOnlyList<ManagedFilePlanCandidate> candidates,
        HashSet<string> ignoredDeclaredTargets
    ) =>
        [
            .. candidates.Where(candidate =>
            {
                var isIgnoredCandidate = string.Equals(
                    candidate.Target,
                    ManagedFileTargetRemapping.IgnoreTarget,
                    StringComparison.Ordinal
                );
                if (!isIgnoredCandidate)
                {
                    return true;
                }

                ignoredDeclaredTargets.Add(ProjectPath.Normalize(candidate.DeclaredTarget));
                return false;
            }),
        ];

    private static List<ManagedFileRemapping> CreateManagedFileRemappings(
        IReadOnlyList<ManagedFilePlanCandidate> candidates
    ) =>
        [
            .. candidates
                .Select(candidate => candidate.Remapping)
                .OfType<ManagedFileRemapping>()
                .Distinct(),
        ];

    private static Dictionary<string, string> CreateEffectiveTargetMap(
        IReadOnlyList<ManagedFilePlanCandidate> candidates
    ) =>
        candidates
            .GroupBy(
                candidate => ProjectPath.Normalize(candidate.DeclaredTarget),
                StringComparer.Ordinal
            )
            .Where(group => group.Count() == 1)
            .ToDictionary(
                group => group.Key,
                group => ProjectPath.Normalize(group.Single().Target),
                StringComparer.Ordinal
            );

    private ManifestOperationResult<List<ManagedFilePlanCandidate>> CreateManagedFileCandidates(
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedPacks,
        PackInstallationRequest installationRequest,
        ResolvedPackParameters parameters,
        ExternalContentRoots externalContentRoots,
        ManagedFileSelectionBudget selectionBudget,
        IReadOnlyDictionary<(string PackId, string DeclaredTarget), string> previousManagedTargets
    )
    {
        var candidates = new List<ManagedFilePlanCandidate>();
        foreach (var pack in graph.Packs)
        {
            foreach (var managedFile in pack.Manifest.ManagedFiles)
            {
                var selected = ShouldSelectManagedFile(managedFile, parameters);
                if (!selected.IsSuccess)
                {
                    return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                        selected.Error ?? "Unable to evaluate managed-file condition.",
                        selected.ErrorKind
                    );
                }

                if (!selected.Value)
                {
                    continue;
                }

                var createdCandidates = CreateManagedFileCandidates(
                    pack,
                    managedFile,
                    managedFile.Target,
                    externalContentRoots,
                    selectionBudget
                );
                if (createdCandidates.Value is not { } managedFileCandidates)
                {
                    return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                        createdCandidates.Error ?? "Unable to expand managed files.",
                        createdCandidates.ErrorKind
                    );
                }

                foreach (var candidate in managedFileCandidates)
                {
                    var resolvedTarget = GetEffectiveTarget(
                        graph,
                        pack,
                        candidate.DeclaredTarget,
                        requestedPacks,
                        configuration,
                        installationRequest,
                        previousManagedTargets
                    );
                    if (resolvedTarget.Value is not { } resolution)
                    {
                        return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                            resolvedTarget.Error ?? "Unable to resolve managed-file target.",
                            resolvedTarget.ErrorKind
                        );
                    }

                    candidates.Add(
                        candidate with
                        {
                            Target = resolution.EffectiveTarget,
                            Remapping = resolution.Remapping,
                        }
                    );
                }
            }
        }

        return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Success(candidates);
    }

    private static bool CanShareTarget(
        IReadOnlyList<PlannedManagedFile> existingTargets,
        PlannedManagedFile candidate
    ) =>
        IsMergeStrategy(candidate.Strategy)
        && existingTargets.All(existingTarget =>
            IsMergeStrategy(existingTarget.Strategy)
            && !string.Equals(
                existingTarget.Pack.Manifest.Id,
                candidate.Pack.Manifest.Id,
                StringComparison.Ordinal
            )
        );

    private static ManifestOperationResult<bool> ShouldSelectManagedFile(
        PackManifest.PackManagedFile managedFile,
        ResolvedPackParameters parameters
    )
    {
        if (managedFile.Condition is null)
        {
            return ManifestOperationResult<bool>.Success(true);
        }

        var parsedCondition = ManagedFileConditionParser.Parse(
            managedFile.Condition,
            parameters.Declarations
        );
        return parsedCondition.Value is { } condition
            ? ManifestOperationResult<bool>.Success(condition.Evaluate(parameters.Values))
            : ManifestOperationResult<bool>.Failure(
                parsedCondition.Error ?? "Unable to parse managed-file condition."
            );
    }

    private ManifestOperationResult<ManagedFileTargetResolution> GetEffectiveTarget(
        ResolvedPackGraph graph,
        DiscoveredPack pack,
        string target,
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedPacks,
        ProjectConfiguration configuration,
        PackInstallationRequest installationRequest,
        IReadOnlyDictionary<(string PackId, string DeclaredTarget), string> previousManagedTargets
    )
    {
        var configuredTarget = ResolveConfiguredTarget(
            pack,
            target,
            requestedPacks,
            configuration,
            installationRequest
        );
        if (configuredTarget is not null)
        {
            return ManifestOperationResult<ManagedFileTargetResolution>.Success(configuredTarget);
        }

        var compositeTarget = graph.ResolveCompositeTarget(pack, target);
        if (!compositeTarget.IsSuccess)
        {
            return ManifestOperationResult<ManagedFileTargetResolution>.Failure(
                compositeTarget.Error ?? "Unable to resolve composite managed-file remapping."
            );
        }

        if (compositeTarget.Value is { } composite)
        {
            return ManifestOperationResult<ManagedFileTargetResolution>.Success(
                CreateRemappedTargetResolution(
                    pack.Manifest.Id,
                    target,
                    composite.EffectiveTarget,
                    ManagedFileRemappingOrigin.Composite,
                    composite.ParentPackId
                )
            );
        }

        var previousTarget = GetPreviousManagedTarget(
            pack,
            target,
            installationRequest,
            previousManagedTargets
        );
        if (previousTarget is not null)
        {
            return ManifestOperationResult<ManagedFileTargetResolution>.Success(
                new ManagedFileTargetResolution(previousTarget)
            );
        }

        return ManifestOperationResult<ManagedFileTargetResolution>.Success(
            new ManagedFileTargetResolution(
                ResolveUnmappedTarget(fileSystem, pack, target, requestedPacks)
            )
        );
    }

    private static ManagedFileTargetResolution? ResolveConfiguredTarget(
        DiscoveredPack pack,
        string target,
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedPacks,
        ProjectConfiguration configuration,
        PackInstallationRequest installationRequest
    )
    {
        var commandTarget = installationRequest.TargetRemapping?.TryResolve(target);
        if (commandTarget is not null)
        {
            return CreateRemappedTargetResolution(
                pack.Manifest.Id,
                target,
                commandTarget,
                ManagedFileRemappingOrigin.Command
            );
        }

        var packRemapping = ManagedFileTargetRemapping.FromConfiguration(
            requestedPacks
                .FirstOrDefault(request =>
                    string.Equals(request.Id, pack.Manifest.Id, StringComparison.Ordinal)
                )
                ?.Remap
        );
        var packTarget = packRemapping.TryResolve(target);
        if (packTarget is not null)
        {
            return CreateRemappedTargetResolution(
                pack.Manifest.Id,
                target,
                packTarget,
                ManagedFileRemappingOrigin.Pack
            );
        }

        var projectTarget = ManagedFileTargetRemapping
            .FromConfiguration(configuration.Remap)
            .TryResolve(target);
        return projectTarget is null
            ? null
            : CreateRemappedTargetResolution(
                pack.Manifest.Id,
                target,
                projectTarget,
                ManagedFileRemappingOrigin.Project
            );
    }

    private static string? GetPreviousManagedTarget(
        DiscoveredPack pack,
        string target,
        PackInstallationRequest installationRequest,
        IReadOnlyDictionary<(string PackId, string DeclaredTarget), string> previousManagedTargets
    ) =>
        installationRequest.PlanningMode == PackManagedFilePlanningMode.Update
        && previousManagedTargets.TryGetValue(
            (pack.Manifest.Id, ProjectPath.Normalize(target)),
            out var previousTarget
        )
            ? previousTarget
            : null;

    private static string ResolveUnmappedTarget(
        IFileSystem fileSystem,
        DiscoveredPack pack,
        string target,
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedPacks
    )
    {
        var destination = requestedPacks
            .FirstOrDefault(request =>
                string.Equals(request.Id, pack.Manifest.Id, StringComparison.Ordinal)
            )
            ?.Destination;
        return destination is null ? target : fileSystem.Path.Combine(destination, target);
    }

    private static ManagedFileTargetResolution CreateRemappedTargetResolution(
        string packId,
        string declaredTarget,
        string effectiveTarget,
        ManagedFileRemappingOrigin origin,
        string? sourcePackId = null
    ) =>
        new(
            effectiveTarget,
            new ManagedFileRemapping(packId, declaredTarget, effectiveTarget, origin, sourcePackId)
        );

    internal ManifestOperationResult<List<ManagedFilePlanCandidate>> ExpandPackLocalMapping(
        DiscoveredPack pack,
        PackManifest.PackManagedFile managedFile,
        ManagedFileSelectionBudget selectionBudget
    ) =>
        CreateManagedFileCandidates(
            pack,
            managedFile,
            managedFile.Target,
            ExternalContentRoots.Empty,
            selectionBudget,
            skipAliases: true
        );

    private ManifestOperationResult<List<ManagedFilePlanCandidate>> CreateManagedFileCandidates(
        DiscoveredPack pack,
        PackManifest.PackManagedFile managedFile,
        string declaredTarget,
        ExternalContentRoots externalContentRoots,
        ManagedFileSelectionBudget selectionBudget,
        bool skipAliases = false
    )
    {
        var createdSelector = PackManagedFileSelector.Create(managedFile);
        if (createdSelector.Value is not { } selector)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                $"Pack '{pack.Manifest.Id}': {createdSelector.Error ?? "managed-file mapping has no selector."}"
            );
        }

        var resolvedRoot = ResolveContentRoot(pack, selector, externalContentRoots);
        if (resolvedRoot.Value is not { } contentRoot)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                resolvedRoot.Error ?? "Unable to resolve managed-file content root."
            );
        }

        var templateMode = (managedFile.Template, managedFile.TemplateFormat) switch
        {
            (true, "json") => ManagedFileTemplateMode.Json,
            (true, _) => ManagedFileTemplateMode.Raw,
            _ => ManagedFileTemplateMode.None,
        };
        return selector.Kind switch
        {
            PackManagedFileSelectorKind.File => CreateFileManagedFileCandidate(
                pack,
                contentRoot,
                selector,
                managedFile,
                declaredTarget,
                templateMode,
                selectionBudget
            ),
            PackManagedFileSelectorKind.Directory => CreateDirectoryManagedFileCandidates(
                pack,
                contentRoot,
                selector,
                managedFile.Target,
                declaredTarget,
                managedFile.Strategy,
                templateMode,
                selectionBudget,
                skipAliases
            ),
            _ => CreateGlobManagedFileCandidates(
                pack,
                contentRoot,
                selector,
                managedFile.Target,
                declaredTarget,
                managedFile.Strategy,
                templateMode,
                selectionBudget,
                skipAliases
            ),
        };
    }

    private static ManifestOperationResult<ManagedFileContentRoot> ResolveContentRoot(
        DiscoveredPack pack,
        PackManagedFileSelector selector,
        ExternalContentRoots externalContentRoots
    )
    {
        if (selector.SourceAlias is not { } alias)
        {
            return ManifestOperationResult<ManagedFileContentRoot>.Success(
                new ManagedFileContentRoot(pack.PackDirectory, null)
            );
        }

        var externalRoot = externalContentRoots.Find(pack.Manifest.Id, alias);
        return externalRoot is null
            ? ManifestOperationResult<ManagedFileContentRoot>.Failure(
                $"Pack '{pack.Manifest.Id}' references source '{alias}' that has not been materialized."
            )
            : ManifestOperationResult<ManagedFileContentRoot>.Success(
                new ManagedFileContentRoot(externalRoot.Directory, externalRoot)
            );
    }

    private ManifestOperationResult<List<ManagedFilePlanCandidate>> CreateFileManagedFileCandidate(
        DiscoveredPack pack,
        ManagedFileContentRoot contentRoot,
        PackManagedFileSelector selector,
        PackManifest.PackManagedFile managedFile,
        string declaredTarget,
        ManagedFileTemplateMode templateMode,
        ManagedFileSelectionBudget selectionBudget
    )
    {
        var sourcePath = fileSystem.Path.Combine(contentRoot.Directory, selector.Value);
        var contained = EnsureWithinContentRoot(pack, contentRoot, sourcePath, selector.Value);
        if (!contained.IsSuccess)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                contained.Error ?? "Managed-file selector escapes its content root."
            );
        }

        if (!fileSystem.File.Exists(sourcePath))
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                contentRoot.External is { } external
                    ? $"Pack '{pack.Manifest.Id}' source '{external.Alias}' file '{selector.Value}' is unavailable."
                    : $"Pack '{pack.Manifest.Id}' source file '{selector.Value}' is unavailable."
            );
        }

        var selected = selectionBudget.Observe(pack.Manifest.Id);
        if (!selected.IsSuccess)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                selected.Error ?? "Managed file selection exceeds its configured limit.",
                selected.ErrorKind
            );
        }

        return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Success([
            new ManagedFilePlanCandidate(
                pack,
                contentRoot,
                sourcePath,
                managedFile.Target,
                declaredTarget,
                managedFile.Strategy,
                templateMode
            ),
        ]);
    }

    private ManifestOperationResult<
        List<ManagedFilePlanCandidate>
    > CreateDirectoryManagedFileCandidates(
        DiscoveredPack pack,
        ManagedFileContentRoot contentRoot,
        PackManagedFileSelector selector,
        string targetDirectory,
        string declaredTargetDirectory,
        PackManifest.PackManagedFileStrategy strategy,
        ManagedFileTemplateMode templateMode,
        ManagedFileSelectionBudget selectionBudget,
        bool skipAliases
    )
    {
        var directory = selector.Value;
        var sourceDirectory = fileSystem.Path.Combine(contentRoot.Directory, directory);
        var contained = EnsureWithinContentRoot(pack, contentRoot, sourceDirectory, directory);
        if (!contained.IsSuccess)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                contained.Error ?? "Managed-file selector escapes its content root."
            );
        }

        if (!fileSystem.Directory.Exists(sourceDirectory))
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                $"Pack '{pack.Manifest.Id}' source directory '{directory}' is unavailable."
            );
        }

        var sourceFiles = SelectSourceFiles(
            pack,
            EnumerateSourceFiles(contentRoot.Directory, sourceDirectory, skipAliases),
            sourceDirectory,
            includeMatcher: null,
            selector.Exclusions,
            selectionBudget
        );
        if (sourceFiles.Value is not { } retained)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                sourceFiles.Error ?? "Unable to enumerate managed files.",
                sourceFiles.ErrorKind
            );
        }

        retained.Sort(
            (left, right) => StringComparer.Ordinal.Compare(left.RelativePath, right.RelativePath)
        );
        return retained.Count == 0
            ? ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                $"Pack '{pack.Manifest.Id}' source directory '{directory}' contains no files."
            )
            : CreateManagedFileCandidates(
                pack,
                contentRoot,
                targetDirectory,
                declaredTargetDirectory,
                sourceDirectory,
                retained,
                selector.Flatten,
                strategy,
                templateMode
            );
    }

    private ManifestOperationResult<List<ManagedFilePlanCandidate>> CreateGlobManagedFileCandidates(
        DiscoveredPack pack,
        ManagedFileContentRoot contentRoot,
        PackManagedFileSelector selector,
        string targetDirectory,
        string declaredTargetDirectory,
        PackManifest.PackManagedFileStrategy strategy,
        ManagedFileTemplateMode templateMode,
        ManagedFileSelectionBudget selectionBudget,
        bool skipAliases
    )
    {
        var glob = selector.Value;
        var includeMatcher = new Matcher(StringComparison.Ordinal);
        includeMatcher.AddInclude(ProjectPath.Normalize(glob));
        var sourceFiles = SelectSourceFiles(
            pack,
            EnumerateSourceFiles(contentRoot.Directory, contentRoot.Directory, skipAliases),
            contentRoot.Directory,
            includeMatcher,
            selector.Exclusions,
            selectionBudget
        );
        if (sourceFiles.Value is not { } retained)
        {
            return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                sourceFiles.Error ?? "Unable to enumerate managed files.",
                sourceFiles.ErrorKind
            );
        }

        retained.Sort(
            (left, right) => StringComparer.Ordinal.Compare(left.RelativePath, right.RelativePath)
        );
        var globBaseDirectory = GetGlobBaseDirectory(contentRoot.Directory, glob);
        return retained.Count == 0
            ? ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                $"Pack '{pack.Manifest.Id}' glob '{glob}' matches no files."
            )
            : CreateManagedFileCandidates(
                pack,
                contentRoot,
                targetDirectory,
                declaredTargetDirectory,
                globBaseDirectory,
                [
                    .. retained.Select(sourceFile =>
                        sourceFile with
                        {
                            RelativePath = ProjectPath.Normalize(
                                fileSystem.Path.GetRelativePath(globBaseDirectory, sourceFile.Path)
                            ),
                        }
                    ),
                ],
                selector.Flatten,
                strategy,
                templateMode
            );
    }

    private IEnumerable<string> EnumerateSourceFiles(
        string contentRoot,
        string directory,
        bool skipAliases
    )
    {
        if (!skipAliases)
        {
            return fileSystem.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories);
        }

        if (fileSystem.Path.GetRelativePath(contentRoot, directory) is not ".")
        {
            ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, contentRoot, directory);
        }

        return fileSystem.Directory.EnumerateFiles(
            directory,
            "*",
            new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Device,
                IgnoreInaccessible = false,
            }
        );
    }

    private ManifestOperationResult<List<SourceFile>> SelectSourceFiles(
        DiscoveredPack pack,
        IEnumerable<string> paths,
        string root,
        Matcher? includeMatcher,
        IReadOnlyList<string> exclusions,
        ManagedFileSelectionBudget selectionBudget
    )
    {
        Matcher? exclusionMatcher = null;
        if (exclusions.Count > 0)
        {
            exclusionMatcher = new Matcher(StringComparison.Ordinal);
            foreach (var exclusion in exclusions)
            {
                exclusionMatcher.AddInclude(ProjectPath.Normalize(exclusion));
            }
        }

        var selectedFiles = new List<SourceFile>();
        foreach (var path in paths)
        {
            var relativePath = ProjectPath.Normalize(fileSystem.Path.GetRelativePath(root, path));
            if (includeMatcher is not null && !includeMatcher.Match([relativePath]).HasMatches)
            {
                continue;
            }

            if (exclusionMatcher is not null && exclusionMatcher.Match([relativePath]).HasMatches)
            {
                continue;
            }

            var selected = selectionBudget.Observe(pack.Manifest.Id);
            if (!selected.IsSuccess)
            {
                return ManifestOperationResult<List<SourceFile>>.Failure(
                    selected.Error ?? "Managed file selection exceeds its configured limit.",
                    selected.ErrorKind
                );
            }

            selectedFiles.Add(new SourceFile(path, relativePath));
        }

        return ManifestOperationResult<List<SourceFile>>.Success(selectedFiles);
    }

    private ManifestOperationResult<bool> EnsureWithinContentRoot(
        DiscoveredPack pack,
        ManagedFileContentRoot contentRoot,
        string candidatePath,
        string declaredPath
    )
    {
        var root = fileSystem.Path.GetFullPath(contentRoot.Directory);
        var resolved = fileSystem.Path.GetFullPath(candidatePath);
        var comparison =
            fileSystem.Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        var rootWithSeparator = root.EndsWith(
            fileSystem.Path.DirectorySeparatorChar.ToString(),
            comparison
        )
            ? root
            : $"{root}{fileSystem.Path.DirectorySeparatorChar}";
        return
            string.Equals(resolved, root, comparison)
            || resolved.StartsWith(rootWithSeparator, comparison)
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                $"Pack '{pack.Manifest.Id}' selector '{declaredPath}' resolves outside its content root."
            );
    }

    private ManifestOperationResult<List<ManagedFilePlanCandidate>> CreateManagedFileCandidates(
        DiscoveredPack pack,
        ManagedFileContentRoot contentRoot,
        string targetDirectory,
        string declaredTargetDirectory,
        string sourceDirectory,
        IReadOnlyList<SourceFile> sourceFiles,
        bool flatten,
        PackManifest.PackManagedFileStrategy strategy,
        ManagedFileTemplateMode templateMode
    )
    {
        var candidates = new List<ManagedFilePlanCandidate>(sourceFiles.Count);
        var flattenedNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sourceFile in sourceFiles)
        {
            var sourcePathRelativeToDirectory = fileSystem.Path.GetRelativePath(
                sourceDirectory,
                sourceFile.Path
            );
            if (flatten)
            {
                var fileName = fileSystem.Path.GetFileName(sourceFile.Path);
                if (
                    flattenedNames.TryGetValue(fileName, out var conflictingPath)
                    && !string.Equals(conflictingPath, sourceFile.Path, StringComparison.Ordinal)
                )
                {
                    return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Failure(
                        $"Pack '{pack.Manifest.Id}' cannot flatten '{ProjectPath.Normalize(sourcePathRelativeToDirectory)}' because file name '{fileName}' is already claimed."
                    );
                }

                flattenedNames[fileName] = sourceFile.Path;
                sourcePathRelativeToDirectory = fileName;
            }

            var declaredTargetPath = fileSystem.Path.Combine(
                declaredTargetDirectory,
                sourcePathRelativeToDirectory
            );
            var targetPath = fileSystem.Path.Combine(
                targetDirectory,
                sourcePathRelativeToDirectory
            );
            candidates.Add(
                new ManagedFilePlanCandidate(
                    pack,
                    contentRoot,
                    sourceFile.Path,
                    targetPath,
                    declaredTargetPath,
                    strategy,
                    templateMode
                )
            );
        }

        return ManifestOperationResult<List<ManagedFilePlanCandidate>>.Success(candidates);
    }

    private ManifestOperationResult<ManagedFilePlanning> CreateManagedFilePlan(
        string projectDirectory,
        DiscoveredPack pack,
        ManagedFileContentRoot contentRoot,
        string sourcePath,
        string target,
        string declaredTarget,
        PackManifest.PackManagedFileStrategy strategy,
        ManagedFileTemplateMode templateMode,
        Dictionary<string, List<ManagedRootOwner>> existingManagedTargets,
        PackInstallationRequest installationRequest,
        ResolvedPackParameters parameters,
        ManagedFileTemplateContext templateContext,
        List<ManagedFileTemplateDiagnostic> diagnostics,
        ResourceLimits resourceLimits,
        RenderedOutputBudget renderedOutputBudget
    )
    {
        var renderedContent = templateRenderer.RenderManagedFile(
            sourcePath,
            templateMode,
            parameters,
            templateContext,
            resourceLimits,
            renderedOutputBudget
        );
        if (renderedContent.Value is not { } rendered)
        {
            return ManifestOperationResult<ManagedFilePlanning>.FailureFrom(
                renderedContent,
                "Unable to render managed file.",
                renderedContent.ErrorKind
            );
        }

        var content = rendered.Contents;
        diagnostics.AddRange(rendered.Diagnostics);
        var targetPath = fileSystem.Path.GetFullPath(target, projectDirectory);
        var targetPathRelativeToProject = ProjectPath.Normalize(
            fileSystem.Path.GetRelativePath(projectDirectory, targetPath)
        );
        var existingTarget = ValidateExistingTarget(
            pack,
            target,
            targetPath,
            targetPathRelativeToProject,
            strategy,
            content,
            existingManagedTargets,
            installationRequest
        );
        if (!existingTarget.IsSuccess)
        {
            return ManifestOperationResult<ManagedFilePlanning>.FailureFrom(
                existingTarget,
                "Unable to plan managed file."
            );
        }

        return ManifestOperationResult<ManagedFilePlanning>.Success(
            new ManagedFilePlanning(
                new PlannedManagedFile(
                    pack,
                    sourcePath,
                    ProjectPath.Normalize(declaredTarget),
                    content,
                    targetPath,
                    targetPathRelativeToProject,
                    strategy,
                    CreateExternalProvenance(contentRoot, sourcePath),
                    templateMode is not ManagedFileTemplateMode.None
                ),
                KeepsUnmanagedTarget: !existingTarget.Value
            )
        );
    }

    /// <summary>
    /// Checks a target that already exists. The value is false when the target is not managed
    /// by LunaPack and the strategy leaves it unchanged, so it must not be planned.
    /// </summary>
    private ManifestOperationResult<bool> ValidateExistingTarget(
        DiscoveredPack pack,
        string target,
        string targetPath,
        string targetPathRelativeToProject,
        PackManifest.PackManagedFileStrategy strategy,
        byte[] content,
        Dictionary<string, List<ManagedRootOwner>> existingManagedTargets,
        PackInstallationRequest installationRequest
    )
    {
        if (!fileSystem.File.Exists(targetPath))
        {
            return ManifestOperationResult<bool>.Success(true);
        }

        if (
            existingManagedTargets.TryGetValue(
                targetPathRelativeToProject,
                out var existingManagedPacks
            )
        )
        {
            var ownerMatchesPack = existingManagedPacks.Any(owner =>
                owner.Kind == ManagedRootKind.Pack
                && string.Equals(owner.Name, pack.Manifest.Id, StringComparison.Ordinal)
                && (
                    installationRequest.PlanningMode == PackManagedFilePlanningMode.Update
                    || string.Equals(owner.Version, pack.Manifest.Version, StringComparison.Ordinal)
                )
            );
            var claimedByDifferentRoot = existingManagedPacks.Any(owner =>
                owner.Kind != ManagedRootKind.Pack
                || !string.Equals(owner.Name, pack.Manifest.Id, StringComparison.Ordinal)
            );
            if ((!ownerMatchesPack || claimedByDifferentRoot) && !IsMergeStrategy(strategy))
            {
                return ManifestOperationResult<bool>.Failure(
                    $"Target '{target}' is already managed by '{existingManagedPacks[0].Name}'.",
                    new PackPlanRejection(
                        PackPlanRejectionKind.OwnedTarget,
                        targetPathRelativeToProject,
                        existingManagedPacks[0]
                    )
                );
            }
        }
        else if (
            KeepsUnmanagedTarget(strategy)
            && !(
                installationRequest.AdoptExisting
                && RenderedContentMatchesTarget(content, targetPath)
            )
        )
        {
            return ManifestOperationResult<bool>.Success(false);
        }
        else if (!installationRequest.AdoptExisting && !IsMergeStrategy(strategy))
        {
            return ManifestOperationResult<bool>.Failure(
                $"Target '{target}' already exists and is not managed by LunaPack.",
                new PackPlanRejection(
                    PackPlanRejectionKind.UnmanagedTarget,
                    targetPathRelativeToProject
                )
            );
        }
        else if (!CanAdoptTarget(strategy, content, targetPath))
        {
            return ManifestOperationResult<bool>.Failure(
                $"Target '{target}' differs from the pack content and cannot be adopted.",
                new PackPlanRejection(
                    PackPlanRejectionKind.UnmanagedTarget,
                    targetPathRelativeToProject
                )
            );
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private PlannedExternalSource? CreateExternalProvenance(
        ManagedFileContentRoot contentRoot,
        string sourcePath
    ) =>
        contentRoot.External is not { } external
            ? null
            : new PlannedExternalSource(
                external.Alias,
                external.SourceName,
                external.Fingerprint,
                ProjectPath.Normalize(
                    fileSystem.Path.GetRelativePath(contentRoot.Directory, sourcePath)
                ),
                external.Ref,
                external.ResolvedCommit
            );

    private bool RenderedContentMatchesTarget(byte[] renderedContent, string targetPath) =>
        CryptographicOperations.FixedTimeEquals(
            renderedContent,
            fileSystem.File.ReadAllBytes(targetPath)
        );

    private string GetGlobBaseDirectory(string packDirectory, string glob)
    {
        var baseDirectory = packDirectory;
        var segments = ProjectPath
            .Normalize(glob)
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var segment in segments)
        {
            if (segment.IndexOfAny(['*', '?', '[']) >= 0)
            {
                break;
            }

            baseDirectory = fileSystem.Path.Combine(baseDirectory, segment);
        }

        return baseDirectory;
    }

    private bool CanAdoptTarget(
        PackManifest.PackManagedFileStrategy strategy,
        byte[] content,
        string targetPath
    ) => IsMergeStrategy(strategy) || RenderedContentMatchesTarget(content, targetPath);

    private static bool IsMergeStrategy(PackManifest.PackManagedFileStrategy strategy) =>
        ManagedFileStrategies.Default.TryGet(strategy.Type, strategy.Method, out var registered)
        && registered.IsMerge;

    private static bool KeepsUnmanagedTarget(PackManifest.PackManagedFileStrategy strategy) =>
        ManagedFileStrategies.Default.TryGet(strategy.Type, strategy.Method, out var registered)
        && registered.KeepsUnmanagedTarget;

    private sealed record SourceFile(string Path, string RelativePath);

    private sealed record ManagedFilePlanning(
        PlannedManagedFile ManagedFile,
        bool KeepsUnmanagedTarget
    );
}
