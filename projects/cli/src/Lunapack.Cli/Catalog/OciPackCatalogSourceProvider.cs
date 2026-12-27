using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Catalog;

internal sealed class OciPackCatalogSourceProvider(OciPackSource sourceAdapter)
    : IPackCatalogSourceProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public bool CanBrowseCached => false;

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken = default
    )
    {
        var oci = RequireOci(source);
        return requestedPacks is null
            ? sourceAdapter.BrowseAsync(
                projectDirectory,
                oci,
                sourceOrder,
                resourceLimits: resourceLimits,
                cancellationToken: cancellationToken
            )
            : sourceAdapter.BrowseForUpdatesAsync(
                projectDirectory,
                oci,
                sourceOrder,
                requestedPacks,
                resourceLimits: resourceLimits,
                requireComplete: requireComplete,
                cancellationToken
            );
    }

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCachedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ResourceLimits resourceLimits
    ) => Task.FromResult(OciPackSource.BrowseCached(RequireOci(source)));

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseLockedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits
    ) =>
        BrowseAsync(
            projectDirectory,
            source,
            sourceOrder,
            requestedPacks: null,
            resourceLimits,
            requireComplete: false
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyList<PackRedirectRequest> requests,
        ResourceLimits resourceLimits
    ) =>
        sourceAdapter.BrowseRedirectsAsync(
            projectDirectory,
            RequireOci(source),
            sourceOrder,
            requests,
            resourceLimits
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits resourceLimits
    ) =>
        sourceAdapter.ResolveCandidatesAsync(
            projectDirectory,
            RequireOci(source),
            sourceOrder,
            packId,
            requestedVersion,
            resourceLimits: resourceLimits
        );

    private static ProjectConfiguration.OciSource RequireOci(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.OciSource
        ?? throw new ArgumentException("An OCI source is required.", nameof(source));
}
