using System.IO.Abstractions;
using Lunapack.Cli.Cache.Locations;

namespace Lunapack.Cli.Cache;

internal static class CacheLocationDefinitions
{
    private static readonly ICacheCandidateEnumerator _gitLinkCandidates =
        new GitLinkCacheCandidateEnumerator();
    private static readonly ICacheCandidateEnumerator _projectGitCandidates =
        new ProjectGitMetadataCacheCandidateEnumerator();
    private static readonly ICacheCandidateEnumerator _guidCandidates =
        new GuidCacheCandidateEnumerator();
    private static readonly ICacheCandidateEnumerator _packContentCandidates =
        new PackContentCacheCandidateEnumerator();

    public static CacheLocationRegistry Default { get; } =
        new([
            new CacheLocationDefinition(
                CacheLocationKind.GitLinkContent,
                "Git link content",
                context => ResolveGitLink(context.GitLinkCacheRoot),
                _gitLinkCandidates
            ),
            new CacheLocationDefinition(
                CacheLocationKind.ProjectGitMetadata,
                "User Git metadata cache",
                context =>
                    new(
                        CacheLocationKind.ProjectGitMetadata,
                        context.ProjectGitCacheRoot,
                        context.CoordinationRoot,
                        context.SettingsDirectory
                    ),
                _projectGitCandidates
            ),
            new CacheLocationDefinition(
                CacheLocationKind.LegacyProjectGitMetadata,
                "Legacy project Git metadata",
                context =>
                    new(
                        CacheLocationKind.LegacyProjectGitMetadata,
                        context.LegacyProjectGitCacheRoot,
                        context.CoordinationRoot,
                        context.SettingsDirectory,
                        RejectRootAliases: true
                    ),
                _projectGitCandidates
            ),
            CreatePackContent(CacheLocationKind.GitPackContent, "Git pack content", "git"),
            CreatePackContent(CacheLocationKind.OciPackContent, "OCI pack content", "oci"),
            CreateTemporary(
                CacheLocationKind.GitDiscovery,
                "Git discovery temporary workspaces",
                LunapackTemporaryPaths.GetGitDiscoveryRoot,
                _guidCandidates
            ),
            CreateTemporary(
                CacheLocationKind.Operations,
                "Operation temporary workspaces",
                LunapackTemporaryPaths.GetOperationsRoot,
                _guidCandidates
            ),
            CreateTemporary(
                CacheLocationKind.Links,
                "Link temporary workspaces",
                LunapackTemporaryPaths.GetLinksRoot,
                _guidCandidates
            ),
            CreateTemporary(
                CacheLocationKind.Oci,
                "OCI temporary workspaces",
                LunapackTemporaryPaths.GetOciRoot,
                _guidCandidates
            ),
        ]);

    private static CacheLocationDefinition CreatePackContent(
        CacheLocationKind kind,
        string displayName,
        string providerDirectory
    ) =>
        new(
            kind,
            displayName,
            context =>
                new(
                    kind,
                    context.FileSystem.Path.Combine(
                        context.SettingsDirectory,
                        "cache",
                        "pack-content",
                        providerDirectory
                    ),
                    context.FileSystem.Path.Combine(
                        context.SettingsDirectory,
                        "cache",
                        "pack-content"
                    ),
                    context.SettingsDirectory,
                    RejectRootAliases: true
                ),
            _packContentCandidates
        );

    internal static CacheLocation ResolveGitLink(string cacheRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRoot);
        return new(
            CacheLocationKind.GitLinkContent,
            cacheRoot,
            cacheRoot,
            cacheRoot,
            RejectRootAliases: true
        );
    }

    private static CacheLocationDefinition CreateTemporary(
        CacheLocationKind kind,
        string displayName,
        Func<IFileSystem, string, string> resolveRoot,
        ICacheCandidateEnumerator candidateEnumerator
    ) =>
        new(
            kind,
            displayName,
            context =>
                ResolveTemporary(
                    kind,
                    resolveRoot(context.FileSystem, context.SettingsDirectory),
                    LunapackTemporaryPaths.GetTemporaryRoot(
                        context.FileSystem,
                        context.SettingsDirectory
                    ),
                    context.SettingsDirectory
                ),
            candidateEnumerator,
            fileSystem =>
            {
                var securityRoot = LunapackTemporaryPaths.GetSecurityRoot(fileSystem);
                return ResolveTemporary(
                    kind,
                    resolveRoot(fileSystem, securityRoot),
                    LunapackTemporaryPaths.GetTemporaryRoot(fileSystem, securityRoot),
                    securityRoot
                );
            }
        );

    private static CacheLocation ResolveTemporary(
        CacheLocationKind kind,
        string root,
        string coordinationRoot,
        string securityRoot
    ) => new(kind, root, coordinationRoot, securityRoot, RejectRootAliases: true);
}
