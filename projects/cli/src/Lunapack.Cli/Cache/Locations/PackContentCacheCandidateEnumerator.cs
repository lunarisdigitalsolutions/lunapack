using System.IO.Abstractions;
using Lunapack.Cli.Cache.PackContent;

namespace Lunapack.Cli.Cache.Locations;

internal sealed class PackContentCacheCandidateEnumerator : ICacheCandidateEnumerator
{
    public CacheCandidateEnumeration Enumerate(IFileSystem fileSystem, CacheLocation location)
    {
        var entries = new List<string>();
        var errors = new List<string>();
        var unmanagedCount = 0;
        foreach (
            var path in fileSystem.Directory.EnumerateFileSystemEntries(
                location.Root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            try
            {
                var name = fileSystem.Path.GetFileName(path);
                var attributes = fileSystem.File.GetAttributes(path);
                if (
                    !attributes.HasFlag(FileAttributes.ReparsePoint)
                    && attributes.HasFlag(FileAttributes.Directory)
                    && (IsEntryName(name) || PackContentCache.IsStageName(name))
                )
                {
                    entries.Add(path);
                }
                else
                {
                    unmanagedCount++;
                }
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                errors.Add(
                    $"Unable to inspect pack-content cache candidate '{path}': {exception.Message}"
                );
            }
        }

        return new(entries, unmanagedCount, errors);
    }

    private static bool IsEntryName(string name) =>
        name.Length == 64 && PackContentCacheMetadataParser.IsLowerHex(name);
}
