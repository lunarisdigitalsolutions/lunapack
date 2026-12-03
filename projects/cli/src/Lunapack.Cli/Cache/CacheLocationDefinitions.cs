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

    public static CacheLocationRegistry Default { get; } =
        new([
            new CacheLocationDefinition(
                CacheLocationKind.GitLinkContent,
                "Git link content",
                context => new(CacheLocationKind.GitLinkContent, context.GitLinkCacheRoot),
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

    private static CacheLocationDefinition CreateTemporary(
        CacheLocationKind kind,
        string displayName,
        Func<IFileSystem, string, string> resolveRoot,
        ICacheCandidateEnumerator candidateEnumerator
    ) =>
        new(
            kind,
            displayName,
            context => new(kind, resolveRoot(context.FileSystem, context.TemporaryRoot)),
            candidateEnumerator,
            fileSystem => new(kind, resolveRoot(fileSystem, fileSystem.Path.GetTempPath()))
        );
}
