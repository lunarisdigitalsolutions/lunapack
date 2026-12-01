using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Cache;

internal sealed class CacheEntryRemover(
    IFileSystem fileSystem,
    IOperationSnapshotSecurity snapshotSecurity
) : ICacheEntryRemover
{
    public ManifestOperationResult<bool> Remove(CacheLocation location, string path)
    {
        var validated = CachePathGuard.ValidateEntry(
            fileSystem,
            location.Root,
            path,
            location.RejectRootAliases
        );
        if (validated.Value is not { } entryPath)
        {
            return ManifestOperationResult<bool>.Failure(
                validated.Error ?? "The cache entry path is invalid."
            );
        }

        try
        {
            if (!fileSystem.File.Exists(entryPath) && !fileSystem.Directory.Exists(entryPath))
            {
                return ManifestOperationResult<bool>.Success(false);
            }

            var attributes = fileSystem.File.GetAttributes(entryPath);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return ManifestOperationResult<bool>.Failure(
                    $"Cache entry '{entryPath}' is a link or reparse point."
                );
            }

            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                fileSystem.File.SetAttributes(entryPath, FileAttributes.Normal);
                fileSystem.File.Delete(entryPath);
                return ManifestOperationResult<bool>.Success(true);
            }

            var files = ValidateAndCollectFiles(entryPath);
            snapshotSecurity.PrepareForDelete(fileSystem, entryPath);
            foreach (var file in files)
            {
                fileSystem.File.SetAttributes(file, FileAttributes.Normal);
            }

            fileSystem.Directory.Delete(entryPath, recursive: true);
            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
                        or OverflowException
            )
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to remove cache entry '{path}': {exception.Message}"
            );
        }
    }

    private List<string> ValidateAndCollectFiles(string entryPath)
    {
        var files = new List<string>();
        var directories = new Stack<string>();
        directories.Push(entryPath);
        while (directories.TryPop(out var directory))
        {
            var currentAttributes = fileSystem.File.GetAttributes(directory);
            if (currentAttributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException(
                    $"Cache entry '{entryPath}' contains a link or reparse point."
                );
            }

            foreach (
                var child in fileSystem.Directory.EnumerateFileSystemEntries(
                    directory,
                    "*",
                    SearchOption.TopDirectoryOnly
                )
            )
            {
                var childAttributes = fileSystem.File.GetAttributes(child);
                if (childAttributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new IOException(
                        $"Cache entry '{entryPath}' contains a link or reparse point at '{child}'."
                    );
                }

                if (childAttributes.HasFlag(FileAttributes.Directory))
                {
                    directories.Push(child);
                }
                else
                {
                    files.Add(child);
                }
            }
        }

        return files;
    }
}
