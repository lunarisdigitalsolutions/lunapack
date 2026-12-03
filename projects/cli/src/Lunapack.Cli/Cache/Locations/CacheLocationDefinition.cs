using System.IO.Abstractions;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.Cache.Locations;

internal sealed class CacheLocationDefinition(
    CacheLocationKind kind,
    string displayName,
    Func<CacheLocationResolutionContext, CacheLocation> resolve,
    ICacheCandidateEnumerator candidateEnumerator,
    Func<IFileSystem, CacheLocation>? resolveTemporary = null
) : ICacheLocationDefinition
{
    public string DisplayName { get; } = displayName;

    public CacheLocationKind Kind { get; } = kind;

    public bool SupportsTemporaryResolution => resolveTemporary is not null;

    public CacheCandidateEnumeration Enumerate(IFileSystem fileSystem, CacheLocation location) =>
        candidateEnumerator.Enumerate(fileSystem, location);

    public string GetCoordinatedPath(
        IFileSystem fileSystem,
        CacheLocation location,
        string entryPath
    ) => candidateEnumerator.GetCoordinatedPath(fileSystem, location, entryPath);

    public CacheLocation Resolve(CacheLocationResolutionContext context) => resolve(context);

    public CacheLocation ResolveTemporary(IFileSystem fileSystem) =>
        resolveTemporary is not null
            ? resolveTemporary(fileSystem)
            : throw new InvalidOperationException(
                $"The cache location kind '{Kind}' is not a temporary location."
            );
}
