using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal sealed record CacheLocationResolutionContext(
    IFileSystem FileSystem,
    string GitLinkCacheRoot,
    string TemporaryRoot,
    string ProjectGitCacheRoot,
    string LegacyProjectGitCacheRoot,
    string SettingsDirectory,
    string CoordinationRoot
);
