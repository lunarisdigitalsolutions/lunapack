using System.IO.Abstractions;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.Cache.Locations;

internal sealed class ProjectGitMetadataCacheCandidateEnumerator : ICacheCandidateEnumerator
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
                var recognized =
                    !attributes.HasFlag(FileAttributes.Directory)
                    && IsProjectMetadataFile(fileSystem.Path.GetFileName(path));
                if (recognized)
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

    public string GetCoordinatedPath(
        IFileSystem fileSystem,
        CacheLocation location,
        string entryPath
    )
    {
        if (fileSystem.Path.GetExtension(entryPath).Equals(".json", StringComparison.Ordinal))
        {
            return entryPath;
        }

        const int finalMetadataNameLength = 64 + 5;
        var fileName = fileSystem.Path.GetFileName(entryPath);
        var directory = fileSystem.Path.GetDirectoryName(entryPath);
        if (string.IsNullOrEmpty(directory) || fileName.Length <= finalMetadataNameLength)
        {
            return entryPath;
        }

        return fileSystem.Path.Combine(
            directory,
            fileName.AsSpan(0, finalMetadataNameLength).ToString()
        );
    }

    private static bool IsProjectMetadataFile(string fileName)
    {
        const string extension = ".json";
        if (
            fileName.Length == 64 + extension.Length
            && fileName.EndsWith(extension, StringComparison.Ordinal)
        )
        {
            return IsLowerHex(fileName.AsSpan(0, 64));
        }

        const string temporarySeparator = ".json.";
        const string temporaryExtension = ".tmp";
        if (
            fileName.Length != 64 + temporarySeparator.Length + 32 + temporaryExtension.Length
            || !fileName.AsSpan(64).StartsWith(temporarySeparator, StringComparison.Ordinal)
            || !fileName.EndsWith(temporaryExtension, StringComparison.Ordinal)
        )
        {
            return false;
        }

        return IsLowerHex(fileName.AsSpan(0, 64))
            && IsLowerHex(fileName.AsSpan(64 + temporarySeparator.Length, 32));
    }

    private static bool IsLowerHex(ReadOnlySpan<char> value)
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
