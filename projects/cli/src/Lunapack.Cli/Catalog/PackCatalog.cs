using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Oci;
using Lunapack.Cli.Trust;
using NuGet.Versioning;

namespace Lunapack.Cli.Catalog;

internal sealed class PackCatalog : IDisposable
{
    internal const int MaximumConcurrentSourceBrowses = 4;
    internal const int MaximumVersionCount = 10;

    private enum ResolutionEligibility
    {
        AllCatalogReleases,
        DirectlyInstallable,
    }

    private readonly IFileSystem _fileSystem;
    private readonly CliConsole _console;
    private readonly ConfiguredSourceIgnoreService _sourceIgnoreService;
    private readonly GitPackDiscovery _gitPackDiscovery;
    private readonly LocalPackDiscovery _localPackDiscovery;
    private readonly OciPackSource _ociPackSource;
    private readonly bool _ownsOciPackSource;
    private readonly IOperationSnapshotSecurity _operationSnapshotSecurity;
    private readonly ProjectSourceRegistry<IPackCatalogSourceProvider> _sourceProviders;

    public PackCatalog(
        IFileSystem fileSystem,
        CliConsole console,
        IGitProcessRunner? processRunner = null,
        UserSettingsStore? userSettingsStore = null,
        OciPackSource? ociPackSource = null,
        ConfiguredSourceIgnoreService? configuredSourceIgnoreService = null,
        IOperationSnapshotSecurity? operationSnapshotSecurity = null,
        GitTransportPolicy? transportPolicy = null,
        bool readOnlyProjectCache = false
    )
    {
        _fileSystem = fileSystem;
        _console = console;
        _operationSnapshotSecurity = operationSnapshotSecurity ?? new OperationSnapshotSecurity();
        var effectiveUserSettingsStore = userSettingsStore ?? new UserSettingsStore(fileSystem);
        _sourceIgnoreService = configuredSourceIgnoreService
            ?? new ConfiguredSourceIgnoreService(fileSystem, userSettingsStore);

        var effectiveProcessRunner = processRunner ?? new GitProcessRunner();
        var effectiveTransportPolicy = transportPolicy
            ?? new GitTransportPolicy(
                new CliPreferenceService(
                    fileSystem,
                    new ProjectStateStore(fileSystem),
                    effectiveUserSettingsStore
                ),
                console
            );
        _gitPackDiscovery = new GitPackDiscovery(
            fileSystem,
            effectiveProcessRunner,
            new GitRefResolver(effectiveProcessRunner, memoizeResolutions: true),
            new GitSourceCache(fileSystem, effectiveUserSettingsStore),
            console,
            effectiveTransportPolicy,
            readOnlyProjectCache
        );
        _localPackDiscovery = new LocalPackDiscovery(fileSystem, console);
        _ownsOciPackSource = ociPackSource is null;
        _ociPackSource = ociPackSource
            ?? new OciPackSource(
                fileSystem,
                console,
                packContentCache: new PackContentCache(
                    fileSystem,
                    effectiveUserSettingsStore.SettingsDirectory
                )
            );
        _sourceProviders = new([
            new LocalPackCatalogSourceProvider(fileSystem, _localPackDiscovery),
            new GitPackCatalogSourceProvider(_gitPackDiscovery),
            new OciPackCatalogSourceProvider(_ociPackSource),
        ]);
    }

    public void Dispose()
    {
        if (_ownsOciPackSource)
        {
            _ociPackSource.Dispose();
        }
    }

    public async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectManifest manifest
    ) =>
        await BrowseAsync(
            projectDirectory,
            new ProjectConfiguration
            {
                Sources =
                [
                    .. manifest.Sources.Select(
                        (source, index) =>
                            (ProjectConfiguration.Source)
                                new ProjectConfiguration.LocalSource
                                {
                                    Name = $"source-{index}",
                                    Path = source.Path,
                                }
                    ),
                ],
            }
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    ) =>
        BrowseAsync(
            projectDirectory,
            configuration,
            requestedPacks: null,
            resourceLimits,
            cancellationToken: cancellationToken
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseForUpdatesAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyDictionary<string, string?> requestedPacks,
        ResourceLimits? resourceLimits = null,
        bool requireComplete = false,
        CancellationToken cancellationToken = default
    ) =>
        BrowseAsync(
            projectDirectory,
            configuration,
            requestedPacks,
            resourceLimits,
            requireComplete,
            cancellationToken
        );

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits? resourceLimits = null,
        bool requireComplete = false,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var workLimit = effectiveResourceLimits.FilesPerGraph;
        var sourceCount = configuration.Sources.Count;
        if (sourceCount > workLimit)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                $"Pack catalog source count exceeds its {workLimit} source work limit (at least {sourceCount} sources configured).",
                ManifestOperationErrorKind.ResourceLimitExceeded
            );
        }

        if (sourceCount > 0 && requestedPacks is { Count: > 1 })
        {
            var sourceWorkCount = (long)sourceCount * requestedPacks.Count;
            if (sourceWorkCount > workLimit)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    $"Pack catalog source work exceeds its {workLimit} work limit (at least {sourceWorkCount} source/requested-pack operations required).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }
        }

        _console.Debug($"Browsing {sourceCount} configured pack sources");
        var ignoreContextResult = await _sourceIgnoreService.LoadAsync(projectDirectory);
        if (ignoreContextResult.Value is not { } ignoreContext)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                ignoreContextResult.Error ?? "Unable to load local source ignore settings."
            );
        }

        return await BrowseConfiguredSourcesAsync(
            projectDirectory,
            configuration,
            ignoreContext,
            requestedPacks,
            effectiveResourceLimits,
            requireComplete,
            cancellationToken
        );
    }

    private async Task<
        ManifestOperationResult<IReadOnlyList<CatalogPack>>
    > BrowseConfiguredSourcesAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ConfiguredSourceIgnoreService.SourceIgnoreContext ignoreContext,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken
    )
    {
        var catalog = new List<CatalogPack>();
        var manifestBudget = new CatalogManifestBudget(resourceLimits);
        var successfulSourceCount = 0;
        var failedSources = new List<string>();
        var activeSources = new List<(ProjectConfiguration.Source Source, int Order)>();
        for (var sourceOrder = 0; sourceOrder < configuration.Sources.Count; sourceOrder++)
        {
            var source = configuration.Sources[sourceOrder];
            var ignoreResult = IsSourceIgnored(source, ignoreContext);
            if (!ignoreResult.IsSuccess)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    ignoreResult.Error ?? $"Unable to identify source '{source.Name}'."
                );
            }

            if (ignoreResult.Value)
            {
                _console.Info($"Skipping locally ignored source '{source.Name}'.");
                continue;
            }

            activeSources.Add((source, sourceOrder));
        }

        for (
            var batchStart = 0;
            batchStart < activeSources.Count && !cancellationToken.IsCancellationRequested;
            batchStart += MaximumConcurrentSourceBrowses
        )
        {
            var batchCount = Math.Min(
                MaximumConcurrentSourceBrowses,
                activeSources.Count - batchStart
            );
            var sourceCatalogs = await BrowseSourcesConcurrentlyAsync(
                projectDirectory,
                activeSources,
                batchStart,
                batchCount,
                requestedPacks,
                resourceLimits,
                requireComplete,
                cancellationToken
            );
            for (var batchIndex = 0; batchIndex < sourceCatalogs.Length; batchIndex++)
            {
                var source = activeSources[batchStart + batchIndex].Source;
                var merged = MergeSourceCatalog(
                    source,
                    sourceCatalogs[batchIndex],
                    manifestBudget,
                    catalog,
                    failedSources
                );
                if (!merged.IsSuccess)
                {
                    return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                        merged.Error!,
                        merged.ErrorKind
                    );
                }

                if (merged.Value)
                {
                    successfulSourceCount++;
                }
            }
        }

        return CompleteConfiguredCatalog(
            catalog,
            configuration.Sources.Count,
            activeSources.Count,
            successfulSourceCount,
            failedSources,
            requireComplete,
            cancellationToken
        );
    }

    private static ManifestOperationResult<IReadOnlyList<CatalogPack>> CancelledCatalog(
        List<string> failedSources
    ) =>
        ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
            failedSources.Count > 0
                ? string.Join(Environment.NewLine, failedSources)
                : "Pack source browsing was cancelled."
        );

    private ManifestOperationResult<bool> MergeSourceCatalog(
        ProjectConfiguration.Source source,
        ManifestOperationResult<IReadOnlyList<CatalogPack>> sourceCatalog,
        CatalogManifestBudget manifestBudget,
        List<CatalogPack> catalog,
        List<string> failedSources
    )
    {
        if (sourceCatalog.Value is not { } sourcePacks)
        {
            var error = sourceCatalog.Error ?? "Source returned no catalog.";
            if (sourceCatalog.ErrorKind == ManifestOperationErrorKind.ResourceLimitExceeded)
            {
                return ManifestOperationResult<bool>.Failure(error, sourceCatalog.ErrorKind);
            }

            failedSources.Add($"{source.Name}: {error}");
            _console.Warning($"Skipping unavailable pack source '{source.Name}': {error}");
            return ManifestOperationResult<bool>.Success(false);
        }

        var budget = manifestBudget.Observe(sourcePacks);
        if (!budget.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(budget.Error!, budget.ErrorKind);
        }

        catalog.AddRange(sourcePacks);
        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<IReadOnlyList<CatalogPack>> CompleteConfiguredCatalog(
        List<CatalogPack> catalog,
        int configuredSourceCount,
        int activeSourceCount,
        int successfulSourceCount,
        List<string> failedSources,
        bool requireComplete,
        CancellationToken cancellationToken
    )
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return CancelledCatalog(failedSources);
        }

        if (activeSourceCount == 0 && configuredSourceCount > 0)
        {
            _console.Info("All configured pack sources are ignored locally.");
        }

        if (activeSourceCount > 0 && successfulSourceCount == 0)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                string.Join(Environment.NewLine, failedSources)
            );
        }

        if (requireComplete && failedSources.Count > 0)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                $"Unable to check all configured pack sources:{Environment.NewLine}{string.Join(Environment.NewLine, failedSources)}"
            );
        }

        if (failedSources.Count > 0)
        {
            _console.Warning(
                $"Pack catalog is incomplete; {failedSources.Count} configured source(s) were unavailable."
            );
        }

        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(catalog);
    }

    public async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCachedAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ResourceLimits? resourceLimits = null
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var ignoreContextResult = await _sourceIgnoreService.LoadAsync(projectDirectory);
        if (ignoreContextResult.Value is not { } ignoreContext)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                ignoreContextResult.Error ?? "Unable to load local source ignore settings."
            );
        }

        return await BrowseCachedSourcesAsync(
            projectDirectory,
            configuration,
            ignoreContext,
            effectiveResourceLimits
        );
    }

    private async Task<
        ManifestOperationResult<IReadOnlyList<CatalogPack>>
    > BrowseCachedSourcesAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ConfiguredSourceIgnoreService.SourceIgnoreContext ignoreContext,
        ResourceLimits resourceLimits
    )
    {
        var catalog = new List<CatalogPack>();
        var manifestBudget = new CatalogManifestBudget(resourceLimits);
        var activeSourceCount = 0;
        var uncheckedOciSources = new List<string>();
        for (var sourceOrder = 0; sourceOrder < configuration.Sources.Count; sourceOrder++)
        {
            var source = configuration.Sources[sourceOrder];
            var ignoreResult = IsSourceIgnored(source, ignoreContext);
            if (!ignoreResult.IsSuccess)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    ignoreResult.Error ?? $"Unable to identify source '{source.Name}'."
                );
            }

            if (ignoreResult.Value)
            {
                _console.Info($"Skipping locally ignored source '{source.Name}'.");
                continue;
            }

            activeSourceCount++;
            var sourceCatalog = await BrowseCachedSourceAsync(
                projectDirectory,
                source,
                sourceOrder,
                resourceLimits
            );
            if (sourceCatalog.Value is { } sourcePacks)
            {
                var budget = manifestBudget.Observe(sourcePacks);
                if (!budget.IsSuccess)
                {
                    return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                        budget.Error!,
                        budget.ErrorKind
                    );
                }

                catalog.AddRange(sourcePacks);
            }
            else if (!sourceCatalog.IsSuccess)
            {
                if (!_sourceProviders.Get(source).CanBrowseCached)
                {
                    uncheckedOciSources.Add(
                        sourceCatalog.Error ?? $"OCI source '{source.Name}' was not checked."
                    );
                    _console.Warning(sourceCatalog.Error ?? "OCI source was not checked offline.");
                    continue;
                }

                if (sourceCatalog.ErrorKind == ManifestOperationErrorKind.ResourceLimitExceeded)
                {
                    return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                        sourceCatalog.Error
                            ?? "A cached pack manifest exceeds its configured byte limit.",
                        sourceCatalog.ErrorKind
                    );
                }

                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    sourceCatalog.Error ?? "Unable to browse cached pack sources."
                );
            }
        }

        return CompleteCachedCatalog(
            catalog,
            uncheckedOciSources,
            activeSourceCount,
            configuration.Sources.Count
        );
    }

    private ManifestOperationResult<IReadOnlyList<CatalogPack>> CompleteCachedCatalog(
        List<CatalogPack> catalog,
        List<string> uncheckedOciSources,
        int activeSourceCount,
        int configuredSourceCount
    )
    {
        if (activeSourceCount == 0 && configuredSourceCount > 0)
        {
            _console.Info("All configured pack sources are ignored locally.");
        }

        return catalog.Count == 0 && uncheckedOciSources.Count > 0
            ? ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                string.Join(Environment.NewLine, uncheckedOciSources)
            )
            : ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(catalog);
    }

    // Remote sources are dominated by network latency, so browse a bounded batch concurrently.
    // Task.WhenAll preserves the configured source order in the returned array.
    private Task<ManifestOperationResult<
        IReadOnlyList<CatalogPack>
    >[]> BrowseSourcesConcurrentlyAsync(
        string projectDirectory,
        List<(ProjectConfiguration.Source Source, int Order)> sources,
        int batchStart,
        int batchCount,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken
    ) =>
        Task.WhenAll(
            Enumerable
                .Range(batchStart, batchCount)
                .Select(index => sources[index])
                .Select(active =>
                    BrowseSourceAsync(
                        projectDirectory,
                        active.Source,
                        active.Order,
                        requestedPacks,
                        resourceLimits,
                        requireComplete,
                        cancellationToken
                    )
                )
        );

    private Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseSourceAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken
    ) =>
        source.Kind is ProjectSourceKind.Unknown
            ? Task.FromResult(
                ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    "Pack source type is unsupported."
                )
            )
            : _sourceProviders
                .Get(source)
                .BrowseAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    requestedPacks,
                    resourceLimits,
                    requireComplete,
                    cancellationToken
                );

    private Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCachedSourceAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ResourceLimits resourceLimits
    ) =>
        source.Kind is ProjectSourceKind.Unknown
            ? Task.FromResult(ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([]))
            : _sourceProviders
                .Get(source)
                .BrowseCachedAsync(projectDirectory, source, sourceOrder, resourceLimits);

    private ManifestOperationResult<bool> IsSourceIgnored(
        ProjectConfiguration.Source source,
        ConfiguredSourceIgnoreService.SourceIgnoreContext context
    ) => _sourceIgnoreService.IsIgnored(context, source);

    public static IReadOnlyList<CatalogPack> GetLatest(IReadOnlyList<CatalogPack> catalog) =>
        [
            .. GetRecentReleases(catalog, 1)
                .OrderBy(pack => pack.Manifest.Id, StringComparer.Ordinal),
        ];

    public static IReadOnlyList<CatalogPack> GetRecentReleases(
        IReadOnlyList<CatalogPack> catalog,
        int versionCount
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(versionCount, 1);

        return
        [
            .. catalog
                .GroupBy(pack => pack.Manifest.Id, StringComparer.Ordinal)
                .SelectMany(group =>
                    group
                        .GroupBy(pack => pack.Version)
                        .Select(version => SelectPreferred([.. version], compareVersions: false))
                        .OrderByDescending(pack => pack.Version, VersionComparer.VersionRelease)
                        .Take(versionCount)
                ),
        ];
    }

    public static IReadOnlyList<CatalogPack> Search(
        IReadOnlyList<CatalogPack> catalog,
        string searchTerm
    )
    {
        var normalizedSearchTerm = searchTerm.ToUpperInvariant();
        var normalizedSearchTerms = searchTerm
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(term => term.ToUpperInvariant())
            .ToArray();

        return
        [
            .. catalog
                .Select(pack => new CatalogSearchMatch(
                    pack,
                    GetRelevance(pack, normalizedSearchTerm, normalizedSearchTerms)
                ))
                .Where(match => match.Relevance is not null)
                .OrderBy(match => match.Relevance)
                .ThenBy(match => match.Pack.Manifest.Id, StringComparer.Ordinal)
                .ThenByDescending(match => match.Pack.Version, VersionComparer.VersionRelease)
                .ThenBy(match => match.Pack.SourceOrder)
                .ThenBy(match => match.Pack.PackDirectory, StringComparer.Ordinal)
                .Select(match => match.Pack),
        ];
    }

    public async Task<ManifestOperationResult<DiscoveredPack>> ResolveAsync(
        string projectDirectory,
        ProjectManifest manifest,
        string packId,
        string? requestedVersion
    )
    {
        var configuration = new ProjectConfiguration
        {
            Sources =
            [
                .. manifest.Sources.Select(
                    (source, index) =>
                        (ProjectConfiguration.Source)
                            new ProjectConfiguration.LocalSource
                            {
                                Name = $"source-{index}",
                                Path = source.Path,
                            }
                ),
            ],
        };
        return await ResolveAsync(projectDirectory, configuration, packId, requestedVersion);
    }

    public Task<ManifestOperationResult<DiscoveredPack>> ResolveAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        string packId,
        string? requestedVersion,
        ResourceLimits? resourceLimits = null,
        CatalogManifestBudget? workBudget = null
    ) =>
        ResolveFromConfiguredSourcesAsync(
            projectDirectory,
            configuration,
            packId,
            requestedVersion,
            ResolutionEligibility.AllCatalogReleases,
            resourceLimits ?? ResourceLimits.Default,
            workBudget
        );

    public Task<ManifestOperationResult<DiscoveredPack>> ResolveDirectlyInstallableAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        string packId,
        string? requestedVersion,
        ResourceLimits? resourceLimits = null,
        CatalogManifestBudget? workBudget = null,
        ConfiguredSourceIdentity? lockedSource = null
    ) =>
        ResolveFromConfiguredSourcesAsync(
            projectDirectory,
            configuration,
            packId,
            requestedVersion,
            ResolutionEligibility.DirectlyInstallable,
            resourceLimits ?? ResourceLimits.Default,
            workBudget,
            lockedSource
        );

    private async Task<ManifestOperationResult<DiscoveredPack>> ResolveFromConfiguredSourcesAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        string packId,
        string? requestedVersion,
        ResolutionEligibility eligibility,
        ResourceLimits resourceLimits,
        CatalogManifestBudget? workBudget,
        ConfiguredSourceIdentity? lockedSource = null
    )
    {
        var resolved = await DiscoverRedirectedCandidatesAsync(
            projectDirectory,
            configuration,
            packId,
            requestedVersion,
            eligibility,
            resourceLimits,
            workBudget,
            lockedSource
        );
        if (resolved.Value is not { } redirected)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                resolved.Error ?? "Unable to browse pack sources.",
                resolved.ErrorKind
            );
        }

        var candidates = redirected.Candidates;
        var rename = redirected.Rename;
        packId = rename?.NewId ?? packId;

        var selectionCandidates = FilterEligible(candidates.Packs, eligibility);
        var selected = SelectFromCatalog(selectionCandidates, packId, requestedVersion);
        if (selected.Value is not { } selectedPack)
        {
            if (candidates.Failures.Count > 0)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(
                    $"Resolution for pack '{packId}' is incomplete because one or more sources were unavailable: {string.Join("; ", candidates.Failures)}"
                );
            }

            var unavailable = DescribeUnavailablePack(
                candidates.Packs,
                packId,
                requestedVersion,
                eligibility,
                isRenamed: rename is not null
            );
            return unavailable is { } reason
                ? ManifestOperationResult<DiscoveredPack>.Failure(reason.Error, reason.Kind)
                : ResolveFromCatalog(selectionCandidates, packId, requestedVersion);
        }

        if (candidates.Failures.Count > 0)
        {
            _console.Warning(
                $"Resolution for pack '{packId}' is incomplete; using the best available candidate from accessible sources."
            );
        }

        return ManifestOperationResult<DiscoveredPack>.Success(
            new DiscoveredPack(
                selectedPack.SourcePath,
                selectedPack.PackDirectory,
                selectedPack.Manifest,
                selectedPack.SourceName,
                selectedPack.SourceIdentity,
                selectedPack.GitSource,
                selectedPack.RepositoryPath,
                selectedPack.OciSource
            )
            {
                LocalManifestSha256 = selectedPack.LocalManifestSha256,
                Rename = rename,
                SourceSelection = GetSourceSelection(
                    FilterEligible(redirected.AllPacks, eligibility),
                    selectedPack
                ),
            }
        );
    }

    private static IReadOnlyList<CatalogPack> FilterEligible(
        IReadOnlyList<CatalogPack> packs,
        ResolutionEligibility eligibility
    ) =>
        eligibility switch
        {
            ResolutionEligibility.AllCatalogReleases => packs,
            ResolutionEligibility.DirectlyInstallable => CatalogPackFilter.DirectInstallable(packs),
            _ => throw new ArgumentOutOfRangeException(nameof(eligibility)),
        };

    /// <summary>
    /// Keeps an installed pack on its locked source, so the same ID in another source cannot take it
    /// over. Other sources stay available when the locked source does not offer the request.
    /// </summary>
    private static IReadOnlyList<CatalogPack> KeepLockedSource(
        IReadOnlyList<CatalogPack> packs,
        ConfiguredSourceIdentity? lockedSource,
        string packId,
        string? requestedVersion
    )
    {
        if (lockedSource is null)
        {
            return packs;
        }

        var lockedSourcePacks = packs.Where(pack => pack.SourceIdentity == lockedSource).ToList();
        var requested = NuGetVersion.TryParse(requestedVersion, out var version) ? version : null;
        return lockedSourcePacks.Exists(pack =>
            (
                string.Equals(pack.Manifest.Id, packId, StringComparison.Ordinal)
                || pack.EffectiveReplaces.Contains(packId, StringComparer.Ordinal)
            )
            && (
                requested is null
                || (
                    pack.Manifest.DirectInstallable
                    && VersionComparer.VersionRelease.Compare(pack.Version, requested) == 0
                )
            )
        )
            ? lockedSourcePacks
            : packs;
    }

    private static (string Error, ManifestOperationErrorKind Kind)? DescribeUnavailablePack(
        IReadOnlyList<CatalogPack> candidates,
        string packId,
        string? requestedVersion,
        ResolutionEligibility eligibility,
        bool isRenamed
    )
    {
        if (
            eligibility == ResolutionEligibility.DirectlyInstallable
            && SelectFromCatalog(candidates, packId, requestedVersion).Value is { } existingPack
            && !existingPack.Manifest.DirectInstallable
        )
        {
            return (
                $"Pack '{packId}' is not directly installable (directInstallable is false).",
                ManifestOperationErrorKind.PackNotDirectlyInstallable
            );
        }

        var uncovered =
            isRenamed || requestedVersion is null
                ? null
                : new PackRedirectIndex(candidates).DescribeUncoveredVersion(
                    packId,
                    requestedVersion,
                    source: null
                );
        return uncovered is null ? null : (uncovered, ManifestOperationErrorKind.PackNotFound);
    }

    private async Task<
        ManifestOperationResult<RedirectedCandidates>
    > DiscoverRedirectedCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        string packId,
        string? requestedVersion,
        ResolutionEligibility eligibility,
        ResourceLimits resourceLimits,
        CatalogManifestBudget? workBudget,
        ConfiguredSourceIdentity? lockedSource = null
    )
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { packId };
        var currentId = packId;
        PackRename? rename = null;
        while (true)
        {
            var discovered = await DiscoverResolutionCandidatesAsync(
                projectDirectory,
                configuration,
                currentId,
                requestedVersion,
                resourceLimits,
                workBudget,
                rename?.SourceIdentity
            );
            if (discovered.Value is not { } allCandidates)
            {
                return ManifestOperationResult<RedirectedCandidates>.Failure(
                    discovered.Error ?? "Unable to browse pack sources.",
                    discovered.ErrorKind
                );
            }

            var candidates = allCandidates with
            {
                Packs = KeepLockedSource(
                    allCandidates.Packs,
                    lockedSource,
                    currentId,
                    requestedVersion
                ),
            };
            var redirect = new PackRedirectIndex(candidates.Packs).FindForRequest(
                currentId,
                requestedVersion,
                rename?.SourceIdentity,
                eligibility == ResolutionEligibility.DirectlyInstallable
            );
            if (!redirect.IsSuccess)
            {
                return ManifestOperationResult<RedirectedCandidates>.Failure(redirect.Error!);
            }

            if (redirect.Value is not { } target)
            {
                return ManifestOperationResult<RedirectedCandidates>.Success(
                    new RedirectedCandidates(candidates, allCandidates.Packs, rename)
                );
            }

            currentId = target.Rename.NewId;
            rename = rename is null ? target.Rename : rename with { NewId = currentId };
            if (!visited.Add(currentId) || visited.Count > PackRedirectIndex.MaximumChainLength + 1)
            {
                return ManifestOperationResult<RedirectedCandidates>.Failure(
                    $"Pack rename for '{packId}' contains a cycle or exceeds its {PackRedirectIndex.MaximumChainLength} step limit."
                );
            }
        }
    }

    /// <summary>
    /// Finds renamed releases among installed packs of one source. The source is checked at its
    /// current state, not at the locked commit, because the rename happened after the installation.
    /// </summary>
    public async Task<
        ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>
    > FindRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ProjectConfiguration.Source source,
        IReadOnlyList<PackRedirectRequest> requests,
        ResourceLimits resourceLimits
    )
    {
        var ignoreContextResult = await _sourceIgnoreService.LoadAsync(projectDirectory);
        if (ignoreContextResult.Value is not { } ignoreContext)
        {
            return ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>.Failure(
                ignoreContextResult.Error ?? "Unable to load local source ignore settings."
            );
        }

        var ignored = IsSourceIgnored(source, ignoreContext);
        if (!ignored.IsSuccess || ignored.Value || source.Kind is ProjectSourceKind.Unknown)
        {
            return ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>.Success([]);
        }

        var catalog = await _sourceProviders
            .Get(source)
            .BrowseRedirectsAsync(
                projectDirectory,
                source,
                configuration.Sources.IndexOf(source),
                requests,
                resourceLimits
            );
        if (catalog.Value is not { } packs)
        {
            return ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>.Failure(
                catalog.Error ?? "Source returned no catalog.",
                catalog.ErrorKind
            );
        }

        var observed = new CatalogManifestBudget(resourceLimits).Observe(packs);
        if (!observed.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>.Failure(
                observed.Error!,
                observed.ErrorKind
            );
        }

        var index = new PackRedirectIndex(packs);
        var identity = ConfiguredSourceIdentity.Create(source);
        var targets = new List<PackRedirectTarget>();
        foreach (var request in requests)
        {
            var target = index.FindForInstalled(identity, request);
            if (!target.IsSuccess)
            {
                return ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>.Failure(
                    target.Error!,
                    ManifestOperationErrorKind.InvalidPackRename
                );
            }

            if (target.Value is { } redirect)
            {
                targets.Add(redirect);
            }
        }

        return ManifestOperationResult<IReadOnlyList<PackRedirectTarget>>.Success(targets);
    }

    public async Task<ManifestOperationResult<DiscoveredPack>> ResolveLockedOciAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits? resourceLimits = null,
        CatalogManifestBudget? workBudget = null,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var sourceResult = await ResolveLockedOciSourceAsync(
            projectDirectory,
            configuration,
            lockedPack
        );
        if (sourceResult.Value is not { } lockedSource)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                sourceResult.Error ?? $"Unable to resolve locked OCI pack '{lockedPack.Id}'."
            );
        }

        var workspaceResult = OciTemporaryWorkspace.Create(_fileSystem, _operationSnapshotSecurity);
        if (workspaceResult.Value is not { } workspace)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                workspaceResult.Error ?? "Unable to create an OCI workspace."
            );
        }

        using (workspace)
        {
            var release = await _ociPackSource.FetchReleaseAsync(
                projectDirectory,
                lockedSource.Source,
                lockedSource.Provenance.Repository,
                lockedPack.Id,
                lockedSource.Provenance.Tag,
                workspace.Path,
                lockedSource.Provenance.ManifestDigest,
                lockedSource.Provenance.ContentDigest,
                effectiveResourceLimits,
                cancellationToken
            );
            if (release.Value is not { } lockedRelease)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(
                    release.Error
                        ?? $"Locked OCI release '{lockedPack.Id}@{lockedPack.Version}' is unavailable.",
                    release.ErrorKind
                );
            }

            var observed = (
                workBudget ?? new CatalogManifestBudget(effectiveResourceLimits)
            ).Observe(lockedRelease.ManifestByteCount);
            if (!observed.IsSuccess)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(
                    observed.Error!,
                    observed.ErrorKind
                );
            }

            return ManifestOperationResult<DiscoveredPack>.Success(
                new DiscoveredPack(
                    string.Empty,
                    string.Empty,
                    lockedRelease.Manifest,
                    lockedSource.Source.Name,
                    lockedSource.Identity,
                    RepositoryPath: lockedSource.Provenance.Repository,
                    OciSource: lockedRelease.Provenance
                )
            );
        }
    }

    public async Task<ManifestOperationResult<DiscoveredPack>> ResolveLockedAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits? resourceLimits = null,
        CatalogManifestBudget? workBudget = null,
        bool requireExactRelease = false,
        bool requireLocalManifestEvidence = false
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        if (lockedPack.OciSource is not null)
        {
            var resolution = await ResolveLockedOciAsync(
                projectDirectory,
                configuration,
                lockedPack,
                resourceLimits: effectiveResourceLimits,
                workBudget: workBudget
            );
            return
                requireExactRelease
                && resolution.Value is { } release
                && (
                    !string.Equals(
                        release.Manifest.Version,
                        lockedPack.Version,
                        StringComparison.Ordinal
                    ) || !string.Equals(lockedPack.PackPath, ".", StringComparison.Ordinal)
                )
                ? ManifestOperationResult<DiscoveredPack>.Failure(
                    $"Locked OCI pack '{lockedPack.Id}@{lockedPack.Version}' does not match the recorded version and pack path.",
                    ManifestOperationErrorKind.SourceIntegrityMismatch
                )
                : resolution;
        }

        return await ResolveLockedConfiguredSourceAsync(
            projectDirectory,
            configuration,
            lockedPack,
            effectiveResourceLimits,
            workBudget,
            requireExactRelease,
            requireLocalManifestEvidence
        );
    }

    private async Task<ManifestOperationResult<DiscoveredPack>> ResolveLockedConfiguredSourceAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits,
        CatalogManifestBudget? workBudget,
        bool requireExactRelease,
        bool requireLocalManifestEvidence
    )
    {
        if (lockedPack.SourceIdentity is not { } sourceIdentity)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' does not contain source identity lock data."
            );
        }

        var source = configuration.Sources.FirstOrDefault(candidate =>
            ConfiguredSourceIdentity.Create(candidate) == sourceIdentity
        );
        if (source is null)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' is locked to a source that is not configured."
            );
        }

        var ignoreContextResult = await _sourceIgnoreService.LoadAsync(projectDirectory);
        if (ignoreContextResult.Value is not { } ignoreContext)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                ignoreContextResult.Error ?? "Unable to load local source ignore settings."
            );
        }

        var ignoreResult = IsSourceIgnored(source, ignoreContext);
        if (!ignoreResult.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                ignoreResult.Error ?? $"Unable to identify source '{source.Name}'."
            );
        }

        if (ignoreResult.Value)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' requires source '{source.Name}', which is ignored locally. Run 'luna sources unignore {source.Name}' to continue."
            );
        }

        var sourceOrder = configuration.Sources.FindIndex(candidate =>
            ConfiguredSourceIdentity.Create(candidate) == sourceIdentity
        );
        var sourceCatalog = await BrowseLockedSourceAsync(
            projectDirectory,
            source,
            sourceOrder,
            lockedPack,
            resourceLimits,
            requireLocalManifestEvidence
        );

        if (sourceCatalog.Value is not { } candidates)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                $"Locked pack '{lockedPack.Id}@{lockedPack.Version}' cannot be read from source '{source.Name}': {sourceCatalog.Error ?? "source unavailable"}.",
                sourceCatalog.ErrorKind
            );
        }

        var observed = (workBudget ?? new CatalogManifestBudget(resourceLimits)).Observe(
            candidates
        );
        if (!observed.IsSuccess)
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                observed.Error!,
                observed.ErrorKind
            );
        }

        return ResolveFromLockedCatalog(candidates, source.Name, lockedPack, requireExactRelease);
    }

    private ManifestOperationResult<DiscoveredPack> ResolveFromLockedCatalog(
        IReadOnlyList<CatalogPack> candidates,
        string sourceName,
        ProjectLockFile.ResolvedPack lockedPack,
        bool requireExactRelease
    )
    {
        var eligible = requireExactRelease
            ? candidates
                .Where(candidate =>
                    string.Equals(candidate.Manifest.Id, lockedPack.Id, StringComparison.Ordinal)
                    && string.Equals(
                        candidate.Manifest.Version,
                        lockedPack.Version,
                        StringComparison.Ordinal
                    )
                    && string.Equals(
                        candidate.RepositoryPath
                            ?? ProjectPath.Normalize(
                                _fileSystem.Path.GetRelativePath(
                                    candidate.SourcePath,
                                    candidate.PackDirectory
                                )
                            ),
                        lockedPack.PackPath,
                        StringComparison.Ordinal
                    )
                )
                .ToArray()
            : candidates;
        var resolved = ResolveFromCatalog(eligible, lockedPack.Id, lockedPack.Version);
        var location = requireExactRelease ? " at its recorded pack path" : string.Empty;
        return resolved.Value is { } pack
            ? ManifestOperationResult<DiscoveredPack>.Success(pack)
            : ManifestOperationResult<DiscoveredPack>.Failure(
                $"Locked pack '{lockedPack.Id}@{lockedPack.Version}' is unavailable from source '{sourceName}'{location}.",
                resolved.ErrorKind
            );
    }

    private Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseLockedSourceAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits,
        bool requireLocalManifestEvidence
    ) =>
        requireLocalManifestEvidence && source is ProjectConfiguration.LocalSource local
            ? _localPackDiscovery.BrowsePinnedAsync(
                projectDirectory,
                local,
                sourceOrder,
                lockedPack,
                resourceLimits
            )
            : _sourceProviders
                .Get(source)
                .BrowseLockedAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    lockedPack,
                    resourceLimits
                );

    public async Task<ManifestOperationResult<CatalogPack?>> ResolveLockedOciTagAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits? resourceLimits = null,
        CatalogManifestBudget? workBudget = null,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var sourceResult = await ResolveLockedOciSourceAsync(
            projectDirectory,
            configuration,
            lockedPack
        );
        if (sourceResult.Value is not { } lockedSource)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(
                sourceResult.Error ?? $"Unable to resolve locked OCI pack '{lockedPack.Id}'."
            );
        }

        var sourceOrder = configuration.Sources.FindIndex(candidate =>
            ConfiguredSourceIdentity.Create(candidate) == lockedSource.Identity
        );
        if (sourceOrder < 0)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' is locked to an unconfigured OCI source."
            );
        }

        var candidates = await _ociPackSource.ResolveCandidatesAsync(
            projectDirectory,
            lockedSource.Source,
            sourceOrder,
            lockedPack.Id,
            lockedPack.Version,
            effectiveResourceLimits,
            followRedirects: false,
            cancellationToken
        );
        if (candidates.Value is not { } resolvedCandidates)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(
                candidates.Error
                    ?? $"Unable to check OCI release '{lockedPack.Id}@{lockedPack.Version}'.",
                candidates.ErrorKind
            );
        }

        var observed = (workBudget ?? new CatalogManifestBudget(effectiveResourceLimits)).Observe(
            resolvedCandidates
        );
        if (!observed.IsSuccess)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(
                observed.Error!,
                observed.ErrorKind
            );
        }

        return ManifestOperationResult<CatalogPack?>.Success(
            resolvedCandidates.FirstOrDefault(candidate =>
                candidate.SourceIdentity == lockedSource.Identity
            )
        );
    }

    private async Task<ManifestOperationResult<LockedOciSource>> ResolveLockedOciSourceAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ProjectLockFile.ResolvedPack lockedPack
    )
    {
        if (
            lockedPack.SourceIdentity is not { } sourceIdentity
            || lockedPack.OciSource is not { } provenance
        )
        {
            return ManifestOperationResult<LockedOciSource>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' does not contain complete OCI lock provenance."
            );
        }

        var source = configuration
            .Sources.OfType<ProjectConfiguration.OciSource>()
            .SingleOrDefault(candidate =>
                ConfiguredSourceIdentity.Create(candidate) == sourceIdentity
            );
        if (source is null)
        {
            return ManifestOperationResult<LockedOciSource>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' is locked to OCI source '{lockedPack.SourceName ?? "unknown"}', which is not configured."
            );
        }

        var ignoreContextResult = await _sourceIgnoreService.LoadAsync(projectDirectory);
        if (ignoreContextResult.Value is not { } ignoreContext)
        {
            return ManifestOperationResult<LockedOciSource>.Failure(
                ignoreContextResult.Error ?? "Unable to load local source ignore settings."
            );
        }

        var ignoreResult = IsSourceIgnored(source, ignoreContext);
        if (!ignoreResult.IsSuccess)
        {
            return ManifestOperationResult<LockedOciSource>.Failure(
                ignoreResult.Error ?? $"Unable to identify source '{source.Name}'."
            );
        }

        if (ignoreResult.Value)
        {
            return ManifestOperationResult<LockedOciSource>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' requires OCI source '{source.Name}', which is ignored locally. Run 'luna sources unignore {source.Name}' to continue."
            );
        }

        var location = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        var repository = OciRepositoryTagMapper.CreateRepository(source, lockedPack.Id);
        var tag = OciRepositoryTagMapper.CreateTag(lockedPack.Version);
        if (
            !location.IsSuccess
            || !repository.IsSuccess
            || !tag.IsSuccess
            || !string.Equals(location.Value.Url, provenance.RegistryUrl, StringComparison.Ordinal)
            || !string.Equals(repository.Value, provenance.Repository, StringComparison.Ordinal)
            || !string.Equals(tag.Value, provenance.Tag, StringComparison.Ordinal)
        )
        {
            return ManifestOperationResult<LockedOciSource>.Failure(
                $"OCI lock provenance for pack '{lockedPack.Id}@{lockedPack.Version}' does not match configured source '{source.Name}'."
            );
        }

        return ManifestOperationResult<LockedOciSource>.Success(
            new LockedOciSource(source, sourceIdentity, provenance)
        );
    }

    private sealed record LockedOciSource(
        ProjectConfiguration.OciSource Source,
        ConfiguredSourceIdentity Identity,
        OciSourceProvenance Provenance
    );

    private async Task<
        ManifestOperationResult<ResolutionCandidates>
    > DiscoverResolutionCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        string packId,
        string? requestedVersion,
        ResourceLimits resourceLimits,
        CatalogManifestBudget? workBudget = null,
        ConfiguredSourceIdentity? onlySource = null
    )
    {
        var ignoreContextResult = await _sourceIgnoreService.LoadAsync(projectDirectory);
        if (ignoreContextResult.Value is not { } ignoreContext)
        {
            return ManifestOperationResult<ResolutionCandidates>.Failure(
                ignoreContextResult.Error ?? "Unable to load local source ignore settings."
            );
        }

        var packs = new List<CatalogPack>();
        var manifestBudget = workBudget ?? new CatalogManifestBudget(resourceLimits);
        var failures = new List<string>();
        for (var sourceOrder = 0; sourceOrder < configuration.Sources.Count; sourceOrder++)
        {
            var source = configuration.Sources[sourceOrder];
            if (
                onlySource is not null
                && (
                    source.Kind is ProjectSourceKind.Unknown
                    || ConfiguredSourceIdentity.Create(source) != onlySource
                )
            )
            {
                continue;
            }

            var ignoreResult = IsSourceIgnored(source, ignoreContext);
            if (!ignoreResult.IsSuccess)
            {
                return ManifestOperationResult<ResolutionCandidates>.Failure(
                    ignoreResult.Error ?? $"Unable to identify source '{source.Name}'."
                );
            }

            if (ignoreResult.Value)
            {
                _console.Info($"Skipping locally ignored source '{source.Name}'.");
                continue;
            }

            var sourcePacks = await DiscoverSourceResolutionCandidatesAsync(
                projectDirectory,
                source,
                sourceOrder,
                packId,
                requestedVersion,
                resourceLimits
            );
            if (sourcePacks.Value is { } candidates)
            {
                var budget = manifestBudget.Observe(candidates);
                if (!budget.IsSuccess)
                {
                    return ManifestOperationResult<ResolutionCandidates>.Failure(
                        budget.Error!,
                        budget.ErrorKind
                    );
                }

                packs.AddRange(candidates);
            }
            else
            {
                var error = sourcePacks.Error ?? "Source returned no resolution candidates.";
                if (sourcePacks.ErrorKind == ManifestOperationErrorKind.ResourceLimitExceeded)
                {
                    return ManifestOperationResult<ResolutionCandidates>.Failure(
                        error,
                        sourcePacks.ErrorKind
                    );
                }

                failures.Add($"{source.Name}: {error}");
                _console.Warning($"Skipping unavailable pack source '{source.Name}': {error}");
            }
        }

        return ManifestOperationResult<ResolutionCandidates>.Success(
            new ResolutionCandidates(packs, failures)
        );
    }

    private Task<
        ManifestOperationResult<IReadOnlyList<CatalogPack>>
    > DiscoverSourceResolutionCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits resourceLimits
    ) =>
        source.Kind is ProjectSourceKind.Unknown
            ? Task.FromResult(
                ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    "Pack source type is unsupported."
                )
            )
            : _sourceProviders
                .Get(source)
                .ResolveCandidatesAsync(
                    projectDirectory,
                    source,
                    sourceOrder,
                    packId,
                    requestedVersion,
                    resourceLimits
                );

    /// <summary>
    /// Resolves a request within one complete catalog and follows renames, without contacting sources.
    /// </summary>
    internal static ManifestOperationResult<DiscoveredPack> ResolveFollowingRenames(
        IReadOnlyList<CatalogPack> catalog,
        string packId,
        string? requestedVersion
    )
    {
        var index = new PackRedirectIndex(catalog);
        var currentId = packId;
        PackRename? rename = null;
        for (var step = 0; step <= PackRedirectIndex.MaximumChainLength; step++)
        {
            var redirect = index.FindForRequest(
                currentId,
                requestedVersion,
                rename?.SourceIdentity,
                directlyInstallableOnly: false
            );
            if (!redirect.IsSuccess)
            {
                return ManifestOperationResult<DiscoveredPack>.Failure(redirect.Error!);
            }

            if (redirect.Value is not { } target)
            {
                var uncovered =
                    rename is null && requestedVersion is not null
                        ? index.DescribeUncoveredVersion(packId, requestedVersion, source: null)
                        : null;
                var resolved = ResolveFromCatalog(
                    rename is null
                        ? catalog
                        : [.. catalog.Where(pack => pack.SourceIdentity == rename.SourceIdentity)],
                    currentId,
                    requestedVersion
                );
                return resolved.Value is { } pack
                        ? ManifestOperationResult<DiscoveredPack>.Success(
                            pack with
                            {
                                Rename = rename,
                            }
                        )
                    : uncovered is null ? resolved
                    : ManifestOperationResult<DiscoveredPack>.Failure(
                        uncovered,
                        ManifestOperationErrorKind.PackNotFound
                    );
            }

            currentId = target.Rename.NewId;
            rename = rename is null ? target.Rename : rename with { NewId = currentId };
        }

        return ManifestOperationResult<DiscoveredPack>.Failure(
            $"Pack rename for '{packId}' contains a cycle or exceeds its {PackRedirectIndex.MaximumChainLength} step limit."
        );
    }

    internal static ManifestOperationResult<DiscoveredPack> ResolveFromCatalog(
        IReadOnlyList<CatalogPack> catalog,
        string packId,
        string? requestedVersion
    )
    {
        var selected = SelectFromCatalog(catalog, packId, requestedVersion);
        return selected.Value is { } selectedPack
            ? ManifestOperationResult<DiscoveredPack>.Success(
                new DiscoveredPack(
                    selectedPack.SourcePath,
                    selectedPack.PackDirectory,
                    selectedPack.Manifest,
                    selectedPack.SourceName,
                    selectedPack.SourceIdentity,
                    selectedPack.GitSource,
                    selectedPack.RepositoryPath,
                    selectedPack.OciSource
                )
                {
                    LocalManifestSha256 = selectedPack.LocalManifestSha256,
                    SourceSelection = GetSourceSelection(catalog, selectedPack),
                }
            )
            : ManifestOperationResult<DiscoveredPack>.Failure(
                selected.Error ?? $"Pack '{packId}' is unavailable.",
                ManifestOperationErrorKind.PackNotFound
            );
    }

    internal static PackSourceSelection? GetSourceSelection(
        IReadOnlyList<CatalogPack> catalog,
        CatalogPack selectedPack
    )
    {
        var matchingSourceCount = catalog
            .Where(candidate =>
                string.Equals(
                    candidate.Manifest.Id,
                    selectedPack.Manifest.Id,
                    StringComparison.Ordinal
                )
                && VersionComparer.VersionRelease.Compare(candidate.Version, selectedPack.Version)
                    == 0
            )
            .Select(candidate => candidate.SourceIdentity)
            .Distinct()
            .Take(2)
            .Count();
        return matchingSourceCount > 1
            ? new PackSourceSelection(
                selectedPack.Manifest.Id,
                selectedPack.SourceName,
                selectedPack.SourceIdentity.Type
            )
            : null;
    }

    internal static ManifestOperationResult<CatalogPack> SelectFromCatalog(
        IReadOnlyList<CatalogPack> catalog,
        string packId,
        string? requestedVersion
    )
    {
        var candidates = catalog
            .Where(pack => string.Equals(pack.Manifest.Id, packId, StringComparison.Ordinal))
            .ToList();
        if (requestedVersion is not null)
        {
            if (!NuGetVersion.TryParse(requestedVersion, out var requestedNuGetVersion))
            {
                return ManifestOperationResult<CatalogPack>.Failure(
                    $"Version '{requestedVersion}' is not a valid semantic version."
                );
            }

            var selectedVersion = candidates
                .Where(pack =>
                    VersionComparer.VersionRelease.Compare(pack.Version, requestedNuGetVersion) == 0
                )
                .ToList();
            if (selectedVersion.Count == 0 && candidates.Count > 0)
            {
                var latestPack = SelectPreferred(candidates, compareVersions: true);
                return ManifestOperationResult<CatalogPack>.Failure(
                    $"Pack '{packId}' is unavailable at requested version '{requestedVersion}'. Did you mean latest version '{latestPack.Manifest.Version}'?"
                );
            }

            candidates = selectedVersion;
        }

        if (candidates.Count == 0)
        {
            return ManifestOperationResult<CatalogPack>.Failure($"Pack '{packId}' is unavailable.");
        }

        var selectedPack = SelectPreferred(candidates, compareVersions: requestedVersion is null);

        return ManifestOperationResult<CatalogPack>.Success(selectedPack);
    }

    private static int? GetRelevance(
        CatalogPack pack,
        string normalizedSearchTerm,
        IReadOnlyList<string> normalizedSearchTerms
    )
    {
        var normalizedId = pack.Manifest.Id.ToUpperInvariant();
        var normalizedDescription = pack.Manifest.Description?.ToUpperInvariant();
        var normalizedTags = pack
            .Manifest.Tags.Concat(pack.EffectiveReplaces)
            .Select(tag => tag.ToUpperInvariant())
            .ToList();
        if (string.Equals(normalizedId, normalizedSearchTerm, StringComparison.Ordinal))
        {
            return 0;
        }

        if (normalizedId.StartsWith(normalizedSearchTerm, StringComparison.Ordinal))
        {
            return 1;
        }

        if (normalizedId.Contains(normalizedSearchTerm, StringComparison.Ordinal))
        {
            return 2;
        }

        var matchesDescriptionOrTag =
            normalizedDescription?.Contains(normalizedSearchTerm, StringComparison.Ordinal) is true
            || normalizedTags.Any(tag =>
                tag.Contains(normalizedSearchTerm, StringComparison.Ordinal)
            );
        if (matchesDescriptionOrTag)
        {
            return 3;
        }

        return normalizedSearchTerms.All(term =>
            normalizedId.Contains(term, StringComparison.Ordinal)
            || normalizedDescription?.Contains(term, StringComparison.Ordinal) is true
            || normalizedTags.Any(tag => tag.Contains(term, StringComparison.Ordinal))
        )
            ? 4
            : null;
    }

    private static CatalogPack SelectPreferred(List<CatalogPack> candidates, bool compareVersions)
    {
        var selectedPack = candidates[0];
        foreach (var candidate in candidates.Skip(1))
        {
            if (IsPreferred(candidate, selectedPack, compareVersions))
            {
                selectedPack = candidate;
            }
        }

        return selectedPack;
    }

    private static bool IsPreferred(
        CatalogPack candidate,
        CatalogPack selectedPack,
        bool compareVersions
    )
    {
        if (compareVersions)
        {
            var versionComparison = VersionComparer.VersionRelease.Compare(
                candidate.Version,
                selectedPack.Version
            );
            if (versionComparison != 0)
            {
                return versionComparison > 0;
            }
        }

        var sourceComparison = candidate.SourceOrder.CompareTo(selectedPack.SourceOrder);
        if (sourceComparison != 0)
        {
            return sourceComparison < 0;
        }

        return string.Compare(
                candidate.PackDirectory,
                selectedPack.PackDirectory,
                StringComparison.Ordinal
            ) < 0;
    }

    private sealed record CatalogSearchMatch(CatalogPack Pack, int? Relevance);

    private sealed record RedirectedCandidates(
        ResolutionCandidates Candidates,
        IReadOnlyList<CatalogPack> AllPacks,
        PackRename? Rename
    );

    private sealed record ResolutionCandidates(
        IReadOnlyList<CatalogPack> Packs,
        IReadOnlyList<string> Failures
    );
}
