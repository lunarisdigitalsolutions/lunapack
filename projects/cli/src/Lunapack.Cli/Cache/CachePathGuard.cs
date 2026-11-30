using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;

namespace Lunapack.Cli.Cache;

internal static class CachePathGuard
{
    public static ManifestOperationResult<string> ValidateRoot(IFileSystem fileSystem, string root)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        try
        {
            if (!fileSystem.Path.IsPathRooted(root))
            {
                return ManifestOperationResult<string>.Failure(
                    $"Cache location '{root}' is not an absolute path."
                );
            }

            if (ProjectPath.ContainsUnsafePathCharacters(root))
            {
                return ManifestOperationResult<string>.Failure(
                    $"Cache location '{root}' contains unsafe path characters."
                );
            }

            var fullRoot = ResolvePhysicalRoot(fileSystem, fileSystem.Path.GetFullPath(root));
            if (FileSystemEntryExists(fileSystem, fullRoot))
            {
                var attributes = fileSystem.File.GetAttributes(fullRoot);
                if (!attributes.HasFlag(FileAttributes.Directory))
                {
                    return ManifestOperationResult<string>.Failure(
                        $"Cache location '{root}' must be a non-aliased directory."
                    );
                }
            }

            return ManifestOperationResult<string>.Success(fullRoot);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return ManifestOperationResult<string>.Failure(
                $"Unable to validate cache location '{root}': {exception.Message}"
            );
        }
    }

    public static ManifestOperationResult<string> ValidateEntry(
        IFileSystem fileSystem,
        string root,
        string entryPath
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        var validatedRoot = ValidateRoot(fileSystem, root);
        if (validatedRoot.Value is not { } fullRoot)
        {
            return ManifestOperationResult<string>.Failure(
                validatedRoot.Error ?? "The cache location is invalid."
            );
        }

        try
        {
            if (!fileSystem.Path.IsPathRooted(entryPath))
            {
                return ManifestOperationResult<string>.Failure(
                    $"Cache entry '{entryPath}' is not an absolute path."
                );
            }

            var lexicalRoot = fileSystem.Path.GetFullPath(root);
            var lexicalEntry = fileSystem.Path.GetFullPath(entryPath);
            var relativePath = fileSystem.Path.GetRelativePath(lexicalRoot, lexicalEntry);
            var normalized = ProjectPath.Normalize(relativePath);
            if (
                string.Equals(normalized, ".", StringComparison.Ordinal)
                || fileSystem.Path.IsPathRooted(relativePath)
                || string.Equals(normalized, "..", StringComparison.Ordinal)
                || normalized.StartsWith("../", StringComparison.Ordinal)
            )
            {
                return ManifestOperationResult<string>.Failure(
                    $"Cache entry '{ProjectPath.Normalize(entryPath)}' is outside '{ProjectPath.Normalize(root)}'."
                );
            }

            if (ProjectPath.ContainsUnsafePathCharacters(normalized))
            {
                return ManifestOperationResult<string>.Failure(
                    $"Cache entry '{ProjectPath.Normalize(entryPath)}' contains unsafe path characters."
                );
            }

            var currentPath = fullRoot;
            foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                currentPath = fileSystem.Path.Combine(currentPath, segment);
                if (!FileSystemEntryExists(fileSystem, currentPath))
                {
                    continue;
                }

                if (fileSystem.File.GetAttributes(currentPath).HasFlag(FileAttributes.ReparsePoint))
                {
                    return ManifestOperationResult<string>.Failure(
                        $"Cache entry '{ProjectPath.Normalize(entryPath)}' crosses a link or reparse point."
                    );
                }
            }

            return ManifestOperationResult<string>.Success(
                fileSystem.Path.GetFullPath(
                    fileSystem.Path.Combine([fullRoot, .. normalized.Split('/')])
                )
            );
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return ManifestOperationResult<string>.Failure(
                $"Unable to validate cache entry '{entryPath}': {exception.Message}"
            );
        }
    }

    private static bool FileSystemEntryExists(IFileSystem fileSystem, string path) =>
        fileSystem.File.Exists(path) || fileSystem.Directory.Exists(path);

    private static string ResolvePhysicalRoot(IFileSystem fileSystem, string fullRoot)
    {
        if (fileSystem is not FileSystem)
        {
            return fullRoot;
        }

        var missingSegments = new Stack<string>();
        var existingRoot = fileSystem.Path.TrimEndingDirectorySeparator(fullRoot);
        while (!fileSystem.Directory.Exists(existingRoot))
        {
            if (fileSystem.File.Exists(existingRoot))
            {
                throw new IOException($"Cache location '{fullRoot}' is a file.");
            }

            var parent = fileSystem.Path.GetDirectoryName(existingRoot);
            if (string.IsNullOrEmpty(parent))
            {
                throw new IOException($"Cache location '{fullRoot}' has no existing parent.");
            }

            var segment = fileSystem.Path.GetFileName(existingRoot);
            if (string.IsNullOrEmpty(segment))
            {
                throw new IOException($"Cache location '{fullRoot}' cannot be resolved.");
            }

            missingSegments.Push(segment);
            existingRoot = parent;
        }

        var canonical = CanonicalProjectPath.Resolve(fileSystem, existingRoot);
        if (canonical.Value is not { } physicalRoot)
        {
            throw new IOException(canonical.Error ?? "The cache location root is invalid.");
        }

        return fileSystem.Path.GetFullPath(
            fileSystem.Path.Combine([physicalRoot, .. missingSegments])
        );
    }
}
