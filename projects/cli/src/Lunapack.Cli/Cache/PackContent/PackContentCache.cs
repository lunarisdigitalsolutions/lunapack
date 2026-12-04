using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Cache.PackContent;

internal sealed class PackContentCache
{
    internal const string MetadataFileName = "metadata.json";
    internal const string IntegrityFileName = "integrity.json";
    internal const string ContentDirectoryName = "content";
    private const string StagePrefix = ".stage-";
    private const string QuarantinePrefix = ".quarantine-";
    private const int CacheIoRetryAttempts = 5;
    private const int CacheIoRetryDelayMilliseconds = 25;
    private readonly IFileSystem _fileSystem;
    private readonly string _settingsDirectory;

    public PackContentCache(IFileSystem fileSystem)
        : this(fileSystem, new UserSettingsStore(fileSystem).SettingsDirectory) { }

    public PackContentCache(IFileSystem fileSystem, string settingsDirectory)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);
        _settingsDirectory = _fileSystem.Path.GetFullPath(settingsDirectory);
    }

    public CacheLocation GetLocation(PackContentCacheProvider provider) =>
        new(
            provider switch
            {
                PackContentCacheProvider.Git => CacheLocationKind.GitPackContent,
                PackContentCacheProvider.Oci => CacheLocationKind.OciPackContent,
                _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
            },
            GetRoot(provider),
            CoordinationRoot,
            _settingsDirectory,
            RejectRootAliases: true
        );

    internal string CoordinationRoot =>
        _fileSystem.Path.Combine(_settingsDirectory, "cache", "pack-content");

    public string GetRoot(PackContentCacheProvider provider) =>
        _fileSystem.Path.Combine(
            CoordinationRoot,
            provider switch
            {
                PackContentCacheProvider.Git => "git",
                PackContentCacheProvider.Oci => "oci",
                _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
            }
        );

    internal string GetEntryPath(PackContentCacheIdentity identity) =>
        _fileSystem.Path.Combine(GetRoot(identity.Provider), GetEntryName(identity));

    public ManifestOperationResult<bool> Publish(
        PackContentCacheIdentity identity,
        string sourceDirectory,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        var identityError = ValidateIdentity(identity);
        if (identityError is not null)
        {
            return ManifestOperationResult<bool>.Failure(identityError);
        }

        return PublishCore(
            identity,
            sourceDirectory,
            resourceLimits ?? ResourceLimits.Default,
            replaceExisting: false,
            cancellationToken
        );
    }

    public ManifestOperationResult<bool> PublishReplacing(
        PackContentCacheIdentity identity,
        string sourceDirectory,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        var identityError = ValidateIdentity(identity);
        if (identityError is not null)
        {
            return ManifestOperationResult<bool>.Failure(identityError);
        }

        return PublishCore(
            identity,
            sourceDirectory,
            resourceLimits ?? ResourceLimits.Default,
            replaceExisting: true,
            cancellationToken
        );
    }

    public ManifestOperationResult<bool> Invalidate(
        PackContentCacheIdentity identity,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        var identityError = ValidateIdentity(identity);
        if (identityError is not null)
        {
            return ManifestOperationResult<bool>.Failure(identityError);
        }

        var location = GetLocation(identity.Provider);
        var entryPath = GetEntryPath(identity);
        CacheEntryLease? entryLease = null;
        try
        {
            entryLease = CacheEntryLease.Acquire(
                _fileSystem,
                location,
                entryPath,
                cancellationToken
            );
            if (!EntryExists(entryPath))
            {
                return ManifestOperationResult<bool>.Success(false);
            }

            return InvalidateOwnedEntry(
                identity,
                location,
                entryPath,
                resourceLimits ?? ResourceLimits.Default,
                cancellationToken
            );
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
            return ManifestOperationResult<bool>.Failure(
                $"Unable to invalidate pack-content cache entry: {exception.Message}"
            );
        }
        finally
        {
            entryLease?.Dispose();
        }
    }

    private ManifestOperationResult<bool> InvalidateOwnedEntry(
        PackContentCacheIdentity identity,
        CacheLocation location,
        string entryPath,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        var attributes = _fileSystem.File.GetAttributes(entryPath);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return ManifestOperationResult<bool>.Failure(
                "The pack-content cache entry is a link or reparse point and cannot be invalidated."
            );
        }

        var identityCheck = PackContentCacheVerifier.Verify(
            _fileSystem,
            location.Root,
            entryPath,
            identity.Provider,
            identity,
            limits,
            verifyHashes: true,
            cancellationToken
        );
        if (!identityCheck.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(identityCheck.Error!);
        }

        var quarantinePath = _fileSystem.Path.Combine(
            location.Root,
            QuarantinePrefix + Guid.NewGuid().ToString("N")
        );
        using var quarantineLease = CacheEntryLease.Acquire(
            _fileSystem,
            location,
            quarantinePath,
            cancellationToken
        );
        var quarantined = MoveToQuarantine(entryPath, quarantinePath, cancellationToken);
        return quarantined.IsSuccess ? ManifestOperationResult<bool>.Success(true) : quarantined;
    }

    private ManifestOperationResult<bool> PublishCore(
        PackContentCacheIdentity identity,
        string sourceDirectory,
        ResourceLimits limits,
        bool replaceExisting,
        CancellationToken cancellationToken
    )
    {
        var entryPath = GetEntryPath(identity);
        var location = GetLocation(identity.Provider);
        var stagePath = _fileSystem.Path.Combine(
            location.Root,
            StagePrefix + Guid.NewGuid().ToString("N")
        );
        CacheEntryLease? entryLease = null;
        CacheEntryLease? stageLease = null;
        CacheEntryLease? quarantineLease = null;
        try
        {
            entryLease = CacheEntryLease.Acquire(
                _fileSystem,
                location,
                entryPath,
                cancellationToken
            );
            EnsurePrivateDirectory(location.Root, cancellationToken);
            stageLease = CacheEntryLease.Acquire(
                _fileSystem,
                location,
                stagePath,
                cancellationToken
            );
            EnsurePrivateDirectory(stagePath, cancellationToken);
            var prepared = PrepareStage(
                identity,
                sourceDirectory,
                stagePath,
                limits,
                cancellationToken
            );
            if (!prepared.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(prepared.Error!, prepared.ErrorKind);
            }

            return PromoteStage(
                identity,
                location,
                entryPath,
                stagePath,
                limits,
                replaceExisting,
                cancellationToken,
                out quarantineLease
            );
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or ArgumentException
                        or NotSupportedException
                        or OverflowException
            )
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to publish pack-content cache entry: {exception.Message}"
            );
        }
        finally
        {
            TryRemoveOwnedEntry(location, stagePath);
            quarantineLease?.Dispose();
            stageLease?.Dispose();
            entryLease?.Dispose();
        }
    }

    private ManifestOperationResult<bool> PrepareStage(
        PackContentCacheIdentity identity,
        string sourceDirectory,
        string stagePath,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        var contentPath = _fileSystem.Path.Combine(stagePath, ContentDirectoryName);
        EnsurePrivateDirectory(contentPath, cancellationToken);
        var files = BuildManifest(sourceDirectory, contentPath, limits, cancellationToken);
        if (files.Value is not { } manifestFiles)
        {
            return ManifestOperationResult<bool>.Failure(files.Error!, files.ErrorKind);
        }

        var metadataWrite = WriteMetadata(
            _fileSystem.Path.Combine(stagePath, MetadataFileName),
            CreateMetadata(identity),
            limits.LockFileBytes
        );
        if (!metadataWrite.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                metadataWrite.Error!,
                metadataWrite.ErrorKind
            );
        }

        var integrityWrite = WriteIntegrity(
            _fileSystem.Path.Combine(stagePath, IntegrityFileName),
            new() { Version = PackContentCacheMetadata.CurrentVersion, Files = manifestFiles },
            limits.LockFileBytes
        );
        if (!integrityWrite.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                integrityWrite.Error!,
                integrityWrite.ErrorKind
            );
        }

        var parsed = PackContentCacheMetadataParser.Parse(
            _fileSystem,
            stagePath,
            limits,
            cancellationToken
        );
        return parsed.IsSuccess
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(parsed.Error!, parsed.ErrorKind);
    }

    private ManifestOperationResult<bool> PromoteStage(
        PackContentCacheIdentity identity,
        CacheLocation location,
        string entryPath,
        string stagePath,
        ResourceLimits limits,
        bool replaceExisting,
        CancellationToken cancellationToken,
        out CacheEntryLease? quarantineLease
    )
    {
        quarantineLease = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (EntryExists(entryPath))
        {
            var existing = PackContentCacheVerifier.Verify(
                _fileSystem,
                location.Root,
                entryPath,
                identity.Provider,
                identity,
                limits,
                verifyHashes: true,
                cancellationToken
            );
            if (existing.IsSuccess && !replaceExisting)
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            var quarantinePath = _fileSystem.Path.Combine(
                location.Root,
                QuarantinePrefix + Guid.NewGuid().ToString("N")
            );
            quarantineLease = CacheEntryLease.Acquire(
                _fileSystem,
                location,
                quarantinePath,
                cancellationToken
            );
            var quarantined = MoveToQuarantine(entryPath, quarantinePath, cancellationToken);
            if (!quarantined.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(quarantined.Error!);
            }
        }

        MoveCacheDirectory(stagePath, entryPath, cancellationToken);
        return ManifestOperationResult<bool>.Success(true);
    }

    public ManifestOperationResult<string?> Restore(
        PackContentCacheIdentity identity,
        string destinationDirectory,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        var identityError = ValidateIdentity(identity);
        if (identityError is not null)
        {
            return ManifestOperationResult<string?>.Failure(identityError);
        }

        var limits = resourceLimits ?? ResourceLimits.Default;
        var entryPath = GetEntryPath(identity);
        var location = GetLocation(identity.Provider);
        CacheEntryLease? lease = null;
        try
        {
            lease = CacheEntryLease.Acquire(_fileSystem, location, entryPath, cancellationToken);
            if (!EntryExists(entryPath))
            {
                return ManifestOperationResult<string?>.Success(null);
            }

            var verified = PackContentCacheVerifier.Verify(
                _fileSystem,
                location.Root,
                entryPath,
                identity.Provider,
                identity,
                limits,
                verifyHashes: false,
                cancellationToken
            );
            if (verified.Value is not { } entry)
            {
                return ManifestOperationResult<string?>.Success(null);
            }

            return RestoreVerifiedEntry(entry, destinationDirectory, cancellationToken);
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
            return ManifestOperationResult<string?>.Failure(
                $"Unable to restore pack-content cache entry: {exception.Message}"
            );
        }
        finally
        {
            lease?.Dispose();
        }
    }

    private ManifestOperationResult<string?> RestoreVerifiedEntry(
        PackContentCacheVerification entry,
        string destinationDirectory,
        CancellationToken cancellationToken
    )
    {
        _fileSystem.Directory.CreateDirectory(destinationDirectory);
        var destinationRootResult = CachePathGuard.ValidateRoot(
            _fileSystem,
            destinationDirectory,
            rejectRootAliases: true
        );
        if (destinationRootResult.Value is not { } destinationRoot)
        {
            return ManifestOperationResult<string?>.Failure(
                destinationRootResult.Error ?? "The cache restore destination is unsafe or invalid."
            );
        }

        var destinationContent = _fileSystem.Path.Combine(destinationRoot, ContentDirectoryName);
        if (EntryExists(destinationContent))
        {
            return ManifestOperationResult<string?>.Failure(
                "The cache restore destination already contains content."
            );
        }

        var restoreStage = _fileSystem.Path.Combine(
            destinationRoot,
            $".cache-restore-{Guid.NewGuid():N}"
        );
        var restoreLocation = new CacheLocation(
            CacheLocationKind.Operations,
            destinationRoot,
            RejectRootAliases: true
        );
        try
        {
            var stageSecurityError = EnsurePrivateCachePath(
                () => UserSettingsPathSecurity.EnsurePrivateDirectory(_fileSystem, restoreStage),
                cancellationToken
            );
            if (stageSecurityError is not null)
            {
                return ManifestOperationResult<string?>.Failure(stageSecurityError);
            }

            var copied = CopyVerifiedEntry(entry, restoreStage, cancellationToken);
            if (copied.Value is not true)
            {
                return copied.IsSuccess
                    ? ManifestOperationResult<string?>.Success(null)
                    : ManifestOperationResult<string?>.Failure(copied.Error!);
            }

            cancellationToken.ThrowIfCancellationRequested();
            PromoteRestoreStage(restoreStage, destinationContent, cancellationToken);
            restoreStage = string.Empty;
            return ManifestOperationResult<string?>.Success(destinationContent);
        }
        finally
        {
            if (restoreStage.Length > 0)
            {
                TryRemoveOwnedEntry(restoreLocation, restoreStage);
            }
        }
    }

    private static string? EnsurePrivateCachePath(
        Func<string?> ensure,
        CancellationToken cancellationToken
    )
    {
        for (var attempt = 1; attempt <= CacheIoRetryAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var error = ensure();
                cancellationToken.ThrowIfCancellationRequested();
                if (error is null || attempt == CacheIoRetryAttempts)
                {
                    return error;
                }
            }
            catch (Exception exception) when (IsTransientCacheIoFailure(exception))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (attempt == CacheIoRetryAttempts)
                {
                    throw;
                }
            }

            WaitForCacheIoRetry(attempt, cancellationToken);
        }

        return "Unable to secure the pack-content cache restore directory.";
    }

    private void PromoteRestoreStage(
        string restoreStage,
        string destinationContent,
        CancellationToken cancellationToken
    ) => MoveCacheDirectory(restoreStage, destinationContent, cancellationToken);

    private void MoveCacheDirectory(
        string source,
        string destination,
        CancellationToken cancellationToken
    ) => MoveCachePath(() => _fileSystem.Directory.Move(source, destination), cancellationToken);

    private void MoveCacheFile(
        string source,
        string destination,
        CancellationToken cancellationToken
    ) => MoveCachePath(() => _fileSystem.File.Move(source, destination), cancellationToken);

    private static void MoveCachePath(Action move, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= CacheIoRetryAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                move();
                return;
            }
            catch (Exception exception) when (IsTransientCacheIoFailure(exception))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (attempt == CacheIoRetryAttempts)
                {
                    throw;
                }
            }

            WaitForCacheIoRetry(attempt, cancellationToken);
        }
    }

    private static void WaitForCacheIoRetry(int failedAttempt, CancellationToken cancellationToken)
    {
        var delayMilliseconds = CacheIoRetryDelayMilliseconds * (1 << (failedAttempt - 1));
        if (cancellationToken.WaitHandle.WaitOne(delayMilliseconds))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    internal static bool IsTransientCacheIoFailure(Exception exception) =>
        exception is UnauthorizedAccessException
        || exception is IOException ioException
            && (
                CacheEntryLease.IsSharingViolation(ioException)
                || (ioException.HResult & 0xffff) == 5
            );

    private ManifestOperationResult<bool> CopyVerifiedEntry(
        PackContentCacheVerification entry,
        string restoreStage,
        CancellationToken cancellationToken
    )
    {
        var sourceContent = _fileSystem.Path.Combine(entry.EntryPath, ContentDirectoryName);
        foreach (var file in entry.Manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourcePath = PackContentCacheVerifier.ResolveChild(
                _fileSystem,
                sourceContent,
                file.Path
            );
            var stagedPath = PackContentCacheVerifier.ResolveChild(
                _fileSystem,
                restoreStage,
                file.Path
            );
            if (sourcePath is null || stagedPath is null)
            {
                return ManifestOperationResult<bool>.Success(false);
            }

            var stagedParent = _fileSystem.Path.GetDirectoryName(stagedPath)!;
            var directorySecurityError = EnsurePrivateCachePath(
                () =>
                    UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
                        _fileSystem,
                        restoreStage,
                        stagedParent
                    ),
                cancellationToken
            );
            if (directorySecurityError is not null)
            {
                return ManifestOperationResult<bool>.Failure(directorySecurityError);
            }

            var validatedTarget = CachePathGuard.ValidateEntry(
                _fileSystem,
                restoreStage,
                stagedPath,
                rejectRootAliases: true
            );
            if (validatedTarget.Value is not { } safeStagedPath)
            {
                return ManifestOperationResult<bool>.Failure(
                    validatedTarget.Error
                        ?? "The cache restore destination contains an unsafe path."
                );
            }

            var copied = CopyVerifiedFile(sourcePath, safeStagedPath, file, cancellationToken);
            if (!copied.IsSuccess)
            {
                return ManifestOperationResult<bool>.Success(false);
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<List<PackContentIntegrityFile>> BuildManifest(
        string sourceDirectory,
        string destinationDirectory,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var sourceAttributes = _fileSystem.File.GetAttributes(sourceDirectory);
            if (
                sourceAttributes.HasFlag(FileAttributes.ReparsePoint)
                || !sourceAttributes.HasFlag(FileAttributes.Directory)
            )
            {
                return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                    "The cache source must be a regular directory without links."
                );
            }

            var files = new List<PackContentIntegrityFile>();
            var pending = new Stack<string>([sourceDirectory]);
            long total = 0;
            long entryCount = 0;
            while (pending.TryPop(out var directory))
            {
                var processed = ProcessSourceDirectory(
                    sourceDirectory,
                    destinationDirectory,
                    directory,
                    files,
                    pending,
                    limits,
                    cancellationToken,
                    ref total,
                    ref entryCount
                );
                if (!processed.IsSuccess)
                {
                    return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                        processed.Error!,
                        processed.ErrorKind
                    );
                }
            }

            if (files.Count == 0)
            {
                return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                    "The cache source contains no regular files."
                );
            }

            files.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
            return ManifestOperationResult<List<PackContentIntegrityFile>>.Success(files);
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
            return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                $"Unable to inspect the cache source: {exception.Message}"
            );
        }
    }

    private ManifestOperationResult<bool> ProcessSourceDirectory(
        string sourceDirectory,
        string destinationDirectory,
        string directory,
        List<PackContentIntegrityFile> files,
        Stack<string> pending,
        ResourceLimits limits,
        CancellationToken cancellationToken,
        ref long total,
        ref long entryCount
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directoryAttributes = _fileSystem.File.GetAttributes(directory);
        if (
            directoryAttributes.HasFlag(FileAttributes.ReparsePoint)
            || !directoryAttributes.HasFlag(FileAttributes.Directory)
        )
        {
            return ManifestOperationResult<bool>.Failure(
                "The cache source contains a link or reparse point."
            );
        }

        foreach (
            var child in _fileSystem.Directory.EnumerateFileSystemEntries(
                directory,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            entryCount++;
            if (entryCount > limits.FilesPerGraph)
            {
                return ManifestOperationResult<bool>.Failure(
                    "The cache source exceeds the filesystem entry limit.",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            var attributes = _fileSystem.File.GetAttributes(child);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return ManifestOperationResult<bool>.Failure(
                    "The cache source contains a link or reparse point."
                );
            }

            if (attributes.HasFlag(FileAttributes.Directory))
            {
                pending.Push(child);
                continue;
            }

            if (attributes.HasFlag(FileAttributes.Device))
            {
                return ManifestOperationResult<bool>.Failure(
                    "The cache source contains a non-regular file."
                );
            }

            if (files.Count >= limits.FilesPerPack)
            {
                return ManifestOperationResult<bool>.Failure(
                    "The cache source exceeds the file count limit.",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            var added = AddManifestFile(
                sourceDirectory,
                destinationDirectory,
                child,
                total,
                limits,
                cancellationToken
            );
            if (added.Value is not { } value)
            {
                return ManifestOperationResult<bool>.Failure(added.Error!, added.ErrorKind);
            }

            total = value.TotalBytes;
            files.Add(value.File);
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<AddedManifestFile> AddManifestFile(
        string sourceDirectory,
        string destinationDirectory,
        string sourcePath,
        long priorBytes,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        var relative = _fileSystem
            .Path.GetRelativePath(sourceDirectory, sourcePath)
            .Replace('\\', '/');
        var normalized = NormalizeRelativePath(relative);
        if (normalized is null || !string.Equals(normalized, relative, StringComparison.Ordinal))
        {
            return ManifestOperationResult<AddedManifestFile>.Failure(
                "The cache source contains an unsafe path."
            );
        }

        var target = PackContentCacheVerifier.ResolveChild(
            _fileSystem,
            destinationDirectory,
            normalized
        );
        if (target is null)
        {
            return ManifestOperationResult<AddedManifestFile>.Failure(
                "The cache source contains an unsafe path."
            );
        }

        _fileSystem.Directory.CreateDirectory(_fileSystem.Path.GetDirectoryName(target)!);
        var copied = CopySourceFile(
            sourcePath,
            target,
            limits.PackSnapshotBytes - priorBytes,
            cancellationToken
        );
        if (copied.Value is not { } value)
        {
            return ManifestOperationResult<AddedManifestFile>.Failure(
                copied.Error!,
                copied.ErrorKind
            );
        }

        return ManifestOperationResult<AddedManifestFile>.Success(
            new(
                new PackContentIntegrityFile
                {
                    Path = normalized,
                    SizeBytes = value.SizeBytes,
                    Sha256 = value.Sha256,
                },
                priorBytes + value.SizeBytes
            )
        );
    }

    private ManifestOperationResult<CopiedFile> CopySourceFile(
        string source,
        string destination,
        long maximumBytes,
        CancellationToken cancellationToken
    )
    {
        if (maximumBytes < 0)
        {
            return ManifestOperationResult<CopiedFile>.Failure(
                "The cache source exceeds the byte limit.",
                ManifestOperationErrorKind.ResourceLimitExceeded
            );
        }

        using var input = _fileSystem.File.Open(
            source,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read
        );
        using var output = UserSettingsPathSecurity.CreatePrivateFile(_fileSystem, destination);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81_920];
        long total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = input.Read(buffer);
            if (read == 0)
            {
                break;
            }

            if (read > maximumBytes - total)
            {
                return ManifestOperationResult<CopiedFile>.Failure(
                    "The cache source exceeds the byte limit.",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            output.Write(buffer, 0, read);
            hash.AppendData(buffer, 0, read);
            total += read;
        }

        return ManifestOperationResult<CopiedFile>.Success(
            new(total, Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant())
        );
    }

    private ManifestOperationResult<Stream> OpenVerifiedCacheFile(string source, long expectedSize)
    {
        try
        {
            var attributes = _fileSystem.File.GetAttributes(source);
            if (
                attributes.HasFlag(FileAttributes.ReparsePoint)
                || attributes.HasFlag(FileAttributes.Directory)
                || attributes.HasFlag(FileAttributes.Device)
            )
            {
                return ManifestOperationResult<Stream>.Failure(
                    "The pack-content cache contains a link or non-regular file."
                );
            }

            var input = _fileSystem.File.Open(
                source,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read
            );
            if (input.Length == expectedSize)
            {
                return ManifestOperationResult<Stream>.Success(input);
            }

            input.Dispose();
            return ManifestOperationResult<Stream>.Failure(
                "The pack-content cache file size is invalid."
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<Stream>.Failure(
                "The pack-content cache file is unreadable."
            );
        }
    }

    private ManifestOperationResult<bool> CopyVerifiedFile(
        string source,
        string destination,
        PackContentIntegrityFile file,
        CancellationToken cancellationToken
    )
    {
        var opened = OpenVerifiedCacheFile(source, file.SizeBytes);
        if (opened.Value is not { } input)
        {
            return ManifestOperationResult<bool>.Failure(opened.Error!);
        }

        using (input)
        using (var output = UserSettingsPathSecurity.CreatePrivateFile(_fileSystem, destination))
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var buffer = new byte[81_920];
            long total = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read;
                try
                {
                    read = input.Read(buffer);
                }
                catch (IOException)
                {
                    return ManifestOperationResult<bool>.Failure(
                        "The pack-content cache file became unreadable during restore."
                    );
                }

                if (read == 0)
                {
                    break;
                }

                if (read > file.SizeBytes - total)
                {
                    return ManifestOperationResult<bool>.Failure(
                        "The pack-content cache file changed size during restore."
                    );
                }

                output.Write(buffer, 0, read);
                hash.AppendData(buffer, 0, read);
                total += read;
            }

            if (total != file.SizeBytes)
            {
                return ManifestOperationResult<bool>.Failure(
                    "The pack-content cache file changed size during restore."
                );
            }

            var actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            return string.Equals(actualHash, file.Sha256, StringComparison.Ordinal)
                ? ManifestOperationResult<bool>.Success(true)
                : ManifestOperationResult<bool>.Failure(
                    "The pack-content cache file hash is invalid."
                );
        }
    }

    private static PackContentCacheMetadata CreateMetadata(PackContentCacheIdentity identity) =>
        new()
        {
            Version = PackContentCacheMetadata.CurrentVersion,
            Provider = identity.Provider,
            NormalizedIdentity = identity.NormalizedIdentity,
            ImmutableRevision = identity.ImmutableRevision,
            SelectedPackRoot = identity.SelectedPackRoot,
            PackManifestIdentity = identity.PackManifestIdentity,
            OciManifestDigest = identity.OciManifestDigest,
            OciMetadataDigest = identity.OciMetadataDigest,
            OciContentLayerDigest = identity.OciContentLayerDigest,
            IntegrityManifestPath = IntegrityFileName,
        };

    private ManifestOperationResult<bool> WriteMetadata(
        string path,
        PackContentCacheMetadata value,
        long maximumBytes
    ) =>
        WriteJson(
            path,
            JsonSerializer.SerializeToUtf8Bytes(
                value,
                LunapackJsonContext.Default.PackContentCacheMetadata
            ),
            maximumBytes
        );

    private ManifestOperationResult<bool> WriteIntegrity(
        string path,
        PackContentIntegrityManifest value,
        long maximumBytes
    ) =>
        WriteJson(
            path,
            JsonSerializer.SerializeToUtf8Bytes(
                value,
                LunapackJsonContext.Default.PackContentIntegrityManifest
            ),
            maximumBytes
        );

    private ManifestOperationResult<bool> WriteJson(string path, byte[] bytes, long maximumBytes)
    {
        if (bytes.LongLength > maximumBytes)
        {
            return ManifestOperationResult<bool>.Failure(
                "The pack-content cache metadata exceeds its byte limit.",
                ManifestOperationErrorKind.ResourceLimitExceeded
            );
        }

        using var stream = UserSettingsPathSecurity.CreatePrivateFile(_fileSystem, path);
        stream.Write(bytes);
        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<bool> MoveToQuarantine(
        string entryPath,
        string quarantinePath,
        CancellationToken cancellationToken
    )
    {
        var attributes = _fileSystem.File.GetAttributes(entryPath);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return ManifestOperationResult<bool>.Failure(
                "The corrupt pack-content cache entry is a link or reparse point and cannot be replaced."
            );
        }

        if (attributes.HasFlag(FileAttributes.Directory))
        {
            MoveCacheDirectory(entryPath, quarantinePath, cancellationToken);
            return ManifestOperationResult<bool>.Success(true);
        }

        if (attributes.HasFlag(FileAttributes.Device))
        {
            return ManifestOperationResult<bool>.Failure(
                "The corrupt pack-content cache entry is not a regular file or directory."
            );
        }

        MoveCacheFile(entryPath, quarantinePath, cancellationToken);
        return ManifestOperationResult<bool>.Success(true);
    }

    private void TryRemoveOwnedEntry(CacheLocation location, string path)
    {
        try
        {
            if (!_fileSystem.File.Exists(path) && !_fileSystem.Directory.Exists(path))
            {
                return;
            }

            new CacheEntryRemover(_fileSystem, new OperationSnapshotSecurity()).Remove(
                location,
                path
            );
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
            // The stage is owned and recognizable; leave it for cache cleanup if safe removal fails.
        }
    }

    private void EnsurePrivateDirectory(string path, CancellationToken cancellationToken)
    {
        var error = EnsurePrivateCachePath(
            () =>
                UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
                    _fileSystem,
                    _settingsDirectory,
                    path
                ),
            cancellationToken
        );
        if (error is not null)
        {
            throw new IOException(error);
        }
    }

    private bool EntryExists(string path) =>
        _fileSystem.File.Exists(path) || _fileSystem.Directory.Exists(path);

    private static string? ValidateIdentity(PackContentCacheIdentity identity)
    {
        if (
            !Enum.IsDefined(identity.Provider)
            || string.IsNullOrWhiteSpace(identity.NormalizedIdentity)
            || string.IsNullOrWhiteSpace(identity.ImmutableRevision)
            || string.IsNullOrWhiteSpace(identity.SelectedPackRoot)
        )
        {
            return "The pack-content cache identity is invalid.";
        }

        return null;
    }

    internal static string? NormalizeRelativePath(string? path)
    {
        if (
            string.IsNullOrEmpty(path)
            || path.Contains('\\', StringComparison.Ordinal)
            || path[0] == '/'
            || ProjectPath.ContainsUnsafePathCharacters(path)
        )
        {
            return null;
        }

        var segments = path.Split('/');
        if (
            segments.Any(segment =>
                segment.Length == 0
                || segment is "." or ".."
                || segment.Contains(':', StringComparison.Ordinal)
                || segment.EndsWith(' ')
                || segment.EndsWith('.')
            )
        )
        {
            return null;
        }

        return string.Join('/', segments);
    }

    internal static bool IsCommit(string? value) =>
        value is not null
        && value.Length is 40 or 64
        && PackContentCacheMetadataParser.IsLowerHex(value);

    internal static bool IsEntryName(string value) =>
        value.Length == 64 && PackContentCacheMetadataParser.IsLowerHex(value);

    internal static bool IsStageName(string value) =>
        value.StartsWith(StagePrefix, StringComparison.Ordinal)
        && value.Length == StagePrefix.Length + 32
        && PackContentCacheMetadataParser.IsLowerHex(value.AsSpan(StagePrefix.Length));

    internal static bool IsQuarantineName(string value) =>
        value.StartsWith(QuarantinePrefix, StringComparison.Ordinal)
        && value.Length == QuarantinePrefix.Length + 32
        && PackContentCacheMetadataParser.IsLowerHex(value.AsSpan(QuarantinePrefix.Length));

    internal static string GetEntryName(PackContentCacheIdentity identity) =>
        Convert
            .ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(
                        string.Join(
                            '\u001f',
                            PackContentCacheMetadata.CurrentVersion,
                            identity.Provider,
                            identity.NormalizedIdentity,
                            identity.ImmutableRevision,
                            identity.SelectedPackRoot,
                            identity.PackManifestIdentity ?? string.Empty,
                            identity.OciManifestDigest ?? string.Empty,
                            identity.OciMetadataDigest ?? string.Empty,
                            identity.OciContentLayerDigest ?? string.Empty
                        )
                    )
                )
            )
            .ToLowerInvariant();

    private sealed record AddedManifestFile(PackContentIntegrityFile File, long TotalBytes);

    private sealed record CopiedFile(long SizeBytes, string Sha256);
}
