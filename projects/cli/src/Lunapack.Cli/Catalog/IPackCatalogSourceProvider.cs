using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Catalog;

internal interface IPackCatalogSourceProvider : IProjectSourceCapability
{
    bool CanBrowseCached { get; }

    Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken = default
    );

    Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCachedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ResourceLimits resourceLimits
    );

    Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseLockedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits
    );

    /// <summary>
    /// Returns the current packs needed to decide whether the requested releases were renamed.
    /// </summary>
    Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyList<PackRedirectRequest> requests,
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

    Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits resourceLimits
    );
}
