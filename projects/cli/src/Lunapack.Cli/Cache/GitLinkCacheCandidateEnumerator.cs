using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal sealed class GitLinkCacheCandidateEnumerator : ICacheCandidateEnumerator
{
    public CacheCandidateEnumeration Enumerate(IFileSystem fileSystem, CacheLocation location)
    {
        var paths = new List<string>();
        var errors = new List<string>();
        var unmanagedCount = 0;
        foreach (
            var sourcePath in fileSystem.Directory.EnumerateDirectories(
                location.Root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            if (!IsLowerHex(fileSystem.Path.GetFileName(sourcePath), 64))
            {
                unmanagedCount++;
                continue;
            }

            var validatedSource = CachePathGuard.ValidateEntry(
                fileSystem,
                location.Root,
                sourcePath
            );
            if (validatedSource.Value is null)
            {
                errors.Add(validatedSource.Error ?? "The cache source directory is invalid.");
                continue;
            }

            AddCommitEntries(fileSystem, sourcePath, paths, ref unmanagedCount, errors);
        }

        foreach (
            var file in fileSystem.Directory.EnumerateFiles(
                location.Root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            unmanagedCount++;
        }

        return new(paths, unmanagedCount, errors);
    }

    private static void AddCommitEntries(
        IFileSystem fileSystem,
        string sourcePath,
        List<string> entries,
        ref int unmanagedCount,
        List<string> errors
    )
    {
        try
        {
            foreach (
                var commitPath in fileSystem.Directory.EnumerateDirectories(
                    sourcePath,
                    "*",
                    SearchOption.TopDirectoryOnly
                )
            )
            {
                var commitLength = fileSystem.Path.GetFileName(commitPath).Length;
                if (
                    commitLength is 40 or 64
                    && IsLowerHex(fileSystem.Path.GetFileName(commitPath), commitLength)
                )
                {
                    entries.Add(commitPath);
                }
                else
                {
                    unmanagedCount++;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Add($"Unable to enumerate Git cache source '{sourcePath}': {exception.Message}");
        }
    }

    private static bool IsLowerHex(string value, int expectedLength) =>
        value.Length == expectedLength && IsLowerHex(value.AsSpan());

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
