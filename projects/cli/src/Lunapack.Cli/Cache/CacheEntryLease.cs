using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Cache;

internal sealed class CacheEntryLease : IDisposable
{
    internal const string CoordinationDirectoryName = ".lunapack-leases";
    private const int RetryDelayMilliseconds = 10;
    private const int NewEntryAttempts = 64;
    private readonly Stream _stream;
    private bool _disposed;

    private CacheEntryLease(Stream stream)
    {
        _stream = stream;
    }

    public static CacheEntryLease Acquire(
        IFileSystem fileSystem,
        CacheLocation location,
        string entryPath,
        CancellationToken cancellationToken = default
    )
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attempt = TryAcquire(fileSystem, location, entryPath, createIfMissing: true);
            if (attempt.Status is CacheEntryLeaseStatus.Acquired && attempt.Lease is { } lease)
            {
                return lease;
            }

            if (attempt.Status is CacheEntryLeaseStatus.Active)
            {
                Thread.Sleep(RetryDelayMilliseconds);
                continue;
            }

            throw new IOException(attempt.Error ?? "Unable to acquire a cache entry lease.");
        }
    }

    public static (string Path, CacheEntryLease Lease) AcquireForNewEntry(
        IFileSystem fileSystem,
        CacheLocation location,
        string namePrefix,
        CancellationToken cancellationToken = default
    )
    {
        for (var attempt = 0; attempt < NewEntryAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = fileSystem.Path.Combine(location.Root, $"{namePrefix}{Guid.NewGuid():N}");
            var acquired = TryAcquire(fileSystem, location, path, createIfMissing: true);
            if (acquired.Status is CacheEntryLeaseStatus.Active)
            {
                // Another lease held by this operation may use this bucket.
                continue;
            }

            if (acquired.Lease is not { } lease)
            {
                throw new IOException(acquired.Error ?? "Unable to acquire a cache entry lease.");
            }

            if (!fileSystem.File.Exists(path) && !fileSystem.Directory.Exists(path))
            {
                return (path, lease);
            }

            lease.Dispose();
        }

        throw new IOException($"Unable to reserve a new cache entry in '{location.Root}'.");
    }

    public static CacheEntryLeaseAttempt TryAcquire(
        IFileSystem fileSystem,
        CacheLocation location,
        string entryPath,
        bool createIfMissing
    )
    {
        string bucketPath;
        try
        {
            bucketPath = GetBucketPath(fileSystem, location, entryPath);
            if (createIfMissing)
            {
                var coordinationDirectory = fileSystem.Path.GetDirectoryName(bucketPath);
                if (string.IsNullOrEmpty(coordinationDirectory))
                {
                    return Failed("The cache lease directory could not be identified.");
                }

                EnsureCoordinationDirectory(fileSystem, location, coordinationDirectory);
            }
            else if (
                !fileSystem.File.Exists(bucketPath) && !fileSystem.Directory.Exists(bucketPath)
            )
            {
                return new(CacheEntryLeaseStatus.Inactive);
            }

            var stream = OpenBucket(
                fileSystem,
                bucketPath,
                createIfMissing,
                location.CoordinationSecurityRoot is not null
            );
            return new(CacheEntryLeaseStatus.Acquired, new CacheEntryLease(stream), Error: null);
        }
        catch (IOException exception) when (IsSharingViolation(exception))
        {
            return new(CacheEntryLeaseStatus.Active);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return Failed($"Unable to acquire a cache entry lease: {exception.Message}");
        }
    }

    private static Stream OpenBucket(
        IFileSystem fileSystem,
        string bucketPath,
        bool createIfMissing,
        bool requirePrivateFile
    )
    {
        while (true)
        {
            if (fileSystem.Directory.Exists(bucketPath) || fileSystem.File.Exists(bucketPath))
            {
                var pathError = requirePrivateFile
                    ? UserSettingsPathSecurity.ValidatePrivateFileForUse(fileSystem, bucketPath)
                    : UserSettingsPathSecurity.ValidateFileForUse(fileSystem, bucketPath);
                if (pathError is not null)
                {
                    throw new IOException(pathError);
                }

                return fileSystem.File.Open(
                    bucketPath,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }

            if (!createIfMissing)
            {
                throw new FileNotFoundException("The cache lease file does not exist.", bucketPath);
            }

            try
            {
                return UserSettingsPathSecurity.CreatePrivateFile(fileSystem, bucketPath);
            }
            catch (IOException)
                when (fileSystem.File.Exists(bucketPath) || fileSystem.Directory.Exists(bucketPath))
            {
                // Another producer won the CreateNew race. Validate and open its inode.
            }
        }
    }

    public static CacheEntryLeaseAttempt Probe(
        IFileSystem fileSystem,
        CacheLocation location,
        string entryPath
    )
    {
        using var attempt = TryAcquire(fileSystem, location, entryPath, createIfMissing: false);
        return attempt.Status is CacheEntryLeaseStatus.Acquired
            ? new(CacheEntryLeaseStatus.Inactive)
            : new(attempt.Status, Error: attempt.Error);
    }

    internal static string GetBucketPath(
        IFileSystem fileSystem,
        CacheLocation location,
        string entryPath
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(location);
        if (string.IsNullOrWhiteSpace(location.Root))
        {
            throw new ArgumentException("The cache location root is required.", nameof(location));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(entryPath);

        var validatedRoot = CachePathGuard.ValidateRoot(
            fileSystem,
            location.Root,
            location.RejectRootAliases
        );
        if (validatedRoot.Value is not { } root)
        {
            throw new IOException(validatedRoot.Error);
        }

        var validatedEntry = CachePathGuard.ValidateEntry(
            fileSystem,
            location.Root,
            entryPath,
            location.RejectRootAliases
        );
        if (validatedEntry.Value is not { } entry)
        {
            throw new IOException(validatedEntry.Error);
        }

        var relative = fileSystem.Path.GetRelativePath(root, entry);
        var normalized = ProjectPath.Normalize(relative);
        var comparable =
            fileSystem.Path.DirectorySeparatorChar == '\\' || OperatingSystem.IsMacOS()
                ? normalized.ToUpperInvariant()
                : normalized;
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(comparable));
        var bucket = Convert.ToHexString(digest, 0, 2)[..3].ToLowerInvariant();
        return fileSystem.Path.Combine(GetCoordinationDirectory(fileSystem, location), bucket);
    }

    internal static string GetCoordinationDirectory(IFileSystem fileSystem, CacheLocation location)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(location);
        var validatedRoot = CachePathGuard.ValidateRoot(
            fileSystem,
            location.Root,
            location.RejectRootAliases
        );
        if (validatedRoot.Value is not { } root)
        {
            throw new IOException(validatedRoot.Error);
        }

        var coordinationRoot = location.CoordinationRoot is null
            ? fileSystem.Path.GetDirectoryName(root)
            : fileSystem.Path.GetFullPath(location.CoordinationRoot);
        if (string.IsNullOrEmpty(coordinationRoot))
        {
            throw new IOException("The cache location parent could not be identified.");
        }

        var comparableRoot =
            fileSystem.Path.DirectorySeparatorChar == '\\' || OperatingSystem.IsMacOS()
                ? root.ToUpperInvariant()
                : root;
        var rootIdentity = Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(comparableRoot)), 0, 8)
            .ToLowerInvariant();
        return fileSystem.Path.Combine(
            coordinationRoot,
            CoordinationDirectoryName,
            location.Kind.ToString(),
            rootIdentity
        );
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stream.Dispose();
    }

    internal static bool IsSharingViolation(IOException exception)
    {
        var error = exception.HResult & 0xffff;
        return error is 11 or 32 or 33 or 35;
    }

    private static void EnsureCoordinationDirectory(
        IFileSystem fileSystem,
        CacheLocation location,
        string coordinationDirectory
    )
    {
        if (location.CoordinationSecurityRoot is not { } securityRoot)
        {
            fileSystem.Directory.CreateDirectory(coordinationDirectory);
            return;
        }

        var error = UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
            fileSystem,
            securityRoot,
            coordinationDirectory
        );
        if (error is not null)
        {
            throw new IOException(error);
        }
    }

    private static CacheEntryLeaseAttempt Failed(string message) =>
        new(CacheEntryLeaseStatus.Failed, Error: message);
}
