using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal interface ICacheLocationDefinition
{
    string DisplayName { get; }

    CacheLocationKind Kind { get; }

    bool SupportsTemporaryResolution { get; }

    CacheCandidateEnumeration Enumerate(IFileSystem fileSystem, CacheLocation location);

    string GetCoordinatedPath(IFileSystem fileSystem, CacheLocation location, string entryPath);

    CacheLocation Resolve(CacheLocationResolutionContext context);

    CacheLocation ResolveTemporary(IFileSystem fileSystem);
}
