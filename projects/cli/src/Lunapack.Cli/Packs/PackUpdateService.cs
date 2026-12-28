using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs;

internal sealed class PackUpdateService(
    IFileSystem fileSystem,
    PackCatalog packCatalog,
    PackLifecycleService packLifecycleService,
    ProjectStateStore projectStateStore,
    CliConsole console,
    ISourceSwitchConfirmer? configuredSourceSwitchConfirmer = null,
    ConfiguredSourceIgnoreService? configuredSourceIgnoreService = null,
    ProjectPolicyEvaluator? configuredPolicyEvaluator = null
)
{
    private readonly ProjectPolicyEvaluator _policyEvaluator = configuredPolicyEvaluator
        ?? new ProjectPolicyEvaluator();
    private readonly ISourceSwitchConfirmer _sourceSwitchConfirmer = configuredSourceSwitchConfirmer
        ?? new DenySourceSwitchConfirmer();
    private readonly ConfiguredSourceIgnoreService? _sourceIgnoreService =
        configuredSourceIgnoreService;

    public async Task<UpdateResult> UpdateAsync(
        string projectDirectory,
        PackReference? packReference,
        bool dryRun = false,
        ScriptExecutionMode? scriptMode = null,
        bool skipInstructions = false,
        bool acceptSources = false,
        PackParameterPromptCallback? promptParameters = null,
        PackUpdateOptions? options = null,
        CancellationToken cancellationToken = default
    ) =>
        await UpdateAsync(
            projectDirectory,
            packReference,
            selectedUpdateIds: null,
            dryRun,
            scriptMode ?? ScriptExecutionMode.Prompt,
            skipInstructions,
            acceptSources,
            promptParameters,
            options ?? new PackUpdateOptions(),
            cancellationToken
        );

    public async Task<UpdateResult> UpdateSelectedAsync(
        string projectDirectory,
        IReadOnlySet<string> selectedUpdateIds,
        bool dryRun = false,
        ScriptExecutionMode? scriptMode = null,
        bool skipInstructions = false,
        bool acceptSources = false,
        PackParameterPromptCallback? promptParameters = null,
        PackUpdateOptions? options = null,
        CancellationToken cancellationToken = default
    ) =>
        await UpdateAsync(
            projectDirectory,
            packReference: null,
            selectedUpdateIds,
            dryRun,
            scriptMode ?? ScriptExecutionMode.Prompt,
            skipInstructions,
            acceptSources,
            promptParameters,
            options ?? new PackUpdateOptions(),
            cancellationToken
        );

    private async Task<UpdateResult> UpdateAsync(
        string projectDirectory,
        PackReference? packReference,
        IReadOnlySet<string>? selectedUpdateIds,
        bool dryRun,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool acceptSources,
        PackParameterPromptCallback? promptParameters,
        PackUpdateOptions options,
        CancellationToken cancellationToken
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return UpdateResult.Failure(loadedState.Error ?? "Unable to load project state.");
        }

        options.Trace?.State = state;
        if (state.Configuration.Sources.Count == 0)
        {
            return UpdateResult.Failure("No sources are configured.");
        }

        var policy = EnforcePolicy(state, scriptMode, options.Trace);
        if (!policy.IsSuccess)
        {
            return UpdateResult.FailureFrom(policy, "Project policy blocked the update.");
        }

        var migration = await MigrateRenamesAsync(projectDirectory, state, packReference);
        if (migration.Value is not { } migratedState)
        {
            return UpdateResult.Failure(migration.Error ?? "Unable to check for renamed packs.");
        }

        state = migratedState;
        options.Trace?.State = state;
        packReference = packReference is null
            ? null
            : PackRenameMigrator.Translate(packReference, state.Renames);
        if (DescribeOtherRenamedVersion(state, packReference) is { } otherVersion)
        {
            return UpdateResult.Failure(otherVersion);
        }

        selectedUpdateIds = TranslateSelectedUpdateIds(state, selectedUpdateIds);
        var catalog = await BrowseUpdateCatalogAsync(
            projectDirectory,
            state,
            packReference,
            selectedUpdateIds,
            cancellationToken
        );
        if (catalog.Value is not { } catalogPacks)
        {
            return UpdateResult.Failure(catalog.Error ?? "Unable to browse pack sources.");
        }

        var cachedPromptParameters = CachePromptedParameters(promptParameters);

        return packReference is { } reference
            ? await UpdateNamedAsync(
                projectDirectory,
                state,
                catalogPacks,
                reference,
                dryRun,
                scriptMode,
                skipInstructions,
                acceptSources,
                cachedPromptParameters,
                options with
                {
                    ReportRetainedRoot = CreateRetainedRootReporter(),
                },
                cancellationToken
            )
            : await UpdateAllAsync(
                projectDirectory,
                state,
                catalogPacks,
                selectedUpdateIds,
                dryRun,
                scriptMode,
                skipInstructions,
                acceptSources,
                cachedPromptParameters,
                options,
                cancellationToken
            );
    }

    private static HashSet<string>? TranslateSelectedUpdateIds(
        ProjectState state,
        IReadOnlySet<string>? selectedUpdateIds
    ) =>
        selectedUpdateIds
            ?.Select(id =>
                PackRenameMigrator.Translate(new PackReference(id, null), state.Renames).Id
            )
            .ToHashSet(StringComparer.Ordinal);

    private Task<ManifestOperationResult<ProjectState>> MigrateRenamesAsync(
        string projectDirectory,
        ProjectState state,
        PackReference? packReference
    ) =>
        new PackRenameMigrator(packCatalog, console).MigrateAsync(
            projectDirectory,
            state,
            requireRegistryChecks: true,
            requestedRoots: packReference?.Version is { } version
                ? ReplaceRootVersion(state, packReference.Id, version)
                : null
        );

    private ManifestOperationResult<bool> EnforcePolicy(
        ProjectState state,
        ScriptExecutionMode scriptMode,
        PackPlanTrace? trace
    )
    {
        var policy = _policyEvaluator.EvaluateConfiguration(state.Configuration, scriptMode);
        if (policy.Value is not { } policyEvaluation)
        {
            return ManifestOperationResult<bool>.Failure(
                policy.Error ?? "Unable to evaluate project policy."
            );
        }

        trace?.AddPolicy(policyEvaluation);
        return ProjectPolicyReporter.Enforce(console, policyEvaluation);
    }

    private Task<string?> GetNamedIntegrityErrorAsync(
        string projectDirectory,
        ProjectState state,
        NamedPackUpdate update
    ) =>
        GetLockedOciIntegrityErrorAsync(
            projectDirectory,
            state,
            update.CurrentPack.Id,
            new CatalogManifestBudget(state.EffectiveResourceLimits)
        );

    private async Task<
        ManifestOperationResult<IReadOnlyList<CatalogPack>>
    > BrowseUpdateCatalogAsync(
        string projectDirectory,
        ProjectState state,
        PackReference? packReference,
        IReadOnlySet<string>? selectedUpdateIds,
        CancellationToken cancellationToken
    )
    {
        if (_sourceIgnoreService is not null && packReference?.Version is null)
        {
            var rootIds = state
                .Configuration.Packs.Select(root => root.Id)
                .Where(id =>
                    (
                        packReference is null
                        || string.Equals(id, packReference.Id, StringComparison.Ordinal)
                    ) && (selectedUpdateIds is null || selectedUpdateIds.Contains(id))
                )
                .ToHashSet(StringComparer.Ordinal);
            var ignoredLockedPack = await _sourceIgnoreService.FindIgnoredLockedPackErrorAsync(
                projectDirectory,
                state.Configuration,
                state.LockFile.Packs.Where(pack => rootIds.Contains(pack.Id))
            );
            if (!ignoredLockedPack.IsSuccess)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    ignoredLockedPack.Error ?? "Unable to check local source ignore settings."
                );
            }

            if (ignoredLockedPack.Value is { } ignoredError)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(ignoredError);
            }
        }

        var requestedPacks = CreateRequestedPacks(state, packReference, selectedUpdateIds);
        return await packCatalog.BrowseForUpdatesAsync(
            projectDirectory,
            state.Configuration,
            requestedPacks,
            state.EffectiveResourceLimits,
            cancellationToken: cancellationToken
        );
    }

    private static Dictionary<string, string?> CreateRequestedPacks(
        ProjectState state,
        PackReference? packReference,
        IReadOnlySet<string>? selectedUpdateIds
    )
    {
        var requestedPacks = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (packReference is { } requestedPack)
        {
            requestedPacks[requestedPack.Id] = requestedPack.Version;
        }
        else
        {
            foreach (
                var root in state.Configuration.Packs.Where(root =>
                    selectedUpdateIds is null || selectedUpdateIds.Contains(root.Id)
                )
            )
            {
                requestedPacks[root.Id] = null;
            }
        }

        return requestedPacks;
    }

    internal static PackParameterPromptCallback? CachePromptedParameters(
        PackParameterPromptCallback? promptParameters
    )
    {
        if (promptParameters is null)
        {
            return null;
        }

        var cached = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        return prompts =>
        {
            var missing = prompts.Where(prompt => !cached.ContainsKey(prompt.Id)).ToList();
            if (missing.Count > 0)
            {
                foreach (var (name, values) in promptParameters(missing))
                {
                    cached[name] = values;
                }
            }

            return prompts
                .Where(prompt => cached.ContainsKey(prompt.Id))
                .ToDictionary(
                    prompt => prompt.Id,
                    prompt => cached[prompt.Id],
                    StringComparer.Ordinal
                );
        };
    }

    private async Task<UpdateResult> UpdateNamedAsync(
        string projectDirectory,
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        PackReference packReference,
        bool dryRun,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool acceptSources,
        PackParameterPromptCallback? promptParameters,
        PackUpdateOptions options,
        CancellationToken cancellationToken
    )
    {
        if (
            packReference.Version is null
            && DescribeUncoveredRename(state, catalog, packReference.Id) is { } uncovered
        )
        {
            return UpdateResult.Failure(uncovered);
        }

        var selectedUpdate = SelectNamedUpdate(state, catalog, packReference);
        if (selectedUpdate.Value is not { } update)
        {
            return UpdateResult.FailureFrom(
                selectedUpdate,
                $"Pack '{packReference.Id}' is unavailable."
            );
        }

        if (
            update.IsCurrent
            && update.SelectedPack.SourceIdentity == update.CurrentPack.SourceIdentity
        )
        {
            var integrityError = await GetNamedIntegrityErrorAsync(projectDirectory, state, update);
            if (integrityError is not null)
            {
                return UpdateResult.Failure(integrityError);
            }
        }

        var renamedFrom = FindRenamedFrom(state, update.RequestedRoot.Id);
        var isRenameOnly = update.IsCurrent && state.Renames.Count > 0;
        if (isRenameOnly && packReference.Version is null)
        {
            // A rename is not a version change, so an existing pin stays.
            update = update with { NextRequestedRoot = update.RequestedRoot };
        }

        if (GetTerminalNamedUpdateResult(update, isRenameOnly, dryRun) is { } terminalResult)
        {
            return terminalResult;
        }

        var nextRequestedRoots = ReplaceRoot(state, update.NextRequestedRoot);
        var outcome = CreateNamedOutcome(update, isRenameOnly, renamedFrom);
        if (update.IsCurrent && !isRenameOnly)
        {
            var previewResult = await PreviewCurrentExternalUpdateAsync(
                projectDirectory,
                nextRequestedRoots,
                update.NextRequestedRoot,
                outcome,
                dryRun,
                scriptMode,
                skipInstructions,
                acceptSources,
                promptParameters,
                options,
                cancellationToken
            );
            if (previewResult is not null)
            {
                return previewResult;
            }
        }

        var result = await ApplyAsync(
            projectDirectory,
            nextRequestedRoots,
            update.NextRequestedRoot,
            [outcome],
            dryRun ? UpdateStep.Preview : UpdateStep.Apply,
            scriptMode,
            skipInstructions,
            acceptSources,
            promptParameters,
            options,
            cancellationToken: cancellationToken
        );
        return result with { ProposedSourceSwitch = dryRun ? update.SourceSwitch : null };
    }

    private Action<DiscoveredPack> CreateRetainedRootReporter()
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        return pack =>
        {
            if (reported.Add(pack.Manifest.Id))
            {
                console.Warning(
                    $"Keeping '{pack.Manifest.Id}@{pack.Manifest.Version}' from its locked source '{pack.SourceName}'. "
                        + "It is still requested in lunapack.yml but is no longer directly installable. "
                        + $"Run 'luna uninstall {pack.Manifest.Id}' if you no longer want it as a direct request."
                );
            }
        };
    }

    private static UpdateOutcome CreateNamedOutcome(
        NamedPackUpdate update,
        bool isRenameOnly,
        string? renamedFrom
    ) =>
        new(
            update.RequestedRoot.Id,
            update.CurrentPack.Version,
            update.SelectedPack.Manifest.Version,
            // The operation may only apply renames of other packs.
            IsCurrent: isRenameOnly
                && renamedFrom is null
                && !PackUpdateSelectionService.NeedsExternalSourceRefresh(
                    update.CurrentPack,
                    update.SelectedPack
                ),
            update.SourceSelection,
            renamedFrom
        );

    private static List<ProjectConfiguration.RequestedPack> ReplaceRoot(
        ProjectState state,
        ProjectConfiguration.RequestedPack nextRoot
    ) =>
        [
            .. state.Configuration.Packs.Select(root =>
                string.Equals(root.Id, nextRoot.Id, StringComparison.Ordinal) ? nextRoot : root
            ),
        ];

    private static List<ProjectConfiguration.RequestedPack> ReplaceRootVersion(
        ProjectState state,
        string packId,
        string version
    ) =>
        [
            .. state.Configuration.Packs.Select(root =>
                string.Equals(root.Id, packId, StringComparison.Ordinal)
                    ? root with
                    {
                        Version = version,
                    }
                    : root
            ),
        ];

    /// <summary>
    /// Explains a request for the earlier ID in a version that was not renamed, although the
    /// installed version was.
    /// </summary>
    private static string? DescribeOtherRenamedVersion(ProjectState state, PackReference? reference)
    {
        var rename = state.Renames.FirstOrDefault(rename =>
            string.Equals(rename.OldId, reference?.Id, StringComparison.Ordinal)
        );
        return rename is null
            ? null
            : $"Pack '{rename.OldId}' was renamed to '{rename.NewId}' at version '{rename.Version}', which is installed. Use '{rename.NewId}@{reference!.Version}' to select another version.";
    }

    private static List<ProjectConfiguration.RequestedPack> UnpinRoots(
        ProjectState state,
        HashSet<string> packIds
    ) =>
        [
            .. state.Configuration.Packs.Select(root =>
                packIds.Contains(root.Id) ? root with { Version = null } : root
            ),
        ];

    private static IEnumerable<UpdateOutcome> CreateRenameOutcomes(
        ProjectState state,
        HashSet<string> versionUpdateIds,
        Dictionary<string, ProjectLockFile.ResolvedPack> currentPacks
    ) =>
        state
            .Configuration.Packs.Where(root => !versionUpdateIds.Contains(root.Id))
            .Select(root => (Pack: currentPacks[root.Id], From: FindRenamedFrom(state, root.Id)))
            .Where(renamed => renamed.From is not null)
            .Select(renamed => new UpdateOutcome(
                renamed.Pack.Id,
                renamed.Pack.Version,
                renamed.Pack.Version,
                IsCurrent: false,
                RenamedFrom: renamed.From
            ));

    private static string? FindRenamedFrom(ProjectState state, string packId) =>
        state
            .Renames.FirstOrDefault(rename =>
                string.Equals(rename.NewId, packId, StringComparison.Ordinal)
            )
            ?.OldId;

    private static string? DescribeUncoveredRename(
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        string packId
    ) =>
        state.LockFile.Packs.Find(pack => string.Equals(pack.Id, packId, StringComparison.Ordinal))
            is { } current
            ? new PackRedirectIndex(catalog).DescribeUncoveredInstall(
                current.SourceIdentity,
                current.Id,
                current.Version
            )
            : null;

    private UpdateResult? GetTerminalNamedUpdateResult(
        NamedPackUpdate update,
        bool isRenameOnly,
        bool dryRun
    )
    {
        if (
            update.IsCurrent
            && !isRenameOnly
            && !PackUpdateSelectionService.NeedsExternalSourceRefresh(
                update.CurrentPack,
                update.SelectedPack
            )
        )
        {
            return UpdateResult.Success(
                [
                    new UpdateOutcome(
                        update.RequestedRoot.Id,
                        update.CurrentPack.Version,
                        update.SelectedPack.Manifest.Version,
                        IsCurrent: true,
                        update.SourceSelection
                    ),
                ],
                dryRun ? new PackUpdatePlan([]) : null
            );
        }

        if (dryRun || update.SourceSwitch is not { } sourceSwitch)
        {
            return null;
        }

        var sourceSwitchConfirmed = _sourceSwitchConfirmer.Confirm(sourceSwitch);
        if (!sourceSwitchConfirmed)
        {
            return UpdateResult.Failure(
                $"Source switch for pack '{sourceSwitch.PackId}' was not confirmed."
            );
        }

        return null;
    }

    private async Task<UpdateResult?> PreviewCurrentExternalUpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> nextRequestedRoots,
        ProjectConfiguration.RequestedPack nextRequestedRoot,
        UpdateOutcome outcome,
        bool dryRun,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool acceptSources,
        PackParameterPromptCallback? promptParameters,
        PackUpdateOptions options,
        CancellationToken cancellationToken
    )
    {
        var preview = await ApplyAsync(
            projectDirectory,
            nextRequestedRoots,
            nextRequestedRoot,
            [outcome],
            dryRun ? UpdateStep.Preview : UpdateStep.Check,
            scriptMode,
            skipInstructions,
            acceptSources,
            promptParameters,
            options,
            savesState: plan => !IsUnchanged(plan),
            cancellationToken: cancellationToken
        );
        if (preview.Error is not null || preview.IsLifecycleFailure)
        {
            return preview;
        }

        if (IsUnchanged(preview.FileChangePlan))
        {
            return UpdateResult.Success(
                [outcome with { IsCurrent = true }],
                dryRun ? preview.FileChangePlan : null
            );
        }

        return dryRun ? preview : null;
    }

    private static ManifestOperationResult<NamedPackUpdate> SelectNamedUpdate(
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        PackReference packReference
    )
    {
        var requestedRoot = state.Configuration.Packs.Find(request =>
            string.Equals(request.Id, packReference.Id, StringComparison.Ordinal)
        );
        if (requestedRoot is null)
        {
            return ManifestOperationResult<NamedPackUpdate>.Failure(
                $"Pack '{packReference.Id}' is not installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackNotInstalled, packReference.Id)
            );
        }

        var currentPack = state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
        );
        if (currentPack is null)
        {
            return ManifestOperationResult<NamedPackUpdate>.Failure(
                $"Lock file does not contain requested pack '{packReference.Id}'."
            );
        }

        var selected = packReference.Version is null
            ? SelectOrdinaryUpdate(currentPack, catalog)
            : LockedSourceUpdateSelector.SelectExplicit(
                currentPack,
                catalog,
                packReference.Version
            );
        if (selected.Value is not { } selection)
        {
            return ManifestOperationResult<NamedPackUpdate>.Failure(
                selected.Error ?? $"Pack '{packReference.Id}' is unavailable.",
                new PackPlanRejection(
                    selected.ErrorKind == ManifestOperationErrorKind.PackNotDirectlyInstallable
                        ? PackPlanRejectionKind.PackNotDirectlyInstallable
                        : PackPlanRejectionKind.PackUnavailable,
                    packReference.Id
                )
            );
        }

        var isCurrent = PackUpdateSelectionService.IsCurrent(currentPack, selection.Candidate);
        if (!isCurrent.IsSuccess)
        {
            return ManifestOperationResult<NamedPackUpdate>.Failure(
                isCurrent.Error ?? "Unable to compare pack versions."
            );
        }

        var nextRequestedRoot = requestedRoot with
        {
            Version = packReference.Version is null ? null : selection.Candidate.Manifest.Version,
        };
        return ManifestOperationResult<NamedPackUpdate>.Success(
            new NamedPackUpdate(
                requestedRoot,
                currentPack,
                selection.Candidate,
                nextRequestedRoot,
                isCurrent.Value,
                selection.SourceSwitch,
                PackCatalog.GetSourceSelection(catalog, selection.Candidate)
            )
        );
    }

    private static ManifestOperationResult<LockedSourceUpdateSelector.ExplicitSelection> SelectOrdinaryUpdate(
        ProjectLockFile.ResolvedPack currentPack,
        IReadOnlyList<CatalogPack> catalog
    )
    {
        var selectedPack = LockedSourceUpdateSelector.SelectOrdinary(currentPack, catalog);
        return selectedPack is { } candidate
            ? ManifestOperationResult<LockedSourceUpdateSelector.ExplicitSelection>.Success(
                new LockedSourceUpdateSelector.ExplicitSelection(candidate, null)
            )
            : ManifestOperationResult<LockedSourceUpdateSelector.ExplicitSelection>.Failure(
                $"Pack '{currentPack.Id}' is unavailable from its locked source.",
                // Only packs that are directly installable were considered.
                catalog.Any(candidate =>
                    string.Equals(candidate.Manifest.Id, currentPack.Id, StringComparison.Ordinal)
                    && candidate.SourceIdentity == currentPack.SourceIdentity
                )
                    ? ManifestOperationErrorKind.PackNotDirectlyInstallable
                    : ManifestOperationErrorKind.General
            );
    }

    private async Task<UpdateResult> UpdateAllAsync(
        string projectDirectory,
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        IReadOnlySet<string>? selectedUpdateIds,
        bool dryRun,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool acceptSources,
        PackParameterPromptCallback? promptParameters,
        PackUpdateOptions options,
        CancellationToken cancellationToken
    )
    {
        var selectedUpdates = SelectVersionUpdates(state, catalog, selectedUpdateIds);
        if (selectedUpdates.Value is not { } updates)
        {
            return UpdateResult.Failure(selectedUpdates.Error ?? "Unable to select updates.");
        }

        var versionUpdateIds = updates
            .Select(update => update.RequestedRoot.Id)
            .ToHashSet(StringComparer.Ordinal);
        var currentPacks = state.LockFile.Packs.ToDictionary(
            pack => pack.Id,
            StringComparer.Ordinal
        );
        var integrityError = await ValidateUnchangedRootOciIntegrityAsync(
            projectDirectory,
            state,
            selectedUpdateIds,
            versionUpdateIds,
            currentPacks
        );
        if (integrityError is not null)
        {
            return UpdateResult.Failure(integrityError);
        }

        var externalRefreshRoots = SelectExternalRefreshRoots(
            state,
            catalog,
            selectedUpdateIds,
            versionUpdateIds,
            currentPacks
        );
        var hasRenames = state.Renames.Count > 0 && state.Configuration.Packs.Count > 0;
        if (updates.Count == 0 && externalRefreshRoots.Count == 0 && !hasRenames)
        {
            return UpdateResult.Success([], dryRun ? new PackUpdatePlan([]) : null);
        }

        var nextRequestedRoots = UnpinRoots(state, versionUpdateIds);
        var outcomes = CreateUpdateOutcomes(state, updates, catalog);
        outcomes.AddRange(CreateRenameOutcomes(state, versionUpdateIds, currentPacks));
        if (externalRefreshRoots.Count > 0)
        {
            var previewResult = await PreviewExternalRefreshAsync(
                projectDirectory,
                nextRequestedRoots,
                externalRefreshRoots,
                currentPacks,
                updates.Count + state.Renames.Count,
                outcomes,
                dryRun,
                scriptMode,
                skipInstructions,
                acceptSources,
                promptParameters,
                options,
                cancellationToken
            );
            if (previewResult is not null)
            {
                return previewResult;
            }
        }

        return await ApplyAsync(
            projectDirectory,
            nextRequestedRoots,
            nextRequestedRoots[0],
            outcomes,
            dryRun ? UpdateStep.Preview : UpdateStep.Apply,
            scriptMode,
            skipInstructions,
            acceptSources,
            promptParameters,
            options,
            cancellationToken: cancellationToken
        );
    }

    private async Task<string?> GetLockedOciIntegrityErrorAsync(
        string projectDirectory,
        ProjectState state,
        string packId,
        CatalogManifestBudget manifestBudget
    )
    {
        foreach (var lockedPack in PackRenameMigrator.FindOriginalLockedPacks(state, packId))
        {
            if (lockedPack.OciSource is null)
            {
                continue;
            }

            var observed = await packCatalog.ResolveLockedOciTagAsync(
                projectDirectory,
                state.Configuration,
                lockedPack,
                state.EffectiveResourceLimits,
                manifestBudget
            );
            if (!observed.IsSuccess)
            {
                return observed.Error
                    ?? $"Unable to verify locked OCI release '{lockedPack.Id}@{lockedPack.Version}'.";
            }

            var violation = PackUpdateSelectionService.CompareLockedOciRelease(
                state,
                lockedPack,
                observed.Value
            );
            if (violation is not null)
            {
                return violation.Message;
            }
        }

        return null;
    }

    private async Task<string?> ValidateUnchangedRootOciIntegrityAsync(
        string projectDirectory,
        ProjectState state,
        IReadOnlySet<string>? selectedUpdateIds,
        HashSet<string> versionUpdateIds,
        Dictionary<string, ProjectLockFile.ResolvedPack> currentPacks
    )
    {
        var manifestBudget = new CatalogManifestBudget(state.EffectiveResourceLimits);
        foreach (var requestedRoot in state.Configuration.Packs)
        {
            if (
                versionUpdateIds.Contains(requestedRoot.Id)
                || (selectedUpdateIds is not null && !selectedUpdateIds.Contains(requestedRoot.Id))
                || !currentPacks.TryGetValue(requestedRoot.Id, out var currentPack)
            )
            {
                continue;
            }

            var integrityError = await GetLockedOciIntegrityErrorAsync(
                projectDirectory,
                state,
                currentPack.Id,
                manifestBudget
            );
            if (integrityError is not null)
            {
                return integrityError;
            }
        }

        return null;
    }

    private static ManifestOperationResult<List<AvailablePackUpdate>> SelectVersionUpdates(
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        IReadOnlySet<string>? selectedUpdateIds
    )
    {
        var selected = PackUpdateSelectionService.SelectAvailable(state, catalog);
        if (selected.Value is not { } availableUpdates)
        {
            return ManifestOperationResult<List<AvailablePackUpdate>>.Failure(
                selected.Error ?? "Unable to select available updates."
            );
        }

        var updates = availableUpdates.ToList();
        if (selectedUpdateIds is not null)
        {
            updates.RemoveAll(update => !selectedUpdateIds.Contains(update.RequestedRoot.Id));
        }

        return ManifestOperationResult<List<AvailablePackUpdate>>.Success(updates);
    }

    private static List<UpdateOutcome> CreateUpdateOutcomes(
        ProjectState state,
        IEnumerable<AvailablePackUpdate> updates,
        IReadOnlyList<CatalogPack> catalog
    ) =>
        [
            .. updates.Select(update => new UpdateOutcome(
                update.RequestedRoot.Id,
                update.Current.Version,
                update.Latest.Manifest.Version,
                IsCurrent: false,
                PackCatalog.GetSourceSelection(catalog, update.Latest),
                FindRenamedFrom(state, update.RequestedRoot.Id)
            )),
        ];

    private static List<ProjectConfiguration.RequestedPack> SelectExternalRefreshRoots(
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        IReadOnlySet<string>? selectedUpdateIds,
        HashSet<string> versionUpdateIds,
        Dictionary<string, ProjectLockFile.ResolvedPack> currentPacks
    ) =>
        [
            .. state.Configuration.Packs.Where(root =>
                !versionUpdateIds.Contains(root.Id)
                && (selectedUpdateIds is null || selectedUpdateIds.Contains(root.Id))
                && currentPacks.TryGetValue(root.Id, out var current)
                && PackUpdateSelectionService.NeedsExternalSourceRefresh(
                    current,
                    LockedSourceUpdateSelector.SelectOrdinary(current, catalog)
                )
            ),
        ];

    private async Task<UpdateResult?> PreviewExternalRefreshAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> nextRequestedRoots,
        List<ProjectConfiguration.RequestedPack> externalRefreshRoots,
        Dictionary<string, ProjectLockFile.ResolvedPack> currentPacks,
        int versionUpdateCount,
        List<UpdateOutcome> outcomes,
        bool dryRun,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool acceptSources,
        PackParameterPromptCallback? promptParameters,
        PackUpdateOptions options,
        CancellationToken cancellationToken
    )
    {
        var externalOutcomes = externalRefreshRoots
            .Select(root => currentPacks[root.Id])
            .Select(pack => new UpdateOutcome(
                pack.Id,
                pack.Version,
                pack.Version,
                IsCurrent: false
            ))
            .ToList();
        var preview = await ApplyAsync(
            projectDirectory,
            nextRequestedRoots,
            externalRefreshRoots[0],
            [.. outcomes, .. externalOutcomes],
            dryRun ? UpdateStep.Preview : UpdateStep.Check,
            scriptMode,
            skipInstructions,
            acceptSources,
            promptParameters,
            options,
            savesState: plan => versionUpdateCount > 0 || !IsUnchanged(plan),
            cancellationToken: cancellationToken
        );
        if (preview.Error is not null || preview.IsLifecycleFailure)
        {
            return preview;
        }

        if (versionUpdateCount == 0 && IsUnchanged(preview.FileChangePlan))
        {
            return UpdateResult.Success([], dryRun ? preview.FileChangePlan : null);
        }

        if (versionUpdateCount == 0)
        {
            outcomes.AddRange(externalOutcomes);
        }

        return dryRun
            ? UpdateResult.Success(outcomes, preview.FileChangePlan ?? new PackUpdatePlan([]))
            : null;
    }

    /// <summary>
    /// A proposed source changes the project even when all its files are the same as before. A
    /// check without a plan stopped at such a source.
    /// </summary>
    private static bool IsUnchanged(PackUpdatePlan? plan) =>
        plan is { Actions.Count: 0, ExternalSources: null or { Proposed.Count: 0 } };

    /// <param name="savesState">
    /// Decides whether the preview also checks that the planned state can be saved.
    /// When null, the preview always checks.
    /// </param>
    private async Task<UpdateResult> ApplyAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        ProjectConfiguration.RequestedPack updateRequestRoot,
        IReadOnlyList<UpdateOutcome> outcomes,
        UpdateStep step,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        bool acceptSources,
        PackParameterPromptCallback? promptParameters,
        PackUpdateOptions options,
        Func<PackUpdatePlan, bool>? savesState = null,
        CancellationToken cancellationToken = default
    )
    {
        var updateRequestResult = CreateUpdateRequest(
            projectDirectory,
            updateRequestRoot,
            scriptMode,
            skipInstructions,
            options
        );
        if (updateRequestResult.Value is not { } updateRequest)
        {
            return UpdateResult.Failure(
                updateRequestResult.Error ?? "Unable to create update request."
            );
        }

        updateRequest = ConfigureUpdateRequest(updateRequest, acceptSources, options);
        selectedRequestedRoots = ApplySavedRemapping(
            selectedRequestedRoots,
            updateRequestRoot,
            updateRequest,
            options.SaveRemapping
        );
        if (promptParameters is not null)
        {
            var parameters = await packLifecycleService.PromptUpdateParametersAsync(
                projectDirectory,
                selectedRequestedRoots,
                updateRequest,
                promptParameters
            );
            if (parameters.Value is not { } promptedValues)
            {
                return UpdateResult.FailureFrom(parameters, "Unable to resolve update parameters.");
            }

            updateRequest = updateRequest with { ParameterValues = promptedValues };
        }

        if (step is not UpdateStep.Apply)
        {
            var plannedUpdate =
                step is UpdateStep.Check
                    ? await packLifecycleService.CheckUpdateAsync(
                        projectDirectory,
                        selectedRequestedRoots,
                        updateRequest
                    )
                    : await packLifecycleService.DryRunUpdateAsync(
                        projectDirectory,
                        selectedRequestedRoots,
                        updateRequest,
                        savesState
                    );
            if (
                step is UpdateStep.Check
                && plannedUpdate.ErrorKind
                    == ManifestOperationErrorKind.ExternalSourceApprovalRequired
            )
            {
                // There is something to apply, and applying it asks for approval.
                return UpdateResult.Success(outcomes);
            }

            return plannedUpdate.Value is { } updatePlan
                ? UpdateResult.Success(outcomes, updatePlan)
                : UpdateResult.FailureFrom(plannedUpdate, "Unable to plan pack update.");
        }

        PackUpdatePlan? appliedPlan = null;
        var exitCode = await packLifecycleService.UpdateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            plan => appliedPlan = plan,
            cancellationToken
        );
        return exitCode == 0
            ? UpdateResult.Success(outcomes, appliedPlan)
            : UpdateResult.LifecycleFailure();
    }

    private static PackInstallationRequest ConfigureUpdateRequest(
        PackInstallationRequest request,
        bool acceptSources,
        PackUpdateOptions options
    ) =>
        request with
        {
            AcceptSources = acceptSources,
            RemoveModified = options.RemoveModified,
            Trace = options.Trace,
            ReportRetainedRoot = options.ReportRetainedRoot,
        };

    private static IReadOnlyList<ProjectConfiguration.RequestedPack> ApplySavedRemapping(
        IReadOnlyList<ProjectConfiguration.RequestedPack> requestedRoots,
        ProjectConfiguration.RequestedPack updateRequestRoot,
        PackInstallationRequest updateRequest,
        bool saveRemapping
    ) =>
        saveRemapping
            ?
            [
                .. requestedRoots.Select(root =>
                    string.Equals(root.Id, updateRequestRoot.Id, StringComparison.Ordinal)
                        ? root with
                        {
                            Remap = updateRequest.TargetRemapping?.MergeInto(root.Remap),
                        }
                        : root
                ),
            ]
            : requestedRoots;

    private ManifestOperationResult<PackInstallationRequest> CreateUpdateRequest(
        string projectDirectory,
        ProjectConfiguration.RequestedPack requestedRoot,
        ScriptExecutionMode scriptMode,
        bool skipInstructions,
        PackUpdateOptions options
    ) =>
        PackInstallationRequest.Create(
            fileSystem,
            projectDirectory,
            requestedRoot.Version is null
                ? requestedRoot.Id
                : $"{requestedRoot.Id}@{requestedRoot.Version}",
            requestedRoot.Destination,
            adoptExisting: false,
            options.Parameters,
            options.NoVariables,
            options.SkippedVariables,
            options.DirectoryRemappings,
            options.FileRemappings,
            scriptMode,
            skipInstructions,
            options.SaveRemapping,
            options.AllowHiddenCharacters
        );

    private enum UpdateStep
    {
        /// <summary>Change the project. Only this step asks for source approval.</summary>
        Apply,

        /// <summary>Plan the changes for a dry run.</summary>
        Preview,

        /// <summary>Find out before a real update whether there is anything to apply.</summary>
        Check,
    }

    internal sealed record UpdateResult(
        IReadOnlyList<UpdateOutcome> Outcomes,
        string? Error,
        bool IsLifecycleFailure,
        PackUpdatePlan? FileChangePlan,
        LockedSourceUpdateSelector.SourceSwitch? ProposedSourceSwitch
    )
    {
        /// <summary>
        /// Gets why the plan was rejected, when the failure is a planning decision.
        /// </summary>
        public PackPlanRejection? Rejection { get; init; }

        public static UpdateResult Failure(string error, PackPlanRejection? rejection = null) =>
            new([], error, false, null, null) { Rejection = rejection };

        public static UpdateResult FailureFrom<TCause>(
            ManifestOperationResult<TCause> cause,
            string fallbackError
        ) => Failure(cause.Error ?? fallbackError, cause.Rejection);

        public static UpdateResult LifecycleFailure() => new([], null, true, null, null);

        public static UpdateResult Success(
            IReadOnlyList<UpdateOutcome> outcomes,
            PackUpdatePlan? dryRunPlan = null,
            LockedSourceUpdateSelector.SourceSwitch? proposedSourceSwitch = null
        ) => new(outcomes, null, false, dryRunPlan, proposedSourceSwitch);
    }

    internal sealed record UpdateOutcome(
        string Id,
        string CurrentVersion,
        string SelectedVersion,
        bool IsCurrent,
        PackSourceSelection? SourceSelection = null,
        string? RenamedFrom = null
    );

    private sealed record NamedPackUpdate(
        ProjectConfiguration.RequestedPack RequestedRoot,
        ProjectLockFile.ResolvedPack CurrentPack,
        CatalogPack SelectedPack,
        ProjectConfiguration.RequestedPack NextRequestedRoot,
        bool IsCurrent,
        LockedSourceUpdateSelector.SourceSwitch? SourceSwitch,
        PackSourceSelection? SourceSelection
    );
}
