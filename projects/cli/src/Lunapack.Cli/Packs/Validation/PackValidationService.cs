using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Project;
using NuGet.Versioning;

namespace Lunapack.Cli.Packs.Validation;

internal sealed class PackValidationService(
    IFileSystem fileSystem,
    ProjectStateStore projectStateStore,
    LocalPackDiscovery localPackDiscovery,
    PackCatalog packCatalog,
    PackRenameValidator renameValidator
)
{
    public async Task<ManifestOperationResult<LocalPackValidationResult>> ValidateAsync(
        string projectDirectory,
        string packId,
        string? version
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<LocalPackValidationResult>.Failure(
                loadedState.Error ?? "Unable to load project state.",
                loadedState.ErrorKind
            );
        }

        var resourceLimits = state.EffectiveResourceLimits;
        var localPacks = await ReadLocalPacksAsync(
            projectDirectory,
            state.Configuration,
            resourceLimits
        );
        if (localPacks.Value is not { } localResults)
        {
            return Failure(localPacks.Error, localPacks.ErrorKind);
        }

        var browsed = await BrowseCatalogAsync(
            projectDirectory,
            state.Configuration,
            localResults,
            resourceLimits
        );
        if (browsed.Value is not { } catalog)
        {
            return Failure(browsed.Error, browsed.ErrorKind);
        }

        var redirect = new PackRedirectIndex(catalog, includeDrafts: true).FindForRequest(
            packId,
            version,
            source: null,
            directlyInstallableOnly: false
        );
        if (!redirect.IsSuccess)
        {
            return Failure(redirect.Error, redirect.ErrorKind);
        }

        var target = redirect.Value;
        var foundCandidates = FindCandidates(
            localResults,
            catalog,
            target?.Rename.NewId ?? packId,
            version,
            target?.Pack.SourceOrder,
            new CatalogManifestBudget(resourceLimits)
        );
        if (foundCandidates.Value is not { } candidates)
        {
            return Failure(foundCandidates.Error, foundCandidates.ErrorKind);
        }

        if (candidates.Count == 0)
        {
            return Failure(
                version is null
                    ? $"Pack '{packId}' is unavailable in configured sources."
                    : $"Pack '{packId}@{version}' is unavailable in configured sources."
            );
        }

        var validated = await ValidateRenameAsync(
            projectDirectory,
            state.Configuration,
            catalog,
            SelectCandidate(candidates, version),
            resourceLimits
        );
        return ManifestOperationResult<LocalPackValidationResult>.Success(
            validated with
            {
                Rename = target?.Rename,
            }
        );
    }

    private async Task<LocalPackValidationResult> ValidateRenameAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<CatalogPack> catalog,
        PackValidationCandidate candidate,
        ResourceLimits resourceLimits
    )
    {
        var result = candidate.Result;
        if (!result.IsValid || result.Manifest?.Replaces is not { Count: > 0 })
        {
            return result;
        }

        var sourceCatalog = catalog
            .Where(pack => pack.SourceOrder == candidate.SourceOrder)
            .ToList();
        var pack = sourceCatalog.Find(pack =>
            string.Equals(pack.Manifest.Id, result.Manifest.Id, StringComparison.Ordinal)
            && string.Equals(
                pack.Manifest.Version,
                result.Manifest.Version,
                StringComparison.Ordinal
            )
        );
        if (pack is null)
        {
            return result;
        }

        var rename = await renameValidator.ValidateAsync(
            pack,
            sourceCatalog,
            configuration.Sources[candidate.SourceOrder] is ProjectConfiguration.LocalSource source
                ? fileSystem.Path.GetFullPath(source.Path, projectDirectory)
                : null,
            resourceLimits
        );
        return result with { Issues = rename.Issues, Warnings = rename.Warnings };
    }

    private async Task<ManifestOperationResult<List<LocalPack>>> ReadLocalPacksAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        ResourceLimits resourceLimits
    )
    {
        var packs = new List<LocalPack>();
        for (var sourceOrder = 0; sourceOrder < configuration.Sources.Count; sourceOrder++)
        {
            if (configuration.Sources[sourceOrder] is not ProjectConfiguration.LocalSource source)
            {
                continue;
            }

            var sourcePath = fileSystem.Path.GetFullPath(source.Path, projectDirectory);
            var validated = await localPackDiscovery.ValidateAsync(sourcePath, resourceLimits);
            if (validated.Value is not { } results)
            {
                return ManifestOperationResult<List<LocalPack>>.Failure(
                    validated.Error ?? "Unable to validate local pack source.",
                    validated.ErrorKind
                );
            }

            packs.AddRange(results.Select(result => new LocalPack(sourceOrder, result)));
        }

        return ManifestOperationResult<List<LocalPack>>.Success(packs);
    }

    private async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCatalogAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        List<LocalPack> localPacks,
        ResourceLimits resourceLimits
    )
    {
        var hasRemoteSources = configuration.Sources.Exists(source =>
            source is ProjectConfiguration.GitSource or ProjectConfiguration.OciSource
        );
        var hasLocalRenames = localPacks.Exists(pack =>
            pack.Result.Manifest?.Replaces is { Count: > 0 }
        );
        if (!hasRemoteSources && !hasLocalRenames)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success([]);
        }

        var browsed = await packCatalog.BrowseAsync(
            projectDirectory,
            configuration,
            resourceLimits
        );
        return browsed.IsSuccess
            ? browsed
            : ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                browsed.Error ?? "Unable to validate remote pack sources.",
                browsed.ErrorKind
            );
    }

    private static ManifestOperationResult<List<PackValidationCandidate>> FindCandidates(
        List<LocalPack> localPacks,
        IReadOnlyList<CatalogPack> catalog,
        string packId,
        string? version,
        int? onlySourceOrder,
        CatalogManifestBudget manifestBudget
    )
    {
        var candidates = new List<PackValidationCandidate>();
        foreach (var (sourceOrder, result) in localPacks)
        {
            if (TryCreateCandidate(sourceOrder, result, packId, version, out var candidate))
            {
                candidates.Add(candidate);
            }
        }

        candidates.AddRange(
            catalog
                .Where(pack => pack.GitSource is not null || pack.OciSource is not null)
                .Where(pack =>
                    string.Equals(pack.Manifest.Id, packId, StringComparison.Ordinal)
                    && (
                        version is null
                        || string.Equals(pack.Manifest.Version, version, StringComparison.Ordinal)
                    )
                )
                .Select(pack => new PackValidationCandidate(
                    pack.SourceOrder,
                    new LocalPackValidationResult(
                        pack.RepositoryPath is { Length: > 0 } repositoryPath
                            ? $"{repositoryPath}/pack.yml"
                            : "pack.yml",
                        pack.Manifest,
                        [],
                        pack.ManifestByteCount
                    ),
                    pack.Version
                ))
        );
        candidates.RemoveAll(candidate =>
            onlySourceOrder is { } sourceOrder && candidate.SourceOrder != sourceOrder
        );
        foreach (var candidate in candidates)
        {
            var observed = manifestBudget.Observe(candidate.Result.ManifestByteCount);
            if (!observed.IsSuccess)
            {
                return ManifestOperationResult<List<PackValidationCandidate>>.Failure(
                    observed.Error!,
                    observed.ErrorKind
                );
            }
        }

        return ManifestOperationResult<List<PackValidationCandidate>>.Success(candidates);
    }

    private static ManifestOperationResult<LocalPackValidationResult> Failure(
        string? error,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General
    ) =>
        ManifestOperationResult<LocalPackValidationResult>.Failure(
            error ?? "Unable to validate pack sources.",
            errorKind
        );

    private static bool TryCreateCandidate(
        int sourceOrder,
        LocalPackValidationResult result,
        string packId,
        string? requestedVersion,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out PackValidationCandidate? candidate
    )
    {
        var manifest = result.Manifest;
        if (
            manifest is null
            || !string.Equals(manifest.Id, packId, StringComparison.Ordinal)
            || (
                requestedVersion is not null
                && !string.Equals(manifest.Version, requestedVersion, StringComparison.Ordinal)
            )
        )
        {
            candidate = null;
            return false;
        }

        candidate = new PackValidationCandidate(
            sourceOrder,
            result,
            NuGetVersion.TryParse(manifest.Version, out var parsedVersion)
                ? parsedVersion
                : new NuGetVersion(0, 0, 0)
        );
        return true;
    }

    private static PackValidationCandidate SelectCandidate(
        IReadOnlyList<PackValidationCandidate> candidates,
        string? requestedVersion
    ) =>
        requestedVersion is null
            ? candidates
                .OrderByDescending(candidate => candidate.Version, VersionComparer.VersionRelease)
                .ThenBy(candidate => candidate.SourceOrder)
                .First()
            : candidates.OrderBy(candidate => candidate.SourceOrder).First();

    private sealed record LocalPack(int SourceOrder, LocalPackValidationResult Result);

    private sealed record PackValidationCandidate(
        int SourceOrder,
        LocalPackValidationResult Result,
        NuGetVersion Version
    );
}
