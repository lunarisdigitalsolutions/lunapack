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
            var name = fileSystem.Path.GetFileName(path);
            if (IsRecognizedName(name))
            {
                entries.Add(path);
                continue;
            }

            try
            {
                _ = fileSystem.File.GetAttributes(path);
                unmanagedCount++;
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

    private static bool IsRecognizedName(string name) =>
        PackContentCache.IsEntryName(name)
        || PackContentCache.IsStageName(name)
        || PackContentCache.IsQuarantineName(name);
}
