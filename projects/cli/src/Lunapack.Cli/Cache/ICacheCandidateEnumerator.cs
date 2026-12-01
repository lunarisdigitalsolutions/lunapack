using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal interface ICacheCandidateEnumerator
{
    CacheCandidateEnumeration Enumerate(IFileSystem fileSystem, CacheLocation location);

    string GetCoordinatedPath(IFileSystem fileSystem, CacheLocation location, string entryPath) =>
        entryPath;
}
