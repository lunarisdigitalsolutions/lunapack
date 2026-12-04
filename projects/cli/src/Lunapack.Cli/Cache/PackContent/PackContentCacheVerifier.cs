using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;

namespace Lunapack.Cli.Cache.PackContent;

internal static class PackContentCacheVerifier
{
    internal static ManifestOperationResult<PackContentCacheVerification> Verify(
        IFileSystem fileSystem,
        string root,
        string entryPath,
        PackContentCacheProvider provider,
        PackContentCacheIdentity? identity,
        ResourceLimits limits,
        bool verifyHashes,
        CancellationToken cancellationToken = default
    )
    {
        var validated = CachePathGuard.ValidateEntry(
            fileSystem,
            root,
            entryPath,
            rejectRootAliases: true
        );
        if (validated.Value is not { } validPath)
        {
            return ManifestOperationResult<PackContentCacheVerification>.Failure(
                validated.Error ?? "The pack-content cache entry path is invalid."
            );
        }

        var parsed = PackContentCacheMetadataParser.Parse(
            fileSystem,
            validPath,
            limits,
            cancellationToken
        );
        if (!parsed.IsSuccess)
        {
            return ManifestOperationResult<PackContentCacheVerification>.Failure(
                parsed.Error ?? "The pack-content cache entry metadata is invalid.",
                parsed.ErrorKind
            );
        }

        var (metadata, manifest) = parsed.Value;
        if (metadata.Provider != provider || identity is not null && !Matches(metadata, identity))
        {
            return ManifestOperationResult<PackContentCacheVerification>.Failure(
                "The pack-content cache identity does not match metadata."
            );
        }

        var files = VerifyFiles(
            fileSystem,
            validPath,
            manifest,
            limits,
            verifyHashes,
            cancellationToken
        );
        return files.IsSuccess
            ? ManifestOperationResult<PackContentCacheVerification>.Success(
                new(metadata, manifest, validPath)
            )
            : ManifestOperationResult<PackContentCacheVerification>.Failure(
                files.Error ?? "The pack-content cache entry is invalid.",
                files.ErrorKind
            );
    }

    internal static PackContentCacheEntryInspection Inspect(
        IFileSystem fileSystem,
        string root,
        string entryPath,
        PackContentCacheProvider provider,
        ResourceLimits limits,
        CancellationToken cancellationToken = default
    )
    {
        var name = fileSystem.Path.GetFileName(entryPath);
        var validated = CachePathGuard.ValidateEntry(
            fileSystem,
            root,
            entryPath,
            rejectRootAliases: true
        );
        if (validated.Value is not { } validPath)
        {
            return FailureInspection(
                provider,
                validated.Error ?? "The pack-content cache entry path is invalid."
            );
        }

        if (PackContentCache.IsStageName(name))
        {
            return new(provider, null, null, PackContentCacheValidationState.Stage);
        }

        if (PackContentCache.IsQuarantineName(name))
        {
            return new(provider, null, null, PackContentCacheValidationState.Quarantine);
        }

        var parsed = PackContentCacheMetadataParser.Parse(
            fileSystem,
            validPath,
            limits,
            cancellationToken
        );
        if (!parsed.IsSuccess)
        {
            return FailureInspection(
                provider,
                parsed.Error ?? "The pack-content cache entry metadata is invalid.",
                parsed.ErrorKind
            );
        }

        var (metadata, manifest) = parsed.Value;
        var identity = FormatIdentity(metadata);
        if (metadata.Provider != provider)
        {
            return new(
                provider,
                metadata.Version,
                identity,
                PackContentCacheValidationState.Corrupt,
                "The pack-content cache provider does not match its location."
            );
        }

        var files = VerifyFiles(
            fileSystem,
            validPath,
            manifest,
            limits,
            verifyHashes: true,
            cancellationToken
        );
        return files.IsSuccess
            ? new(provider, metadata.Version, identity, PackContentCacheValidationState.Valid)
            : FailureInspection(
                provider,
                files.Error ?? "The pack-content cache entry is invalid.",
                files.ErrorKind,
                metadata.Version,
                identity
            );
    }

    internal static string? ResolveChild(IFileSystem fileSystem, string root, string relativePath)
    {
        var normalized = PackContentCache.NormalizeRelativePath(relativePath);
        if (
            normalized is null
            || !string.Equals(normalized, relativePath, StringComparison.Ordinal)
        )
        {
            return null;
        }

        var candidate = fileSystem.Path.GetFullPath(
            fileSystem.Path.Combine([root, .. normalized.Split('/')])
        );
        var fullRoot = fileSystem.Path.GetFullPath(root);
        var relative = fileSystem.Path.GetRelativePath(fullRoot, candidate);
        return
            fileSystem.Path.IsPathRooted(relative)
            || string.Equals(relative, "..", StringComparison.Ordinal)
            || relative.StartsWith(
                ".." + fileSystem.Path.DirectorySeparatorChar,
                StringComparison.Ordinal
            )
            ? null
            : candidate;
    }

    internal static PackContentCacheEntryInspection FailureInspection(
        PackContentCacheProvider provider,
        string error,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General,
        int? formatVersion = null,
        string? identity = null
    ) => new(provider, formatVersion, identity, ClassifyState(error, errorKind), error);

    private static ManifestOperationResult<bool> VerifyFiles(
        IFileSystem fileSystem,
        string entryPath,
        PackContentIntegrityManifest manifest,
        ResourceLimits limits,
        bool verifyHashes,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var inventory = CollectActualFiles(fileSystem, entryPath, limits, cancellationToken);
            if (inventory.Value is not { } actual)
            {
                return Failure(inventory.Error!, inventory.ErrorKind);
            }

            var contentPath = actual.ContentPath;
            var actualFiles = actual.Files;
            if (actualFiles.Count != manifest.Files.Count)
            {
                return Failure("The pack-content cache file set does not match its manifest.");
            }

            foreach (var file in manifest.Files)
            {
                if (
                    !actualFiles.TryGetValue(file.Path, out var actualLength)
                    || actualLength != file.SizeBytes
                )
                {
                    return Failure("The pack-content cache file size is invalid.");
                }
            }

            if (!verifyHashes)
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            foreach (var file in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var hashResult = VerifyFileHash(fileSystem, contentPath, file, cancellationToken);
                if (!hashResult.IsSuccess)
                {
                    return hashResult;
                }
            }

            return ManifestOperationResult<bool>.Success(true);
        }
        catch (OperationCanceledException)
        {
            throw;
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
            return Failure("The pack-content cache entry is unreadable or malformed.");
        }
    }

    private static ManifestOperationResult<ActualFileInventory> CollectActualFiles(
        IFileSystem fileSystem,
        string entryPath,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        var contentPath = fileSystem.Path.Combine(entryPath, PackContentCache.ContentDirectoryName);
        var rootAttributes = fileSystem.File.GetAttributes(contentPath);
        if (
            rootAttributes.HasFlag(FileAttributes.ReparsePoint)
            || !rootAttributes.HasFlag(FileAttributes.Directory)
        )
        {
            return ManifestOperationResult<ActualFileInventory>.Failure(
                "The pack-content cache contains an unsafe content directory."
            );
        }

        var inventory = new ActualFileInventory(
            contentPath,
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );
        var pending = new Stack<string>([contentPath]);
        while (pending.TryPop(out var directory))
        {
            var inspected = InspectContentDirectory(
                fileSystem,
                directory,
                inventory,
                pending,
                limits,
                cancellationToken
            );
            if (!inspected.IsSuccess)
            {
                return ManifestOperationResult<ActualFileInventory>.Failure(
                    inspected.Error!,
                    inspected.ErrorKind
                );
            }
        }

        return ManifestOperationResult<ActualFileInventory>.Success(inventory);
    }

    private static ManifestOperationResult<bool> InspectContentDirectory(
        IFileSystem fileSystem,
        string directory,
        ActualFileInventory inventory,
        Stack<string> pending,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directoryAttributes = fileSystem.File.GetAttributes(directory);
        if (
            directoryAttributes.HasFlag(FileAttributes.ReparsePoint)
            || !directoryAttributes.HasFlag(FileAttributes.Directory)
        )
        {
            return Failure("The pack-content cache contains an unsafe directory.");
        }

        foreach (
            var child in fileSystem.Directory.EnumerateFileSystemEntries(
                directory,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            inventory.EntryCount++;
            if (inventory.EntryCount > limits.FilesPerGraph)
            {
                return Failure(
                    "The pack-content cache exceeds the filesystem entry limit.",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            var inspected = InspectContentChild(fileSystem, child, inventory, pending, limits);
            if (!inspected.IsSuccess)
            {
                return inspected;
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private static ManifestOperationResult<bool> InspectContentChild(
        IFileSystem fileSystem,
        string child,
        ActualFileInventory inventory,
        Stack<string> pending,
        ResourceLimits limits
    )
    {
        var attributes = fileSystem.File.GetAttributes(child);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return Failure("The pack-content cache contains a link.");
        }

        if (attributes.HasFlag(FileAttributes.Directory))
        {
            pending.Push(child);
            return ManifestOperationResult<bool>.Success(true);
        }

        if (attributes.HasFlag(FileAttributes.Device))
        {
            return Failure("The pack-content cache contains a non-regular file.");
        }

        var relative = fileSystem
            .Path.GetRelativePath(inventory.ContentPath, child)
            .Replace('\\', '/');
        if (PackContentCache.NormalizeRelativePath(relative) is null)
        {
            return Failure("The pack-content cache contains an unsafe path.");
        }

        var length = fileSystem.FileInfo.New(child).Length;
        if (length < 0 || !inventory.TryAdd(relative, length, limits.PackSnapshotBytes))
        {
            var resourceLimit = length > limits.PackSnapshotBytes - inventory.TotalBytes;
            return Failure(
                "The pack-content cache exceeds resource limits or contains duplicate paths.",
                resourceLimit
                    ? ManifestOperationErrorKind.ResourceLimitExceeded
                    : ManifestOperationErrorKind.General
            );
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private static ManifestOperationResult<bool> VerifyFileHash(
        IFileSystem fileSystem,
        string contentPath,
        PackContentIntegrityFile file,
        CancellationToken cancellationToken
    )
    {
        var path = ResolveChild(fileSystem, contentPath, file.Path);
        if (path is null)
        {
            return Failure("The pack-content cache contains an unsafe path.");
        }

        try
        {
            var attributes = fileSystem.File.GetAttributes(path);
            if (
                attributes.HasFlag(FileAttributes.ReparsePoint)
                || attributes.HasFlag(FileAttributes.Directory)
                || attributes.HasFlag(FileAttributes.Device)
            )
            {
                return Failure("The pack-content cache contains a link or non-regular file.");
            }

            using var stream = fileSystem.File.Open(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read
            );
            if (stream.Length != file.SizeBytes)
            {
                return Failure("The pack-content cache file size is invalid.");
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81_920];
            long total = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = stream.Read(buffer);
                if (read == 0)
                {
                    break;
                }

                if (read > file.SizeBytes - total)
                {
                    return Failure("The pack-content cache file size is invalid.");
                }

                hash.AppendData(buffer, 0, read);
                total += read;
            }

            if (total != file.SizeBytes)
            {
                return Failure("The pack-content cache file size is invalid.");
            }

            var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            return string.Equals(actual, file.Sha256, StringComparison.Ordinal)
                ? ManifestOperationResult<bool>.Success(true)
                : Failure("The pack-content cache file hash is invalid.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure("The pack-content cache file is unreadable.");
        }
    }

    private static bool Matches(
        PackContentCacheMetadata metadata,
        PackContentCacheIdentity identity
    ) =>
        metadata.Provider == identity.Provider
        && string.Equals(
            metadata.NormalizedIdentity,
            identity.NormalizedIdentity,
            StringComparison.Ordinal
        )
        && string.Equals(
            metadata.ImmutableRevision,
            identity.ImmutableRevision,
            StringComparison.Ordinal
        )
        && string.Equals(
            metadata.SelectedPackRoot,
            identity.SelectedPackRoot,
            StringComparison.Ordinal
        )
        && string.Equals(
            metadata.PackManifestIdentity,
            identity.PackManifestIdentity,
            StringComparison.Ordinal
        )
        && string.Equals(
            metadata.OciManifestDigest,
            identity.OciManifestDigest,
            StringComparison.Ordinal
        )
        && string.Equals(
            metadata.OciMetadataDigest,
            identity.OciMetadataDigest,
            StringComparison.Ordinal
        )
        && string.Equals(
            metadata.OciContentLayerDigest,
            identity.OciContentLayerDigest,
            StringComparison.Ordinal
        );

    private static string FormatIdentity(PackContentCacheMetadata metadata) =>
        metadata.Provider is PackContentCacheProvider.Git
            ? $"commit:{metadata.ImmutableRevision}"
            : $"digest:{metadata.ImmutableRevision}";

    private static PackContentCacheValidationState ClassifyState(
        string error,
        ManifestOperationErrorKind errorKind
    )
    {
        if (
            errorKind is ManifestOperationErrorKind.ResourceLimitExceeded
            || error.Contains("exceeds", StringComparison.OrdinalIgnoreCase)
            || error.Contains("more than", StringComparison.OrdinalIgnoreCase)
            || error.Contains("byte inventory bound", StringComparison.OrdinalIgnoreCase)
        )
        {
            return PackContentCacheValidationState.ResourceLimit;
        }

        return
            error.Contains("link", StringComparison.OrdinalIgnoreCase)
            || error.Contains("reparse", StringComparison.OrdinalIgnoreCase)
            || error.Contains("unsafe", StringComparison.OrdinalIgnoreCase)
            || error.Contains("outside", StringComparison.OrdinalIgnoreCase)
            ? PackContentCacheValidationState.Unsafe
            : PackContentCacheValidationState.Corrupt;
    }

    private sealed class ActualFileInventory(string contentPath, IEqualityComparer<string> comparer)
    {
        public string ContentPath { get; } = contentPath;

        public Dictionary<string, long> Files { get; } = new(comparer);

        public long TotalBytes { get; private set; }

        public long EntryCount { get; set; }

        public bool TryAdd(string path, long length, long byteLimit)
        {
            if (length > byteLimit - TotalBytes || !Files.TryAdd(path, length))
            {
                return false;
            }

            TotalBytes += length;
            return true;
        }
    }

    private static ManifestOperationResult<bool> Failure(
        string error,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General
    ) => ManifestOperationResult<bool>.Failure(error, errorKind);
}
