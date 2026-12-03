using System.IO.Abstractions;
using Lunapack.Cli.Links;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Cache;

internal static class CacheLocationCatalog
{
    public static CacheLocation ResolveTemporary(IFileSystem fileSystem, CacheLocationKind kind) =>
        CacheLocationDefinitions.Default.Get(kind).ResolveTemporary(fileSystem);

    public static CacheLocation ResolveGitLink(string cacheRoot) =>
        CacheLocationDefinitions.ResolveGitLink(cacheRoot);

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
            gitSourceCache.GetCacheDirectory(projectDirectory),
            gitSourceCache.GetLegacyCacheDirectory(projectDirectory),
            gitSourceCache.SettingsDirectory,
            gitSourceCache.GetCacheCollectionDirectory()
        );

    public static IReadOnlyList<CacheLocation> Resolve(
        IFileSystem fileSystem,
        string projectDirectory,
        string gitLinkCacheRoot,
        string projectGitCacheRoot,
        string legacyProjectGitCacheRoot,
        string settingsDirectory,
        string coordinationRoot
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(gitLinkCacheRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectGitCacheRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyProjectGitCacheRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(coordinationRoot);

        var context = new CacheLocationResolutionContext(
            fileSystem,
            LinkSourceCacheRoot.ResolveEntriesRoot(fileSystem, gitLinkCacheRoot),
            projectGitCacheRoot,
            legacyProjectGitCacheRoot,
            settingsDirectory,
            coordinationRoot
        );
        return
        [
            .. CacheLocationDefinitions.Default.Definitions.Select(definition =>
                definition.Resolve(context)
            ),
        ];
    }
}
