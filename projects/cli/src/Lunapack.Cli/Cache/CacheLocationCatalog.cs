using System.IO.Abstractions;
using Lunapack.Cli.Links;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Cache;

internal static class CacheLocationCatalog
{
    public static CacheLocation ResolveTemporary(IFileSystem fileSystem, CacheLocationKind kind) =>
        kind switch
        {
            CacheLocationKind.GitDiscovery => new(
                kind,
                LunapackTemporaryPaths.GetGitDiscoveryRoot(fileSystem)
            ),
            CacheLocationKind.Operations => new(
                kind,
                LunapackTemporaryPaths.GetOperationsRoot(fileSystem)
            ),
            CacheLocationKind.Links => new(kind, LunapackTemporaryPaths.GetLinksRoot(fileSystem)),
            CacheLocationKind.Oci => new(kind, LunapackTemporaryPaths.GetOciRoot(fileSystem)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "The cache location kind is not a temporary location."
            ),
        };

    public static IReadOnlyList<CacheLocation> Resolve(
        IFileSystem fileSystem,
        string projectDirectory
    ) => Resolve(fileSystem, projectDirectory, new GitSourceCache(fileSystem));

    public static IReadOnlyList<CacheLocation> Resolve(
        IFileSystem fileSystem,
        string projectDirectory,
        GitSourceCache gitSourceCache
    ) =>
        Resolve(
            fileSystem,
            projectDirectory,
            LinkSourceCacheRoot.Resolve(fileSystem),
            fileSystem.Path.GetTempPath(),
            gitSourceCache.GetCacheDirectory(projectDirectory),
            gitSourceCache.GetLegacyCacheDirectory(projectDirectory),
            gitSourceCache.SettingsDirectory,
            gitSourceCache.GetCacheCollectionDirectory()
        );

    public static IReadOnlyList<CacheLocation> Resolve(
        IFileSystem fileSystem,
        string projectDirectory,
        string gitLinkCacheRoot,
        string temporaryRoot,
        string projectGitCacheRoot,
        string legacyProjectGitCacheRoot,
        string settingsDirectory,
        string coordinationRoot
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitLinkCacheRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(temporaryRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectGitCacheRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyProjectGitCacheRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(coordinationRoot);

        return
        [
            new(CacheLocationKind.GitLinkContent, gitLinkCacheRoot),
            new(
                CacheLocationKind.ProjectGitMetadata,
                projectGitCacheRoot,
                coordinationRoot,
                settingsDirectory
            ),
            new(
                CacheLocationKind.LegacyProjectGitMetadata,
                legacyProjectGitCacheRoot,
                coordinationRoot,
                settingsDirectory,
                RejectRootAliases: true
            ),
            new(
                CacheLocationKind.GitDiscovery,
                LunapackTemporaryPaths.GetGitDiscoveryRoot(fileSystem, temporaryRoot)
            ),
            new(
                CacheLocationKind.Operations,
                LunapackTemporaryPaths.GetOperationsRoot(fileSystem, temporaryRoot)
            ),
            new(
                CacheLocationKind.Links,
                LunapackTemporaryPaths.GetLinksRoot(fileSystem, temporaryRoot)
            ),
            new(
                CacheLocationKind.Oci,
                LunapackTemporaryPaths.GetOciRoot(fileSystem, temporaryRoot)
            ),
        ];
    }
}
