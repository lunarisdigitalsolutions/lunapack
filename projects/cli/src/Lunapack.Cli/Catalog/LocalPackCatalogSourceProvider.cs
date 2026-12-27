using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Catalog;

internal sealed class LocalPackCatalogSourceProvider(
    IFileSystem fileSystem,
    LocalPackDiscovery discovery
) : IPackCatalogSourceProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

    public bool CanBrowseCached => true;

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken = default
    ) => BrowseAsync(projectDirectory, source, sourceOrder, resourceLimits);

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCachedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ResourceLimits resourceLimits
    ) => BrowseAsync(projectDirectory, source, sourceOrder, resourceLimits);

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseLockedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits
    ) => BrowseAsync(projectDirectory, source, sourceOrder, resourceLimits);

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits resourceLimits
    ) => BrowseAsync(projectDirectory, source, sourceOrder, resourceLimits);

    private Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ResourceLimits resourceLimits
    )
    {
        var local = RequireLocal(source);
        return discovery.BrowseAsync(
            fileSystem.Path.GetFullPath(local.Path, projectDirectory),
            sourceOrder,
            local.Name,
            ConfiguredSourceIdentity.Create(local),
            resourceLimits
        );
    }

    private static ProjectConfiguration.LocalSource RequireLocal(
        ProjectConfiguration.Source source
    ) =>
        source as ProjectConfiguration.LocalSource
        ?? throw new ArgumentException("A local source is required.", nameof(source));
}
