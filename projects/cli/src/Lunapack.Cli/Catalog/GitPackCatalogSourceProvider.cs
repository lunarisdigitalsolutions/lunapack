using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Catalog;

internal sealed class GitPackCatalogSourceProvider(GitPackDiscovery discovery)
    : IPackCatalogSourceProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public bool CanBrowseCached => true;

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        IReadOnlyDictionary<string, string?>? requestedPacks,
        ResourceLimits resourceLimits,
        bool requireComplete,
        CancellationToken cancellationToken = default
    ) =>
        discovery.BrowseAsync(
            projectDirectory,
            RequireGit(source),
            sourceOrder,
            resourceLimits: resourceLimits,
            cancellationToken
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseCachedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ResourceLimits resourceLimits
    ) =>
        Task.FromResult(
            discovery.BrowseCached(
                projectDirectory,
                RequireGit(source),
                sourceOrder,
                resourceLimits
            )
        );

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseLockedAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits
    )
    {
        var git = RequireGit(source);
        if (lockedPack.GitSource is not { } provenance)
        {
            return discovery.BrowseAsync(
                projectDirectory,
                git,
                sourceOrder,
                resourceLimits: resourceLimits
            );
        }

        if (
            !string.Equals(git.Url, provenance.Url, StringComparison.Ordinal)
            || !string.Equals(git.Ref, provenance.Ref, StringComparison.Ordinal)
            || !string.Equals(git.Path, provenance.Path, StringComparison.Ordinal)
        )
        {
            return Task.FromResult(
                ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    $"Locked pack '{lockedPack.Id}@{lockedPack.Version}' Git provenance does not match its configured source.",
                    ManifestOperationErrorKind.SourceIntegrityMismatch
                )
            );
        }

        return discovery.BrowseCommitAsync(
            git,
            sourceOrder,
            provenance.ResolvedCommit,
            resourceLimits,
            projectDirectory: projectDirectory
        );
    }

    public Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> ResolveCandidatesAsync(
        string projectDirectory,
        ProjectConfiguration.Source source,
        int sourceOrder,
        string packId,
        string? requestedVersion,
        ResourceLimits resourceLimits
    ) =>
        discovery.BrowseAsync(
            projectDirectory,
            RequireGit(source),
            sourceOrder,
            resourceLimits: resourceLimits
        );

    private static ProjectConfiguration.GitSource RequireGit(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.GitSource
        ?? throw new ArgumentException("A Git source is required.", nameof(source));
}
