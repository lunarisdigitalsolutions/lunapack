using System.IO.Abstractions;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.Cache.Locations;

internal sealed class GuidCacheCandidateEnumerator : ICacheCandidateEnumerator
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
                var attributes = fileSystem.File.GetAttributes(path);
                var name = fileSystem.Path.GetFileName(path);
                if (
                    attributes.HasFlag(FileAttributes.Directory)
                    && name.Length == 32
                    && IsLowerHex(name)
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
                errors.Add($"Unable to inspect cache candidate '{path}': {exception.Message}");
            }
        }

        return new(entries, unmanagedCount, errors);
    }

    private static bool IsLowerHex(string value)
    {
        foreach (var character in value)
        {
            if (!char.IsAsciiDigit(character) && character is < 'a' or > 'f')
            {
                return false;
            }
        }

        return value.Length > 0;
    }
}
