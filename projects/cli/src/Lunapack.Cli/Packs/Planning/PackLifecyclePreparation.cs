using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Planning;

internal sealed class PackLifecyclePreparation(
    IFileSystem fileSystem,
    CompositePackGraphResolver graphResolver,
    PackInstallationPlanner installationPlanner,
    PackUpdatePlanner updatePlanner,
    IProjectStateStore projectStateStore,
    CliConsole console,
    GitPackMaterializer gitPackMaterializer,
    ExternalSourceRequirementPlanner externalSourceRequirementPlanner,
    ExternalSourceMaterializer externalSourceMaterializer,
    ExternalSourceConsentCoordinator externalSourceConsentCoordinator,
    ConfiguredSourceIgnoreService? sourceIgnoreService,
    ProjectPolicyEvaluator policyEvaluator
)
{
    private readonly PackUninstallPlanner _uninstallPlanner = new(fileSystem);
    private readonly PackLifecycleReporter _reporter = new(console);
    private readonly PackRenameMigrator _renameMigrator = new(graphResolver.PackCatalog, console);

    private async Task<ManifestOperationResult<ProjectState>> LoadMigratedStateAsync(
        string projectDirectory,
        bool requireRegistryChecks = false,
        bool warnUnavailable = false,
        IReadOnlyList<ProjectConfiguration.RequestedPack>? requestedRoots = null,
        PackPlanTrace? trace = null
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        return loadedState.Value is { } state
            ? await MigrateStateAsync(
                projectDirectory,
                state,
                requireRegistryChecks,
                warnUnavailable,
                requestedRoots,
                trace
            )
            : loadedState;
    }

    private async Task<ManifestOperationResult<ProjectState>> MigrateStateAsync(
        string projectDirectory,
        ProjectState state,
        bool requireRegistryChecks = false,
        bool warnUnavailable = false,
        IReadOnlyList<ProjectConfiguration.RequestedPack>? requestedRoots = null,
        PackPlanTrace? trace = null
    )
    {
        trace?.State = state;
        var migration = AreSourcesAllowed(state)
            ? await _renameMigrator.MigrateAsync(
                projectDirectory,
                state,
                requireRegistryChecks,
                warnUnavailable,
                requestedRoots
            )
            : ManifestOperationResult<ProjectState>.Success(state);
        trace?.State = migration.Value ?? state;
        return migration;
    }

    /// <summary>
    /// Checks project policy without reporting it. A blocked source must not be contacted for
    /// renames; the calling command reports the policy result itself.
    /// </summary>
    private bool AreSourcesAllowed(ProjectState state) =>
        policyEvaluator.EvaluateConfiguration(state.Configuration).Value
            is { HasBlockingFindings: false };

    public async Task<ManifestOperationResult<bool>> IsRequestedRootInstalledAsync(
        string projectDirectory,
        PackReference packReference
    )
    {
        var savedState = await projectStateStore.LoadAsync(projectDirectory);
        if (savedState.Value is { } saved)
        {
            if (IsRequestedRoot(saved, packReference))
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            if (FindLockedPack(saved, packReference) is not null)
            {
                return ManifestOperationResult<bool>.Success(false);
            }
        }

        var loadedState = await LoadMigratedStateAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<bool>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        packReference = PackRenameMigrator.Translate(packReference, state.Renames);
        return ManifestOperationResult<bool>.Success(
            state.Configuration.Packs.Exists(pack =>
                string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
            )
        );
    }

    public async Task<
        ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>
    > FindUnresolvedRequiredParametersAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        bool includeOptional = false
    )
    {
        var loadedState = await LoadMigratedStateAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        var requestedPack = PackRenameMigrator.Translate(
            installationRequest.PackReference,
            state.Renames
        );
        var requestedPackIsInstalled = state.Configuration.Packs.Exists(pack =>
            string.Equals(pack.Id, requestedPack.Id, StringComparison.Ordinal)
        );
        if (requestedPackIsInstalled)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                $"Pack '{requestedPack.Id}' is already installed."
            );
        }

        var graph = await ResolveUninstalledGraphAsync(
            projectDirectory,
            state.Configuration,
            requestedPack,
            state.LockFile,
            state.EffectiveResourceLimits
        );
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.FindPromptable(
                resolvedGraph,
                state.Configuration,
                installationRequest with
                {
                    PackReference = PackRenameMigrator.Translate(requestedPack, resolvedGraph),
                },
                includeOptional
            )
            : ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                graph.Error ?? "Unable to resolve pack graph.",
                graph.ErrorKind
            );
    }

    public async Task<
        ManifestOperationResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>
    > PromptInstallParametersAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        bool includeOptional,
        PackParameterPromptCallback promptParameters
    )
    {
        var savedState = await projectStateStore.LoadAsync(projectDirectory);
        if (
            savedState.Value is { } saved
            && FindLockedDependency(saved, installationRequest.PackReference) is not null
        )
        {
            // The lock does not record previous parameter inputs. Keep the explicit inputs for
            // promotion validation and do not prompt for values that would require rendering.
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.Success(installationRequest.GetParameterValues());
        }

        var loadedState = savedState.Value is { } current
            ? await MigrateStateAsync(projectDirectory, current, trace: installationRequest.Trace)
            : savedState;
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(loadedState, "Unable to load project state.");
        }

        var requestedPack = PackRenameMigrator.Translate(
            installationRequest.PackReference,
            state.Renames
        );
        var graph = await ResolveUninstalledGraphAsync(
            projectDirectory,
            state.Configuration,
            requestedPack,
            state.LockFile,
            state.EffectiveResourceLimits
        );
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.Prompt(
                resolvedGraph,
                state.Configuration,
                installationRequest with
                {
                    PackReference = PackRenameMigrator.Translate(requestedPack, resolvedGraph),
                },
                includeOptional,
                console.IsInteractive,
                promptParameters
            )
            : ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(graph, "Unable to resolve pack graph.", graph.ErrorKind);
    }

    private async Task<ManifestOperationResult<ResolvedPackGraph>> ResolveUninstalledGraphAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        PackReference packReference,
        ProjectLockFile lockFile,
        ResourceLimits resourceLimits
    )
    {
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            configuration,
            packReference.Id,
            packReference.Version,
            lockFile,
            resourceLimits: resourceLimits
        );
        graph = ClassifyGraph(graph, packReference.Id);
        if (graph.Value is not { } resolvedGraph)
        {
            return ManifestOperationResult<ResolvedPackGraph>.FailureFrom(
                graph,
                "Unable to resolve pack graph.",
                graph.ErrorKind
            );
        }

        var uninstalledPacks = new List<DiscoveredPack>();
        foreach (var pack in resolvedGraph.Packs)
        {
            var installedPack = lockFile.Packs.Find(lockPack =>
                string.Equals(lockPack.Id, pack.Manifest.Id, StringComparison.Ordinal)
            );
            if (installedPack is null)
            {
                uninstalledPacks.Add(pack);
                continue;
            }

            var installedVersionConflicts = !string.Equals(
                installedPack.Version,
                pack.Manifest.Version,
                StringComparison.Ordinal
            );
            if (installedVersionConflicts)
            {
                return ManifestOperationResult<ResolvedPackGraph>.Failure(
                    $"Pack '{pack.Manifest.Id}' is already installed as version '{installedPack.Version}', which conflicts with version '{pack.Manifest.Version}'.",
                    new PackPlanRejection(
                        PackPlanRejectionKind.PackVersionConflict,
                        pack.Manifest.Id
                    )
                );
            }
        }

        return ManifestOperationResult<ResolvedPackGraph>.Success(
            resolvedGraph with
            {
                Packs = uninstalledPacks,
            }
        );
    }

    /// <param name="packId">The requested pack, or null when several packs are resolved.</param>
    private static ManifestOperationResult<ResolvedPackGraph> ClassifyGraph(
        ManifestOperationResult<ResolvedPackGraph> graph,
        string? packId
    ) =>
        graph.ErrorKind switch
        {
            ManifestOperationErrorKind.PackNotFound => graph with
            {
                Rejection = new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, packId),
            },
            ManifestOperationErrorKind.PackNotDirectlyInstallable => graph with
            {
                Rejection = new PackPlanRejection(
                    PackPlanRejectionKind.PackNotDirectlyInstallable,
                    packId
                ),
            },
            _ => graph,
        };

    public async Task<
        ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>
    > FindUpdateParametersAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    )
    {
        var loadedState = await LoadMigratedStateAsync(
            projectDirectory,
            requireRegistryChecks: true,
            requestedRoots: selectedRequestedRoots
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        var policy = EnforceProjectPolicy(state.Configuration, updateRequest.ScriptMode);
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                policy.Error ?? "Project policy blocked update parameter planning."
            );
        }

        var nextConfiguration = state.Configuration with { Packs = [.. selectedRequestedRoots] };
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            nextConfiguration,
            selectedRequestedRoots,
            state.LockFile,
            resourceLimits: state.EffectiveResourceLimits
        );
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.FindPromptable(
                resolvedGraph,
                nextConfiguration,
                updateRequest,
                includeOptional: true
            )
            : ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                graph.Error ?? "Unable to resolve pack graph.",
                graph.ErrorKind
            );
    }

    public async Task<
        ManifestOperationResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>
    > PromptUpdateParametersAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        PackParameterPromptCallback promptParameters
    )
    {
        var loadedState = await LoadMigratedStateAsync(
            projectDirectory,
            requireRegistryChecks: true,
            requestedRoots: selectedRequestedRoots,
            trace: updateRequest.Trace
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(loadedState, "Unable to load project state.");
        }

        var policy = EnforceProjectPolicy(
            state.Configuration,
            updateRequest.ScriptMode,
            updateRequest.Trace
        );
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(policy, "Project policy blocked update parameter prompting.");
        }

        var nextConfiguration = state.Configuration with { Packs = [.. selectedRequestedRoots] };
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            state.Configuration,
            selectedRequestedRoots,
            state.LockFile,
            resourceLimits: state.EffectiveResourceLimits,
            namedUpdatePackId: updateRequest.ReportRetainedRoot is null
                ? null
                : updateRequest.PackReference.Id,
            reportRetainedRoot: updateRequest.ReportRetainedRoot
        );
        graph = ClassifyGraph(graph, null);
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.Prompt(
                resolvedGraph,
                nextConfiguration,
                updateRequest,
                includeOptional: true,
                console.IsInteractive,
                promptParameters
            )
            : ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(graph, "Unable to resolve pack graph.", graph.ErrorKind);
    }

    public async Task<ManifestOperationResult<PreparedInstall>> PrepareInstallationAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        ExternalSourceConsentMode consentMode
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                loadedState.Error ?? "Unable to load project state.",
                loadedState.ErrorKind
            );
        }

        installationRequest.Trace?.State = state;
        if (FindLockedDependency(state, installationRequest.PackReference) is { } lockedPack)
        {
            return await PrepareDependencyPromotionAsync(
                projectDirectory,
                state,
                lockedPack,
                installationRequest
            );
        }

        var graphPreparation = await PrepareInstallationGraphAsync(
            projectDirectory,
            state,
            installationRequest
        );
        if (graphPreparation.Value is not { } preparedGraph)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                graphPreparation,
                "Unable to materialize Git packs."
            );
        }

        await using (preparedGraph)
        {
            installationRequest = installationRequest with
            {
                PackReference = PackRenameMigrator.Translate(
                    installationRequest.PackReference,
                    preparedGraph.Materialization.Graph,
                    preparedGraph.State.Renames
                ),
            };
            var updatePlanningRequest = installationRequest with
            {
                PlanningMode = PackManagedFilePlanningMode.Update,
            };
            var sourcePreparation = await PrepareExternalSourceMaterializationAsync(
                projectDirectory,
                preparedGraph.Materialization.Graph,
                preparedGraph.Configuration,
                updatePlanningRequest,
                installationRequest.AcceptSources,
                consentMode,
                preparedGraph.State.EffectiveResourceLimits
            );
            if (sourcePreparation.Value is not { } preparedSources)
            {
                return ManifestOperationResult<PreparedInstall>.FailureFrom(
                    sourcePreparation,
                    "Unable to materialize external sources."
                );
            }

            await using (preparedSources)
            {
                return CreatePreparedInstallation(
                    projectDirectory,
                    installationRequest.PackReference,
                    updatePlanningRequest,
                    preparedGraph,
                    preparedSources
                );
            }
        }
    }

    private async Task<ManifestOperationResult<PreparedInstall>> PrepareDependencyPromotionAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack lockedPack,
        PackInstallationRequest request
    )
    {
        var evaluation = policyEvaluator.EvaluateState(state, request.ScriptMode);
        if (evaluation.Value is not { } findings)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                evaluation,
                "Unable to evaluate project policy."
            );
        }

        request.Trace?.IsPolicyComplete = true;
        var policy = ProjectPolicyReporter.Enforce(console, findings);
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                policy,
                "Project policy blocked dependency promotion."
            );
        }

        request.Trace?.AddPolicy(findings);
        if (
            request.PackReference.Version is { } version
            && !string.Equals(version, lockedPack.Version, StringComparison.Ordinal)
        )
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                $"Pack '{lockedPack.Id}' is already installed as a dependency at version '{lockedPack.Version}', which conflicts with version '{version}'. Run 'luna install {lockedPack.Id}' to keep the installed version, or update the packs that require it first.",
                new PackPlanRejection(PackPlanRejectionKind.PackVersionConflict, lockedPack.Id)
            );
        }

        var conflictingOption = FindPromotionOptionConflict(request, lockedPack);
        if (conflictingOption is not null)
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                $"Cannot use {conflictingOption} when promoting installed dependency '{lockedPack.Id}'. Run 'luna install {lockedPack.Id}' to keep the existing installation. Change its settings separately after promotion."
            );
        }

        var eligible = await ValidatePromotionReleaseAsync(projectDirectory, state, lockedPack);
        if (!eligible.IsSuccess)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                eligible,
                "Unable to validate the locked release.",
                eligible.ErrorKind
            );
        }

        var configuration = state.Configuration with
        {
            Packs =
            [
                .. state.Configuration.Packs,
                new ProjectConfiguration.RequestedPack
                {
                    Id = lockedPack.Id,
                    Version = request.PackReference.Version,
                    Destination = lockedPack.Destination,
                },
            ],
        };
        var nextState = state with { Configuration = configuration };
        var validation = await projectStateStore.ValidateForSaveAsync(projectDirectory, nextState);
        return validation.IsSuccess
            ? ManifestOperationResult<PreparedInstall>.Success(
                new PreparedInstall.DependencyPromotion(
                    nextState,
                    new PackReference(lockedPack.Id, lockedPack.Version)
                )
            )
            : ManifestOperationResult<PreparedInstall>.Failure(
                $"Cannot promote installed dependency '{lockedPack.Id}': {validation.Error}",
                new PackPlanRejection(PackPlanRejectionKind.InvalidState)
            ) with
            {
                ErrorKind = validation.ErrorKind,
            };
    }

    private async Task<ManifestOperationResult<bool>> ValidatePromotionReleaseAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack lockedPack
    )
    {
        var resolution = await graphResolver.PackCatalog.ResolveLockedAsync(
            projectDirectory,
            state.Configuration,
            lockedPack,
            resourceLimits: state.EffectiveResourceLimits,
            requireExactRelease: true
        );
        if (resolution.Value is not { } release)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Cannot promote installed dependency '{lockedPack.Id}': {resolution.Error} Restore the recorded source and release, then retry.",
                new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, lockedPack.Id)
            ) with
            {
                ErrorKind = resolution.ErrorKind,
            };
        }

        return release.Manifest.DirectInstallable
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' is not directly installable (directInstallable is false). Keep using it through the pack that requires it.",
                new PackPlanRejection(
                    PackPlanRejectionKind.PackNotDirectlyInstallable,
                    lockedPack.Id
                )
            );
    }

    private static string? FindPromotionOptionConflict(
        PackInstallationRequest request,
        ProjectLockFile.ResolvedPack lockedPack
    ) =>
        request.Destination is not null
        && !string.Equals(request.Destination, lockedPack.Destination, StringComparison.Ordinal)
            ? "--destination"
        : request.TargetRemapping is { HasMappings: true } || request.SaveRemapping
            ? "--remap-directory, --remap-file, or --save-remap"
        : request.GetParameterValues().Count > 0 ? "--parameter"
        : request.PromptParameters ? "--prompt-parameters"
        : !request.UseProjectVariables ? "--no-variables"
        : request.SkippedVariables.Count > 0 ? "--skip-variable"
        : request.AdoptExisting ? "--adopt-existing"
        : null;

    private static ProjectLockFile.ResolvedPack? FindLockedPack(
        ProjectState state,
        PackReference packReference
    ) =>
        state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
        );

    private static ProjectLockFile.ResolvedPack? FindLockedDependency(
        ProjectState state,
        PackReference packReference
    ) => IsRequestedRoot(state, packReference) ? null : FindLockedPack(state, packReference);

    private static bool IsRequestedRoot(ProjectState state, PackReference packReference) =>
        state.Configuration.Packs.Exists(request =>
            string.Equals(request.Id, packReference.Id, StringComparison.Ordinal)
        );

    private static ManifestOperationResult<ProjectState> ApplyResolvedRenames(
        ProjectState state,
        IReadOnlyList<PackRename> renames
    )
    {
        var conflict = PackRenameMigrator.FindUncoveredInstall(state, renames)
            ?? PackRenameMigrator.FindLinkCollision(state, renames);
        if (conflict is not null)
        {
            return ManifestOperationResult<ProjectState>.Failure(conflict);
        }

        var renamed = PackRenameMigrator.AddRenames(state, renames);
        return ManifestOperationResult<ProjectState>.Success(
            renamed with
            {
                Configuration = PackRenameMigrator.RewriteTrust(renamed.Configuration, renames),
            }
        );
    }

    private async Task<
        ManifestOperationResult<PreparedPackGraphMaterialization>
    > PrepareInstallationGraphAsync(
        string projectDirectory,
        ProjectState savedState,
        PackInstallationRequest installationRequest
    )
    {
        var trace = installationRequest.Trace;
        var loadedState = await MigrateStateAsync(
            projectDirectory,
            savedState,
            warnUnavailable: true,
            trace: trace
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                loadedState,
                "An error occurred"
            );
        }

        var policy = EnforceProjectPolicy(
            state.Configuration,
            installationRequest.ScriptMode,
            trace
        );
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                policy,
                "Project policy blocked installation planning."
            );
        }

        var packReference = PackRenameMigrator.Translate(
            installationRequest.PackReference,
            state.Renames
        );
        if (IsRequestedRoot(state, packReference))
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' is already installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackAlreadyInstalled, packReference.Id)
            );
        }

        if (FindLockedPack(state, packReference) is not null)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' was found through a rename of an installed dependency. Run 'luna update' to apply the rename before adding it as a requested pack."
            );
        }

        var graph = await ResolveUninstalledGraphAsync(
            projectDirectory,
            state.Configuration,
            packReference,
            state.LockFile,
            state.EffectiveResourceLimits
        );
        if (graph.Value is not { } resolvedGraph)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                graph,
                "Unable to resolve pack graph."
            );
        }

        return await MaterializeInstallationGraphAsync(
            projectDirectory,
            installationRequest,
            state,
            resolvedGraph,
            PackRenameMigrator.Translate(packReference, resolvedGraph)
        );
    }

    private async Task<
        ManifestOperationResult<PreparedPackGraphMaterialization>
    > MaterializeInstallationGraphAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        ProjectState state,
        ResolvedPackGraph resolvedGraph,
        PackReference packReference
    )
    {
        if (resolvedGraph.Renames.Count > 0 && IsRequestedRoot(state, packReference))
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' is already installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackAlreadyInstalled, packReference.Id)
            );
        }

        if (FindLockedDependency(state, packReference) is not null)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' is already installed as a dependency under its new ID. Run 'luna install {packReference.Id}' to promote the locked release."
            );
        }

        var renamedState = ApplyResolvedRenames(state, resolvedGraph.Renames);
        if (renamedState.Value is not { } nextState)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                renamedState.Error ?? "Unable to apply pack renames."
            );
        }

        state = nextState;
        installationRequest.Trace?.State = state;
        var nextConfiguration = state.Configuration with
        {
            Packs =
            [
                .. state.Configuration.Packs,
                new ProjectConfiguration.RequestedPack
                {
                    Destination = installationRequest.Destination,
                    Id = packReference.Id,
                    Remap = installationRequest.SaveRemapping
                        ? installationRequest.TargetRemapping?.MergeInto(null)
                        : null,
                    Version = packReference.Version,
                },
            ],
        };
        var materializationResult = await gitPackMaterializer.MaterializeAsync(
            projectDirectory,
            resolvedGraph,
            nextConfiguration,
            state.EffectiveResourceLimits
        );
        if (materializationResult.Value is not { } materialization)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                materializationResult.Error ?? "Unable to materialize Git packs."
            );
        }

        return ManifestOperationResult<PreparedPackGraphMaterialization>.Success(
            new PreparedPackGraphMaterialization(state, nextConfiguration, materialization)
        );
    }

    private async Task<
        ManifestOperationResult<PreparedExternalSourceMaterialization>
    > PrepareExternalSourceMaterializationAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        PackInstallationRequest planningRequest,
        bool acceptSources,
        ExternalSourceConsentMode consentMode,
        ResourceLimits resourceLimits
    )
    {
        var selectionParameterResolution = PackParameterResolver.ResolveForSelection(
            graph,
            configuration,
            planningRequest
        );
        if (selectionParameterResolution.Value is not { } selectionParameters)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                selectionParameterResolution,
                "Unable to resolve pack parameters."
            );
        }

        var graphSelection = graph.Select(selectionParameters);
        if (graphSelection.Value is not { } selectedGraph)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                graphSelection,
                "Unable to select conditional pack references."
            );
        }

        planningRequest.Trace?.Graph = selectedGraph;

        var parameterResolution = PackParameterResolver.Resolve(
            selectedGraph,
            configuration,
            planningRequest
        );
        if (parameterResolution.Value is not { } resolvedParameters)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                parameterResolution,
                "Unable to resolve pack parameters."
            );
        }

        var externalSources = await PrepareExternalSourcesAsync(
            projectDirectory,
            selectedGraph,
            configuration,
            resolvedParameters,
            acceptSources,
            consentMode,
            planningRequest.Trace
        );
        if (externalSources.Value is not { } preparedSources)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                externalSources,
                "Unable to prepare external sources.",
                externalSources.ErrorKind
            );
        }

        var externalMaterialization = await externalSourceMaterializer.MaterializeAsync(
            projectDirectory,
            preparedSources.Requirements,
            resourceLimits
        );
        if (externalMaterialization.Value is not { } materialization)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                externalMaterialization,
                "Unable to materialize external sources."
            );
        }

        return ManifestOperationResult<PreparedExternalSourceMaterialization>.Success(
            new PreparedExternalSourceMaterialization(
                selectedGraph,
                resolvedParameters,
                preparedSources,
                materialization
            )
        );
    }

    private ManifestOperationResult<PreparedInstall> CreatePreparedInstallation(
        string projectDirectory,
        PackReference packReference,
        PackInstallationRequest planningRequest,
        PreparedPackGraphMaterialization preparedGraph,
        PreparedExternalSourceMaterialization preparedSources
    )
    {
        var installationPlan = PlanNewPackInstallation(
            projectDirectory,
            planningRequest,
            preparedGraph,
            preparedSources
        );
        if (installationPlan.Value is not { } plan)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                installationPlan,
                "Unable to plan pack installation."
            );
        }

        var updatePlan = updatePlanner.Plan(
            projectDirectory,
            preparedGraph.State.LockFile,
            plan,
            removeUnplannedManagedFiles: false
        );
        if (updatePlan.Value is not { } plannedUpdate)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                updatePlan,
                "Unable to plan managed-file update."
            );
        }

        var selectedPack = preparedSources.Graph.Packs.SingleOrDefault(pack =>
            string.Equals(pack.Manifest.Id, packReference.Id, StringComparison.Ordinal)
        );
        if (selectedPack is null)
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                $"Resolved graph does not contain requested pack '{packReference.Id}'."
            );
        }

        var materialization = preparedGraph.TransferMaterialization();
        var externalMaterialization = preparedSources.TransferMaterialization();
        return ManifestOperationResult<PreparedInstall>.Success(
            new PreparedPackInstallation(
                preparedGraph.State,
                preparedSources.Plan.CandidateConfiguration,
                preparedSources.Graph,
                plan,
                plannedUpdate with
                {
                    Renames = preparedGraph.State.Renames,
                },
                preparedSources.Parameters,
                new PackReference(selectedPack.Manifest.Id, selectedPack.Manifest.Version),
                selectedPack.SourceSelection,
                materialization,
                externalMaterialization,
                preparedSources.Plan.Requirements
            )
        );
    }

    private ManifestOperationResult<PackInstallationPlan> PlanNewPackInstallation(
        string projectDirectory,
        PackInstallationRequest planningRequest,
        PreparedPackGraphMaterialization preparedGraph,
        PreparedExternalSourceMaterialization preparedSources
    )
    {
        var installationPlan = installationPlanner.Plan(
            projectDirectory,
            preparedSources.Graph,
            preparedGraph.State.LockFile,
            preparedSources.Plan.CandidateConfiguration,
            planningRequest,
            preparedSources.Parameters,
            preparedSources.Materialization.Roots,
            preparedGraph.State.EffectiveResourceLimits
        );
        if (installationPlan.Value is not { } plan)
        {
            return ManifestOperationResult<PackInstallationPlan>.FailureFrom(
                installationPlan,
                "Unable to plan pack installation."
            );
        }

        var collision = ManagedRootInventory.FindCrossRootCollision(
            ManagedRootInventory.FromInstallationPlan(preparedSources.Graph, plan),
            preparedGraph.State.LockFile,
            fileSystem
        );
        return collision is null
            ? ManifestOperationResult<PackInstallationPlan>.Success(plan)
            : ManifestOperationResult<PackInstallationPlan>.Failure(
                collision.Describe(),
                new PackPlanRejection(
                    PackPlanRejectionKind.OwnedTarget,
                    ProjectPath.Normalize(collision.TargetPath),
                    collision.Owner
                )
            );
    }

    public async Task<ManifestOperationResult<PreparedPackUpdate>> PrepareUpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        ExternalSourceConsentMode consentMode
    )
    {
        var graphPreparation = await PrepareUpdateGraphAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest
        );
        if (graphPreparation.Value is not { } preparedGraph)
        {
            return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                graphPreparation,
                "Unable to materialize Git packs."
            );
        }

        await using (preparedGraph)
        {
            var updatePlanningRequest = updateRequest with
            {
                PlanningMode = PackManagedFilePlanningMode.Update,
            };
            var sourcePreparation = await PrepareExternalSourceMaterializationAsync(
                projectDirectory,
                preparedGraph.Materialization.Graph,
                preparedGraph.Configuration,
                updatePlanningRequest,
                updateRequest.AcceptSources,
                consentMode,
                preparedGraph.State.EffectiveResourceLimits
            );
            if (sourcePreparation.Value is not { } preparedSources)
            {
                return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                    sourcePreparation,
                    "Unable to materialize external sources.",
                    sourcePreparation.ErrorKind
                );
            }

            await using (preparedSources)
            {
                return CreatePreparedUpdate(
                    projectDirectory,
                    updatePlanningRequest,
                    preparedGraph,
                    preparedSources
                );
            }
        }
    }

    private async Task<ManifestOperationResult<ProjectState>> LoadUpdateStateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    )
    {
        var loadedState = await LoadMigratedStateAsync(
            projectDirectory,
            requireRegistryChecks: true,
            requestedRoots: selectedRequestedRoots,
            trace: updateRequest.Trace
        );
        if (loadedState.Value is not { } state)
        {
            return loadedState;
        }

        var policy = EnforceProjectPolicy(
            state.Configuration,
            updateRequest.ScriptMode,
            updateRequest.Trace
        );
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<ProjectState>.FailureFrom(
                policy,
                "Project policy blocked update planning."
            );
        }

        var driftValidation = ExternalSourceDriftValidator.Validate(state);
        if (!driftValidation.IsSuccess)
        {
            return ManifestOperationResult<ProjectState>.FailureFrom(
                driftValidation,
                "External source configuration drift was detected."
            );
        }

        return loadedState;
    }

    private async Task<
        ManifestOperationResult<PreparedPackGraphMaterialization>
    > PrepareUpdateGraphAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    )
    {
        var loadedState = await LoadUpdateStateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                loadedState,
                "Unable to load project state."
            );
        }

        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            state.Configuration,
            selectedRequestedRoots,
            state.LockFile,
            resourceLimits: state.EffectiveResourceLimits,
            namedUpdatePackId: updateRequest.ReportRetainedRoot is null
                ? null
                : updateRequest.PackReference.Id,
            reportRetainedRoot: updateRequest.ReportRetainedRoot
        );
        graph = ClassifyGraph(graph, null);
        if (graph.Value is not { } resolvedGraph)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                graph,
                "Unable to resolve pack graph."
            );
        }

        var renamedState = ApplyResolvedRenames(state, resolvedGraph.Renames);
        if (renamedState.Value is not { } nextState)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                renamedState,
                "Unable to apply pack renames."
            );
        }

        state = nextState;
        updateRequest.Trace?.State = state;
        var nextConfiguration = state.Configuration with
        {
            Packs = PackRenameMigrator.TranslateRoots(selectedRequestedRoots, resolvedGraph),
        };

        var materializationResult = await gitPackMaterializer.MaterializeAsync(
            projectDirectory,
            resolvedGraph,
            nextConfiguration,
            state.EffectiveResourceLimits
        );
        if (materializationResult.Value is not { } materialization)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                materializationResult,
                "Unable to materialize Git packs."
            );
        }

        return ManifestOperationResult<PreparedPackGraphMaterialization>.Success(
            new PreparedPackGraphMaterialization(state, nextConfiguration, materialization)
        );
    }

    private ManifestOperationResult<PreparedPackUpdate> CreatePreparedUpdate(
        string projectDirectory,
        PackInstallationRequest planningRequest,
        PreparedPackGraphMaterialization preparedGraph,
        PreparedExternalSourceMaterialization preparedSources
    )
    {
        var installationPlan = installationPlanner.Plan(
            projectDirectory,
            preparedSources.Graph,
            preparedGraph.State.LockFile,
            preparedSources.Plan.CandidateConfiguration,
            planningRequest,
            preparedSources.Parameters,
            preparedSources.Materialization.Roots,
            preparedGraph.State.EffectiveResourceLimits
        );
        if (installationPlan.Value is not { } plan)
        {
            return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                installationPlan,
                "Unable to plan pack installation."
            );
        }

        var updatePlan = updatePlanner.Plan(
            projectDirectory,
            preparedGraph.State.LockFile,
            plan,
            removeModified: planningRequest.RemoveModified
        );
        if (updatePlan.Value is not { } plannedUpdate)
        {
            return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                updatePlan,
                "Unable to plan managed-file update."
            );
        }

        var materialization = preparedGraph.TransferMaterialization();
        var externalMaterialization = preparedSources.TransferMaterialization();
        return ManifestOperationResult<PreparedPackUpdate>.Success(
            new PreparedPackUpdate(
                preparedGraph.State,
                preparedSources.Plan.CandidateConfiguration,
                preparedSources.Graph,
                plan,
                plannedUpdate with
                {
                    Renames = preparedGraph.State.Renames,
                },
                preparedSources.Parameters,
                materialization,
                externalMaterialization,
                preparedSources.Plan.Requirements
            )
        );
    }

    private async Task<
        ManifestOperationResult<ApprovedExternalSourcePlan>
    > PrepareExternalSourcesAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        ResolvedPackParameters parameters,
        bool acceptSources,
        ExternalSourceConsentMode consentMode,
        PackPlanTrace? trace
    )
    {
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources = null;
        if (sourceIgnoreService is not null)
        {
            var ignoreContext = await sourceIgnoreService.LoadAsync(projectDirectory);
            if (ignoreContext.Value is not { } context)
            {
                return ManifestOperationResult<ApprovedExternalSourcePlan>.FailureFrom(
                    ignoreContext,
                    "Unable to load local source ignore settings."
                );
            }

            ignoredSources = context.IgnoredSources;
        }

        var requirements = await externalSourceRequirementPlanner.PlanAsync(
            projectDirectory,
            graph,
            configuration,
            parameters,
            ignoredSources: ignoredSources
        );
        if (requirements.Value is not { } plan)
        {
            return ManifestOperationResult<ApprovedExternalSourcePlan>.FailureFrom(
                requirements,
                "Unable to plan external sources."
            );
        }

        trace?.ExternalSources = plan;
        var externalPolicy = EnforceMissingExternalSourcePolicy(configuration, plan, trace);
        if (!externalPolicy.IsSuccess)
        {
            return ManifestOperationResult<ApprovedExternalSourcePlan>.FailureFrom(
                externalPolicy,
                "Project policy blocked external source planning."
            );
        }

        return consentMode switch
        {
            ExternalSourceConsentMode.Preview => ExternalSourceConsentCoordinator.Preview(
                plan,
                configuration
            ),
            ExternalSourceConsentMode.Detect => ExternalSourceConsentCoordinator.Detect(
                plan,
                configuration
            ),
            _ => await externalSourceConsentCoordinator.ApproveAsync(
                plan,
                configuration,
                acceptSources
            ),
        };
    }

    private ManifestOperationResult<bool> EnforceProjectPolicy(
        ProjectConfiguration configuration,
        ScriptExecutionMode? scriptMode,
        PackPlanTrace? trace = null
    )
    {
        var evaluation = policyEvaluator.EvaluateConfiguration(configuration, scriptMode);
        if (evaluation.Value is not { } policyEvaluation)
        {
            return ManifestOperationResult<bool>.Failure(
                evaluation.Error ?? "Unable to evaluate project policy."
            );
        }

        trace?.AddPolicy(policyEvaluation);
        return ProjectPolicyReporter.Enforce(console, policyEvaluation);
    }

    private ManifestOperationResult<bool> EnforceMissingExternalSourcePolicy(
        ProjectConfiguration configuration,
        ExternalSourceRequirementPlan plan,
        PackPlanTrace? trace
    )
    {
        var evaluations = new List<ProjectPolicyEvaluation>();
        foreach (var group in plan.Groups.Where(group => !group.IsExisting))
        {
            var evaluation = policyEvaluator.EvaluateSource(
                configuration,
                group.Source,
                $"external source {group.WorkspaceSourceName}",
                group.Fingerprint.Ref
            );
            if (evaluation.Value is not { } policyEvaluation)
            {
                return ManifestOperationResult<bool>.Failure(
                    evaluation.Error ?? "Unable to evaluate external source policy."
                );
            }

            evaluations.Add(policyEvaluation);
        }

        var combined = ProjectPolicyEvaluation.Combine([.. evaluations]);
        trace?.AddPolicy(combined);
        trace?.IsPolicyComplete = true;
        return ProjectPolicyReporter.Enforce(console, combined);
    }

    public async Task<ManifestOperationResult<PreparedPackUninstall>> PrepareUninstallAsync(
        string projectDirectory,
        PackInstallationRequest hookRequest,
        bool isPreview
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                loadedState,
                "Unable to load project state."
            );
        }

        // Uninstalling must stay possible when a rename cannot be applied.
        var migration = AreSourcesAllowed(state)
            ? await _renameMigrator.MigrateAsync(
                projectDirectory,
                state,
                requireRegistryChecks: false
            )
            : loadedState;
        if (migration.Value is { } migratedState)
        {
            state = migratedState;
            if (!isPreview)
            {
                _reporter.WriteRenames(state.Renames);
            }
        }
        else
        {
            console.Warning(migration.Error ?? "Unable to apply pack renames.");
        }

        var packReference = PackRenameMigrator.Translate(hookRequest.PackReference, state.Renames);
        hookRequest.Trace?.State = state;
        var policy = EnforceProjectPolicy(
            state.Configuration,
            hookRequest.ScriptMode,
            hookRequest.Trace
        );
        hookRequest.Trace?.IsPolicyComplete = true;
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                policy,
                "Project policy blocked the uninstall."
            );
        }

        var rootRequest = ValidateUninstallRequest(state, packReference);
        if (rootRequest.Value is not { } requestedRoot)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                rootRequest,
                $"Pack '{packReference.Id}' is not installed."
            );
        }

        var planning = _uninstallPlanner.Plan(
            projectDirectory,
            state,
            requestedRoot,
            inspectRetainedFiles: isPreview,
            hookRequest.Trace
        );
        return planning.Value is { } plan
            ? await PrepareUninstallHooksAsync(
                projectDirectory,
                state,
                hookRequest with
                {
                    PackReference = packReference,
                },
                plan
            )
            : ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                planning,
                "Unable to plan pack removal."
            );
    }

    private async Task<ManifestOperationResult<PreparedPackUninstall>> PrepareUninstallHooksAsync(
        string projectDirectory,
        ProjectState state,
        PackInstallationRequest hookRequest,
        PackUninstallPlan plan
    )
    {
        var materialization = await TryMaterializeUninstallGraphAsync(
            projectDirectory,
            state,
            plan.RequestedRoot
        );
        if (!materialization.IsSuccess)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                materialization,
                "Unable to securely materialize uninstall hooks."
            );
        }

        if (materialization.Value is not { } snapshot)
        {
            return ManifestOperationResult<PreparedPackUninstall>.Success(
                new PreparedPackUninstall(
                    state,
                    plan with
                    {
                        AreHooksUnavailable = true,
                    },
                    null,
                    null
                )
            );
        }

        var lifecyclePlan = PackLifecyclePlanner.PlanRemoval(
            snapshot.Graph,
            state.LockFile,
            plan.RemovedPacks.Select(pack => pack.Id).ToHashSet(StringComparer.Ordinal)
        );
        if (!HasUninstallHooks(lifecyclePlan))
        {
            return ManifestOperationResult<PreparedPackUninstall>.Success(
                new PreparedPackUninstall(state, plan, null, snapshot)
            );
        }

        var parameters = ResolveUninstallHookParameters(
            snapshot.Graph,
            state.Configuration,
            hookRequest,
            lifecyclePlan
        );
        if (parameters.Value is not { } resolvedParameters)
        {
            await snapshot.DisposeAsync();
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                parameters,
                "Unable to resolve uninstall hook parameters."
            );
        }

        return ManifestOperationResult<PreparedPackUninstall>.Success(
            new PreparedPackUninstall(
                state,
                plan,
                new PreparedPackUninstall.HookPlan(lifecyclePlan, resolvedParameters),
                snapshot
            )
        );
    }

    private static bool HasUninstallHooks(PackLifecyclePlan plan) =>
        plan.Changes.Any(change =>
            change.IncomingPack?.Manifest.Hooks is { } hooks
            && (hooks.PreUninstall is { Count: > 0 } || hooks.PostUninstall is { Count: > 0 })
        );

    private static ManifestOperationResult<ResolvedPackParameters> ResolveUninstallHookParameters(
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        PackInstallationRequest hookRequest,
        PackLifecyclePlan plan
    )
    {
        var requiresParameters = plan.Changes.Any(change =>
            change.IncomingPack?.Manifest.Hooks is { } hooks
            && new[] { hooks.PreUninstall, hooks.PostUninstall }
                .SelectMany(declarations => declarations ?? [])
                .Any(hook =>
                    hook.Templating == true
                    || hook.Arguments.Any(argument =>
                        argument.Contains("{{", StringComparison.Ordinal)
                    )
                )
        );
        return requiresParameters
            ? PackParameterResolver.Resolve(graph, configuration, hookRequest)
            : ManifestOperationResult<ResolvedPackParameters>.Success(
                new ResolvedPackParameters(
                    new Dictionary<string, PackParameterDefinition>(StringComparer.Ordinal),
                    new Dictionary<string, ResolvedPackParameterValue>(StringComparer.Ordinal)
                )
            );
    }

    private async Task<
        ManifestOperationResult<GitPackMaterialization?>
    > TryMaterializeUninstallGraphAsync(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration.RequestedPack requestedRoot
    )
    {
        var installedRoot = state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, requestedRoot.Id, StringComparison.Ordinal)
        );
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            state.Configuration,
            requestedRoot.Id,
            installedRoot?.Version ?? requestedRoot.Version,
            state.LockFile,
            resolveLockedRootPacks: true,
            resourceLimits: state.EffectiveResourceLimits
        );
        if (graph.Value is not { } resolvedGraph)
        {
            if (graph.ErrorKind == ManifestOperationErrorKind.ResourceLimitExceeded)
            {
                return ManifestOperationResult<GitPackMaterialization?>.Failure(
                    graph.Error ?? "Unable to resolve uninstall resource budget.",
                    graph.ErrorKind
                );
            }

            _reporter.WarnUninstallHooksUnavailable(requestedRoot.Id, graph.Error);
            return ManifestOperationResult<GitPackMaterialization?>.Success(null);
        }

        var materialization = await gitPackMaterializer.MaterializeAsync(
            projectDirectory,
            resolvedGraph,
            state.Configuration,
            state.EffectiveResourceLimits
        );
        if (materialization.Value is not { } snapshot)
        {
            if (
                materialization.ErrorKind
                is ManifestOperationErrorKind.ResourceLimitExceeded
                    or ManifestOperationErrorKind.SourceIntegrityMismatch
            )
            {
                return ManifestOperationResult<GitPackMaterialization?>.Failure(
                    materialization.Error ?? "Unable to securely materialize uninstall hooks.",
                    materialization.ErrorKind
                );
            }

            _reporter.WarnUninstallHooksUnavailable(requestedRoot.Id, materialization.Error);
            return ManifestOperationResult<GitPackMaterialization?>.Success(null);
        }

        return ManifestOperationResult<GitPackMaterialization?>.Success(snapshot);
    }

    private static ManifestOperationResult<ProjectConfiguration.RequestedPack> ValidateUninstallRequest(
        ProjectState state,
        PackReference packReference
    )
    {
        var rootRequest = state.Configuration.Packs.Find(request =>
            string.Equals(request.Id, packReference.Id, StringComparison.Ordinal)
        );
        if (rootRequest is null)
        {
            return ManifestOperationResult<ProjectConfiguration.RequestedPack>.Failure(
                $"Pack '{packReference.Id}' is not installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackNotInstalled, packReference.Id)
            );
        }

        var installedPack = state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
        );
        return
            packReference.Version is null
            || string.Equals(
                installedPack?.Version,
                packReference.Version,
                StringComparison.Ordinal
            )
            ? ManifestOperationResult<ProjectConfiguration.RequestedPack>.Success(rootRequest)
            : ManifestOperationResult<ProjectConfiguration.RequestedPack>.Failure(
                $"Installed pack '{packReference.Id}' is not version '{packReference.Version}'.",
                new PackPlanRejection(PackPlanRejectionKind.PackVersionConflict, packReference.Id)
            );
    }

    private sealed class PreparedPackGraphMaterialization(
        ProjectState state,
        ProjectConfiguration configuration,
        GitPackMaterialization materialization
    ) : IAsyncDisposable
    {
        private bool _isOwnershipTransferred;

        public ProjectState State { get; } = state;

        public ProjectConfiguration Configuration { get; } = configuration;

        public GitPackMaterialization Materialization { get; } = materialization;

        public GitPackMaterialization TransferMaterialization()
        {
            _isOwnershipTransferred = true;
            return Materialization;
        }

        public ValueTask DisposeAsync() =>
            _isOwnershipTransferred ? ValueTask.CompletedTask : Materialization.DisposeAsync();
    }

    private sealed class PreparedExternalSourceMaterialization(
        ResolvedPackGraph graph,
        ResolvedPackParameters parameters,
        ApprovedExternalSourcePlan plan,
        ExternalSourceMaterialization materialization
    ) : IAsyncDisposable
    {
        private bool _isOwnershipTransferred;

        public ResolvedPackGraph Graph { get; } = graph;

        public ResolvedPackParameters Parameters { get; } = parameters;

        public ApprovedExternalSourcePlan Plan { get; } = plan;

        public ExternalSourceMaterialization Materialization { get; } = materialization;

        public ExternalSourceMaterialization TransferMaterialization()
        {
            _isOwnershipTransferred = true;
            return Materialization;
        }

        public ValueTask DisposeAsync() =>
            _isOwnershipTransferred ? ValueTask.CompletedTask : Materialization.DisposeAsync();
    }
}
