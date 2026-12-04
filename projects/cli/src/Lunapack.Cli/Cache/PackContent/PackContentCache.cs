using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Cache.PackContent;

internal sealed class PackContentCache
{
    internal const string MetadataFileName = "metadata.json";
    internal const string IntegrityFileName = "integrity.json";
    internal const string ContentDirectoryName = "content";
    private const string StagePrefix = ".stage-";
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
            provider is PackContentCacheProvider.Git
                ? CacheLocationKind.GitPackContent
                : CacheLocationKind.OciPackContent,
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
            provider is PackContentCacheProvider.Git ? "git" : "oci"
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
        var limits = resourceLimits ?? ResourceLimits.Default;
        var entryPath = GetEntryPath(identity);
        var location = GetLocation(identity.Provider);
        using var lease = CacheEntryLease.Acquire(
            _fileSystem,
            location,
            entryPath,
            cancellationToken
        );
        var stagePath = _fileSystem.Path.Combine(
            location.Root,
            StagePrefix + Guid.NewGuid().ToString("N")
        );
        try
        {
            EnsurePrivateDirectory(location.Root);
            EnsurePrivateDirectory(stagePath);
            var contentPath = _fileSystem.Path.Combine(stagePath, ContentDirectoryName);
            EnsurePrivateDirectory(contentPath);
            var files = BuildManifest(sourceDirectory, contentPath, limits, cancellationToken);
            if (!files.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(files.Error!, files.ErrorKind);
            }

            var metadata = CreateMetadata(identity);
            var integrity = new PackContentIntegrityManifest { Files = files.Value! };
            WriteMetadata(
                _fileSystem.Path.Combine(stagePath, MetadataFileName),
                metadata,
                limits.LockFileBytes
            );
            WriteIntegrity(
                _fileSystem.Path.Combine(stagePath, IntegrityFileName),
                integrity,
                limits.LockFileBytes
            );
            var parsed = PackContentCacheMetadataParser.Parse(_fileSystem, stagePath, limits);
            if (!parsed.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(parsed.Error!);
            }

            if (_fileSystem.Directory.Exists(entryPath))
            {
                var existing = VerifyEntry(identity, entryPath, limits);
                return existing.IsSuccess
                    ? ManifestOperationResult<bool>.Success(true)
                    : ManifestOperationResult<bool>.Failure(existing.Error!);
            }

            _fileSystem.Directory.Move(stagePath, entryPath);
            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to publish pack-content cache entry: {exception.Message}"
            );
        }
        finally
        {
            if (_fileSystem.Directory.Exists(stagePath))
            {
                _fileSystem.Directory.Delete(stagePath, recursive: true);
            }
        }
    }

    public ManifestOperationResult<string?> Restore(
        PackContentCacheIdentity identity,
        string destinationDirectory,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        var limits = resourceLimits ?? ResourceLimits.Default;
        var entryPath = GetEntryPath(identity);
        var location = GetLocation(identity.Provider);
        using var lease = CacheEntryLease.Acquire(
            _fileSystem,
            location,
            entryPath,
            cancellationToken
        );
        if (!_fileSystem.Directory.Exists(entryPath))
        {
            return ManifestOperationResult<string?>.Success(null);
        }

        var verified = VerifyEntry(identity, entryPath, limits);
        if (!verified.IsSuccess)
        {
            return ManifestOperationResult<string?>.Failure(verified.Error!);
        }

        try
        {
            _fileSystem.Directory.CreateDirectory(destinationDirectory);
            var destinationContent = _fileSystem.Path.Combine(
                destinationDirectory,
                ContentDirectoryName
            );
            _fileSystem.Directory.CreateDirectory(destinationContent);
            var sourceContent = _fileSystem.Path.Combine(entryPath, ContentDirectoryName);
            foreach (var file in verified.Manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var stagedPath = ResolveChild(destinationContent, file.Path);
                if (stagedPath is null)
                {
                    return ManifestOperationResult<string?>.Failure(
                        "The cache restore destination contains an unsafe path."
                    );
                }

                _fileSystem.Directory.CreateDirectory(
                    _fileSystem.Path.GetDirectoryName(stagedPath)!
                );
                CopyFile(
                    _fileSystem.Path.Combine([sourceContent, .. file.Path.Split('/')]),
                    stagedPath
                );
            }

            return ManifestOperationResult<string?>.Success(destinationContent);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<string?>.Failure(
                $"Unable to restore pack-content cache entry: {exception.Message}"
            );
        }
    }

    private VerifiedEntry VerifyEntry(
        PackContentCacheIdentity identity,
        string entryPath,
        ResourceLimits limits
    )
    {
        var validated = CachePathGuard.ValidateEntry(
            _fileSystem,
            GetRoot(identity.Provider),
            entryPath,
            rejectRootAliases: true
        );
        if (!validated.IsSuccess)
        {
            return VerifiedEntry.Failure(validated.Error!);
        }

        var parsed = PackContentCacheMetadataParser.Parse(_fileSystem, entryPath, limits);
        if (!parsed.IsSuccess)
        {
            return VerifiedEntry.Failure(parsed.Error!);
        }

        var (metadata, manifest) = parsed.Value;
        if (!Matches(metadata, identity))
        {
            return VerifiedEntry.Failure(
                "The pack-content cache identity does not match metadata."
            );
        }

        var contentPath = _fileSystem.Path.Combine(entryPath, ContentDirectoryName);
        var verifiedFiles = VerifyFiles(contentPath, manifest, limits);
        return verifiedFiles.IsSuccess
            ? VerifiedEntry.Success(manifest)
            : VerifiedEntry.Failure(verifiedFiles.Error!);
    }

    private VerifiedEntry VerifyFiles(
        string contentPath,
        PackContentIntegrityManifest manifest,
        ResourceLimits limits
    )
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        var pending = new Stack<string>([contentPath]);
        while (pending.TryPop(out var directory))
        {
            if (
                !_fileSystem.Directory.Exists(directory)
                || _fileSystem.File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)
            )
            {
                return VerifiedEntry.Failure(
                    "The pack-content cache contains an unsafe directory."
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
                var attributes = _fileSystem.File.GetAttributes(child);
                if (attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return VerifiedEntry.Failure("The pack-content cache contains a link.");
                }

                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    pending.Push(child);
                }
                else
                {
                    var relative = _fileSystem.Path.GetRelativePath(contentPath, child);
                    relative = relative.Replace('\\', '/');
                    seen.Add(relative);
                    var length = _fileSystem.FileInfo.New(child).Length;
                    total = checked(total + length);
                    if (total > limits.PackSnapshotBytes || seen.Count > limits.FilesPerPack)
                    {
                        return VerifiedEntry.Failure(
                            "The pack-content cache exceeds resource limits."
                        );
                    }
                }
            }
        }

        if (
            seen.Count != manifest.Files.Count
            || !seen.SetEquals(manifest.Files.Select(file => file.Path))
        )
        {
            return VerifiedEntry.Failure(
                "The pack-content cache file set does not match its manifest."
            );
        }

        var hashes = VerifyFileHashes(contentPath, manifest);
        return hashes.IsSuccess ? VerifiedEntry.Success(manifest) : hashes;
    }

    private VerifiedEntry VerifyFileHashes(
        string contentPath,
        PackContentIntegrityManifest manifest
    )
    {
        foreach (var file in manifest.Files)
        {
            var path = ResolveChild(contentPath, file.Path);
            if (path is null)
            {
                return VerifiedEntry.Failure("The pack-content cache contains an unsafe path.");
            }

            var info = _fileSystem.FileInfo.New(path);
            if (info.Length != file.SizeBytes)
            {
                return VerifiedEntry.Failure("The pack-content cache file size is invalid.");
            }

            using var stream = _fileSystem.File.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!string.Equals(hash, file.Sha256, StringComparison.Ordinal))
            {
                return VerifiedEntry.Failure("The pack-content cache file hash is invalid.");
            }
        }

        return VerifiedEntry.Success(manifest);
    }

    private ManifestOperationResult<List<PackContentIntegrityFile>> BuildManifest(
        string sourceDirectory,
        string destinationDirectory,
        ResourceLimits limits,
        CancellationToken cancellationToken
    ) => BuildManifestCore(sourceDirectory, destinationDirectory, limits, cancellationToken);

    private ManifestOperationResult<List<PackContentIntegrityFile>> BuildManifestCore(
        string sourceDirectory,
        string destinationDirectory,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        var files = new List<PackContentIntegrityFile>();
        long total = 0;
        var pending = new Stack<string>([sourceDirectory]);
        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_fileSystem.File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
            {
                return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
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
                var attributes = _fileSystem.File.GetAttributes(child);
                if (attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                        "The cache source contains a link or reparse point."
                    );
                }

                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    pending.Push(child);
                    continue;
                }

                var countError = ValidateFileCount(files.Count, limits);
                if (countError is not null)
                {
                    return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                        countError
                    );
                }

                var added = AddManifestFile(
                    sourceDirectory,
                    destinationDirectory,
                    child,
                    total,
                    limits
                );
                if (!added.IsSuccess)
                {
                    return ManifestOperationResult<List<PackContentIntegrityFile>>.Failure(
                        added.Error!,
                        added.ErrorKind
                    );
                }

                total = added.Value!.TotalBytes;
                files.Add(added.Value.File);
            }
        }

        files.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        return ManifestOperationResult<List<PackContentIntegrityFile>>.Success(files);
    }

    private ManifestOperationResult<AddedManifestFile> AddManifestFile(
        string sourceDirectory,
        string destinationDirectory,
        string sourcePath,
        long priorBytes,
        ResourceLimits limits
    )
    {
        var relative = _fileSystem
            .Path.GetRelativePath(sourceDirectory, sourcePath)
            .Replace('\\', '/');
        var normalized = NormalizeRelativePath(relative);
        if (normalized is null)
        {
            return ManifestOperationResult<AddedManifestFile>.Failure(
                "The cache source contains an unsafe path."
            );
        }

        var target = ResolveChild(destinationDirectory, normalized)!;
        _fileSystem.Directory.CreateDirectory(_fileSystem.Path.GetDirectoryName(target)!);
        CopyPrivate(sourcePath, target);
        var length = _fileSystem.FileInfo.New(target).Length;
        var total = checked(priorBytes + length);
        if (length > limits.PackSnapshotBytes || total > limits.PackSnapshotBytes)
        {
            return ManifestOperationResult<AddedManifestFile>.Failure(
                "The cache source exceeds the byte limits.",
                ManifestOperationErrorKind.ResourceLimitExceeded
            );
        }

        using var stream = _fileSystem.File.OpenRead(target);
        return ManifestOperationResult<AddedManifestFile>.Success(
            new(
                new()
                {
                    Path = normalized,
                    SizeBytes = length,
                    Sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(),
                },
                total
            )
        );
    }

    private static string? ValidateFileCount(int count, ResourceLimits limits) =>
        count >= limits.FilesPerPack ? "The cache source exceeds the file count limit." : null;

    private static PackContentCacheMetadata CreateMetadata(PackContentCacheIdentity identity) =>
        new()
        {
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

    private void WriteMetadata(string path, PackContentCacheMetadata value, long maximumBytes) =>
        WriteJson(
            path,
            JsonSerializer.SerializeToUtf8Bytes(
                value,
                LunapackJsonContext.Default.PackContentCacheMetadata
            ),
            maximumBytes
        );

    private void WriteIntegrity(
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

    private void WriteJson(string path, byte[] bytes, long maximumBytes)
    {
        if (bytes.LongLength > maximumBytes)
        {
            throw new IOException("The pack-content cache metadata exceeds its byte limit.");
        }

        using var stream = UserSettingsPathSecurity.CreatePrivateFile(_fileSystem, path);
        stream.Write(bytes);
    }

    private void CopyPrivate(string source, string destination)
    {
        using var input = _fileSystem.File.OpenRead(source);
        using var output = UserSettingsPathSecurity.CreatePrivateFile(_fileSystem, destination);
        input.CopyTo(output);
    }

    private void CopyFile(string source, string destination)
    {
        using var input = _fileSystem.File.OpenRead(source);
        using var output = _fileSystem.File.Open(
            destination,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None
        );
        input.CopyTo(output);
    }

    private void EnsurePrivateDirectory(string path)
    {
        var error = UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
            _fileSystem,
            path.StartsWith(CoordinationRoot, StringComparison.Ordinal)
                ? _settingsDirectory
                : _fileSystem.Path.GetPathRoot(path)!,
            path
        );
        if (error is not null)
        {
            throw new IOException(error);
        }
    }

    private string? ResolveChild(string root, string relativePath)
    {
        var normalized = NormalizeRelativePath(relativePath);
        if (
            normalized is null
            || !string.Equals(normalized, relativePath, StringComparison.Ordinal)
        )
        {
            return null;
        }

        var candidate = _fileSystem.Path.GetFullPath(
            _fileSystem.Path.Combine([root, .. normalized.Split('/')])
        );
        var fullRoot = _fileSystem.Path.GetFullPath(root);
        var relative = _fileSystem.Path.GetRelativePath(fullRoot, candidate);
        return
            _fileSystem.Path.IsPathRooted(relative)
            || string.Equals(relative, "..", StringComparison.Ordinal)
            || relative.StartsWith(
                ".." + _fileSystem.Path.DirectorySeparatorChar,
                StringComparison.Ordinal
            )
            ? null
            : candidate;
    }

    internal static string? NormalizeRelativePath(string path)
    {
        if (
            string.IsNullOrEmpty(path)
            || path.Contains('\\', StringComparison.Ordinal)
            || path.StartsWith('/')
            || ProjectPath.ContainsUnsafePathCharacters(path)
        )
        {
            return null;
        }

        var segments = path.Split('/');
        if (segments.Any(segment => segment.Length == 0 || segment is "." or ".."))
        {
            return null;
        }

        return string.Join('/', segments);
    }

    internal static bool IsCommit(string value) =>
        value.Length is 40 or 64 && PackContentCacheMetadataParser.IsLowerHex(value);

    internal static bool IsStageName(string value) =>
        value.StartsWith(StagePrefix, StringComparison.Ordinal)
        && value.Length == StagePrefix.Length + 32
        && PackContentCacheMetadataParser.IsLowerHex(value.AsSpan(StagePrefix.Length));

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

    private sealed record VerifiedEntry(
        PackContentIntegrityManifest Manifest,
        bool IsSuccess,
        string? Error
    )
    {
        public static VerifiedEntry Success(PackContentIntegrityManifest manifest) =>
            new(manifest, true, null);

        public static VerifiedEntry Failure(string error) => new(default!, false, error);
    }
}
