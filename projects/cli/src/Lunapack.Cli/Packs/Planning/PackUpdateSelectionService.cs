using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using NuGet.Versioning;

namespace Lunapack.Cli.Packs.Planning;

internal sealed class PackUpdateSelectionService(
    PackCatalog packCatalog,
    ProjectStateStore projectStateStore,
    PackLifecycleService packLifecycleService,
    CliConsole console,
    ConfiguredSourceIgnoreService? configuredSourceIgnoreService = null,
    ProjectPolicyEvaluator? configuredPolicyEvaluator = null
)
{
    private readonly ProjectPolicyEvaluator _policyEvaluator = configuredPolicyEvaluator
        ?? new ProjectPolicyEvaluator();
    private readonly ConfiguredSourceIgnoreService? _sourceIgnoreService =
        configuredSourceIgnoreService;

    public async Task<ManifestOperationResult<PackUpdateAvailability>> GetAvailableAsync(
        string projectDirectory,
        bool offline = false,
        bool allowHiddenCharacters = true,
        ScriptExecutionMode? scriptMode = null,
        CancellationToken cancellationToken = default
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        if (state.Configuration.Sources.Count == 0)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(
                "No sources are configured."
            );
        }

        if (FindPolicyError(state, scriptMode) is { } policyError)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(policyError);
        }

        if (offline)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Success(
                CreateOfflineAvailability(state)
            );
        }

        var migration = await new PackRenameMigrator(packCatalog, console).MigrateAsync(
            projectDirectory,
            state,
            requireRegistryChecks: true
        );
        if (migration.Value is not { } migratedState)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(
                migration.Error ?? "Unable to check for renamed packs."
            );
        }

        state = migratedState;
        var catalog = await BrowseAvailableCatalogAsync(projectDirectory, state, cancellationToken);
        if (catalog.Value is not { } catalogPacks)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(
                catalog.Error ?? "Unable to browse pack sources."
            );
        }

        var integrity = await CheckLockedOciReleasesAsync(projectDirectory, state);
        if (integrity.Value is not { } integrityViolations)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(
                integrity.Error ?? "Unable to verify locked OCI releases."
            );
        }

        var selected = SelectAvailable(state, catalogPacks);
        if (selected.Value is not { } versionUpdates)
        {
            return ManifestOperationResult<PackUpdateAvailability>.Failure(
                selected.Error ?? "Unable to select available updates."
            );
        }

        var updates = await AddExternalContentUpdatesAsync(
            projectDirectory,
            state,
            catalogPacks,
            AddRenameOnlyUpdates(state, catalogPacks, versionUpdates),
            allowHiddenCharacters
        );
        return updates.Value is { } availableUpdates
            ? ManifestOperationResult<PackUpdateAvailability>.Success(
                new(availableUpdates, integrityViolations, []) { Renames = state.Renames }
            )
            : ManifestOperationResult<PackUpdateAvailability>.Failure(
                updates.Error ?? "Unable to inspect external source content."
            );
    }

    private string? FindPolicyError(ProjectState state, ScriptExecutionMode? scriptMode)
    {
        var policy = _policyEvaluator.EvaluateConfiguration(state.Configuration, scriptMode);
        if (policy.Value is not { } policyEvaluation)
        {
            return policy.Error ?? "Unable to evaluate project policy.";
        }

        var enforced = ProjectPolicyReporter.Enforce(console, policyEvaluation);
        return enforced.IsSuccess
            ? null
            : enforced.Error ?? "Project policy blocked update planning.";
    }

    private static List<AvailablePackUpdate> AddRenameOnlyUpdates(
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        IReadOnlyList<AvailablePackUpdate> versionUpdates
    )
    {
        var updates = versionUpdates
            .Select(update => update with { RenamedFrom = FindRenamedFrom(state, update.Current) })
            .ToList();
        foreach (var root in state.Configuration.Packs)
        {
            var current = state.LockFile.Packs.Find(pack =>
                string.Equals(pack.Id, root.Id, StringComparison.Ordinal)
            );
            if (
                current is null
                || FindRenamedFrom(state, current) is not { } renamedFrom
                || updates.Exists(update => ReferenceEquals(update.RequestedRoot, root))
                || LockedSourceUpdateSelector.SelectOrdinary(current, catalog) is not { } latest
            )
            {
                continue;
            }

            updates.Add(
                new AvailablePackUpdate(root, current, latest, "pack renamed", renamedFrom)
            );
        }

        return updates;
    }

    private static string? FindRenamedFrom(
        ProjectState state,
        ProjectLockFile.ResolvedPack current
    ) =>
        state
            .Renames.FirstOrDefault(rename =>
                string.Equals(rename.NewId, current.Id, StringComparison.Ordinal)
            )
            ?.OldId;

    private static PackUpdateAvailability CreateOfflineAvailability(ProjectState state) =>
        new(
            [],
            [],
            [
                .. state
                    .LockFile.Packs.Where(pack => pack.OciSource is not null)
                    .OrderBy(pack => pack.Id, StringComparer.Ordinal),
            ]
        );

    private async Task<ManifestOperationResult<string?>> FindIgnoredRootPackErrorAsync(
        string projectDirectory,
        ProjectState state
    )
    {
        if (_sourceIgnoreService is null)
        {
            return ManifestOperationResult<string?>.Success(null);
        }

        var rootIds = state
            .Configuration.Packs.Select(pack => pack.Id)
            .ToHashSet(StringComparer.Ordinal);
        return await _sourceIgnoreService.FindIgnoredLockedPackErrorAsync(
            projectDirectory,
            state.Configuration,
            state.LockFile.Packs.Where(pack => rootIds.Contains(pack.Id))
        );
    }

    private async Task<
        ManifestOperationResult<IReadOnlyList<CatalogPack>>
    > BrowseAvailableCatalogAsync(
        string projectDirectory,
        ProjectState state,
        CancellationToken cancellationToken
    )
    {
        var ignoredRootError = await FindIgnoredRootPackErrorAsync(projectDirectory, state);
        if (!ignoredRootError.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                ignoredRootError.Error ?? "Unable to check local source ignore settings."
            );
        }

        if (ignoredRootError.Value is { } ignoredError)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(ignoredError);
        }

        var requestedPacks = state.Configuration.Packs.ToDictionary(
            root => root.Id,
            _ => (string?)null,
            StringComparer.Ordinal
        );
        return await packCatalog.BrowseForUpdatesAsync(
            projectDirectory,
            state.Configuration,
            requestedPacks,
            state.EffectiveResourceLimits,
            requireComplete: true,
            cancellationToken
        );
    }

    private async Task<
        ManifestOperationResult<IReadOnlyList<OciReleaseIntegrityViolation>>
    > CheckLockedOciReleasesAsync(string projectDirectory, ProjectState state)
    {
        var violations = new List<OciReleaseIntegrityViolation>();
        var manifestBudget = new CatalogManifestBudget(state.EffectiveResourceLimits);
        foreach (var lockedPack in (state.BeforeRenames ?? state).LockFile.Packs)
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
                return ManifestOperationResult<IReadOnlyList<OciReleaseIntegrityViolation>>.Failure(
                    observed.Error
                        ?? $"Unable to verify locked OCI release '{lockedPack.Id}@{lockedPack.Version}'.",
                    observed.ErrorKind
                );
            }

            var violation = CompareLockedOciRelease(state, lockedPack, observed.Value);
            if (violation is not null)
            {
                violations.Add(violation);
            }
        }

        return ManifestOperationResult<IReadOnlyList<OciReleaseIntegrityViolation>>.Success(
            violations
        );
    }

    /// <summary>
    /// Compares a locked release, as it was before renames, with its current tag. A renamed release
    /// may be deleted from the registry, but it must not change.
    /// </summary>
    internal static OciReleaseIntegrityViolation? CompareLockedOciRelease(
        ProjectState state,
        ProjectLockFile.ResolvedPack lockedPack,
        CatalogPack? observedPack
    )
    {
        if (lockedPack.OciSource is not { } lockedProvenance)
        {
            return null;
        }

        var isRenamed = state.Renames.Any(rename =>
            string.Equals(rename.OldId, lockedPack.Id, StringComparison.Ordinal)
        );
        if (observedPack is null && isRenamed)
        {
            return null;
        }

        if (observedPack?.OciSource is not { } observedProvenance)
        {
            return new OciReleaseIntegrityViolation(lockedPack, observedPack);
        }

        return
            string.Equals(
                lockedProvenance.ManifestDigest,
                observedProvenance.ManifestDigest,
                StringComparison.Ordinal
            )
            && string.Equals(
                lockedProvenance.ContentDigest,
                observedProvenance.ContentDigest,
                StringComparison.Ordinal
            )
            && lockedProvenance.ContentSize == observedProvenance.ContentSize
            ? null
            : new OciReleaseIntegrityViolation(lockedPack, observedPack);
    }

    private async Task<
        ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>
    > AddExternalContentUpdatesAsync(
        string projectDirectory,
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog,
        IReadOnlyList<AvailablePackUpdate> versionUpdates,
        bool allowHiddenCharacters
    )
    {
        var updates = versionUpdates.ToList();
        var updatedIds = updates
            .Select(update => update.RequestedRoot.Id)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var root in state.Configuration.Packs)
        {
            var current = state.LockFile.Packs.Find(pack =>
                string.Equals(pack.Id, root.Id, StringComparison.Ordinal)
            );
            if (current is null || updatedIds.Contains(root.Id))
            {
                continue;
            }

            var selectedPack = LockedSourceUpdateSelector.SelectOrdinary(current, catalog);
            if (selectedPack is null || !NeedsExternalSourceRefresh(current, selectedPack))
            {
                continue;
            }

            var preview = await packLifecycleService.CheckUpdateAsync(
                projectDirectory,
                state.Configuration.Packs,
                new PackInstallationRequest(
                    new PackReference(root.Id, root.Version),
                    root.Destination,
                    false
                )
                {
                    AllowHiddenCharacters = allowHiddenCharacters,
                    // Applying an update reports retained roots. This only looks for updates.
                    ReportRetainedRoot = _ => { },
                }
            );
            if (preview.Value is not { } plan)
            {
                var reason =
                    preview.ErrorKind == ManifestOperationErrorKind.ExternalSourceApprovalRequired
                        ? "external source approval required"
                        : GetExternalSourceFailureReason(preview.Error);
                if (reason is null)
                {
                    return ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>.Failure(
                        preview.Error ?? "Unable to inspect external source content."
                    );
                }

                updates.Add(new AvailablePackUpdate(root, current, selectedPack, reason));
                continue;
            }

            if (plan.Actions.Count > 0)
            {
                updates.Add(
                    new AvailablePackUpdate(root, current, selectedPack, "external source changed")
                );
            }
        }

        return ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>.Success(updates);
    }

    private static string? GetExternalSourceFailureReason(string? error) =>
        error?.Contains("missing configured source", StringComparison.OrdinalIgnoreCase) is true
            ? "external source missing"
        : error?.Contains("drift", StringComparison.OrdinalIgnoreCase) is true
            ? "external source drift"
        : null;

    internal static bool NeedsExternalSourceRefresh(
        ProjectLockFile.ResolvedPack current,
        CatalogPack? selected
    ) =>
        current.ExternalSources.Count > 0
        || (selected is { Manifest.Sources.Count: > 0 } && IsCurrent(current, selected).Value);

    internal static ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>> SelectAvailable(
        ProjectState state,
        IReadOnlyList<CatalogPack> catalog
    )
    {
        var currentPacks = state.LockFile.Packs.ToDictionary(
            pack => pack.Id,
            StringComparer.Ordinal
        );
        var redirects = new PackRedirectIndex(catalog);
        var updates = new List<AvailablePackUpdate>();
        var requestedRoots = state.Configuration.Packs.OrderBy(
            pack => pack.Id,
            StringComparer.Ordinal
        );
        foreach (var requestedRoot in requestedRoots)
        {
            if (!currentPacks.TryGetValue(requestedRoot.Id, out var currentPack))
            {
                return ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>.Failure(
                    $"Lock file does not contain requested pack '{requestedRoot.Id}'."
                );
            }

            if (!NuGetVersion.TryParse(currentPack.Version, out var currentVersion))
            {
                return ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>.Failure(
                    $"Lock file version '{currentPack.Version}' for '{currentPack.Id}' is invalid."
                );
            }

            if (
                redirects.DescribeUncoveredInstall(
                    currentPack.SourceIdentity,
                    currentPack.Id,
                    currentPack.Version
                ) is
                { } uncovered
            )
            {
                return ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>.Failure(
                    uncovered
                );
            }

            var latestPack = LockedSourceUpdateSelector.SelectOrdinary(currentPack, catalog);
            if (
                latestPack is not null
                && VersionComparer.VersionRelease.Compare(latestPack.Version, currentVersion) > 0
            )
            {
                updates.Add(new AvailablePackUpdate(requestedRoot, currentPack, latestPack));
            }
        }

        return ManifestOperationResult<IReadOnlyList<AvailablePackUpdate>>.Success(updates);
    }

    internal static ManifestOperationResult<bool> IsCurrent(
        ProjectLockFile.ResolvedPack currentPack,
        CatalogPack selectedPack
    )
    {
        if (!NuGetVersion.TryParse(currentPack.Version, out var currentVersion))
        {
            return ManifestOperationResult<bool>.Failure(
                $"Lock file version '{currentPack.Version}' for '{currentPack.Id}' is invalid."
            );
        }

        return ManifestOperationResult<bool>.Success(
            VersionComparer.VersionRelease.Compare(selectedPack.Version, currentVersion) == 0
        );
    }
}
