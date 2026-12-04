using System.IO.Abstractions;
using System.Text.Json;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;

namespace Lunapack.Cli.Cache.PackContent;

internal static class PackContentCacheMetadataParser
{
    public static ManifestOperationResult<(
        PackContentCacheMetadata Metadata,
        PackContentIntegrityManifest Manifest
    )> Parse(
        IFileSystem fileSystem,
        string entryPath,
        ResourceLimits limits,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPath);
        ArgumentNullException.ThrowIfNull(limits);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var layout = ValidateTopLevelLayout(fileSystem, entryPath, cancellationToken);
            if (!layout.IsSuccess)
            {
                return Failure(layout.Error!, layout.ErrorKind);
            }

            var metadataPath = fileSystem.Path.Combine(
                entryPath,
                PackContentCache.MetadataFileName
            );
            var metadataResult = ReadMetadata(
                fileSystem,
                metadataPath,
                limits.LockFileBytes,
                cancellationToken
            );
            if (metadataResult.Value is not { } metadata)
            {
                return Failure(
                    metadataResult.Error ?? "The pack-content cache metadata is invalid.",
                    metadataResult.ErrorKind
                );
            }

            var manifestPath = fileSystem.Path.Combine(
                entryPath,
                PackContentCache.IntegrityFileName
            );
            var manifestResult = ReadIntegrity(
                fileSystem,
                manifestPath,
                limits.LockFileBytes,
                cancellationToken
            );
            if (manifestResult.Value is not { } manifest)
            {
                return Failure(
                    manifestResult.Error ?? "The pack-content cache integrity manifest is invalid.",
                    manifestResult.ErrorKind
                );
            }

            var issue = ValidateMetadata(fileSystem, entryPath, metadata, limits);
            if (issue is null)
            {
                issue = ValidateManifest(fileSystem, manifest, limits, cancellationToken);
            }

            return issue is null
                ? ManifestOperationResult<(
                    PackContentCacheMetadata,
                    PackContentIntegrityManifest
                )>.Success((metadata, manifest))
                : Failure(issue);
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
                        or NotSupportedException
                        or ArgumentException
                        or OverflowException
            )
        {
            return Failure("The pack-content cache entry metadata is malformed or unreadable.");
        }
    }

    private static ManifestOperationResult<PackContentCacheMetadata> ReadMetadata(
        IFileSystem fileSystem,
        string path,
        long maximumBytes,
        CancellationToken cancellationToken
    )
    {
        var read = ReadBytes(fileSystem, path, maximumBytes, cancellationToken);
        if (read.Value is not { } bytes)
        {
            return ManifestOperationResult<PackContentCacheMetadata>.Failure(
                read.Error ?? "Unable to read pack-content cache metadata.",
                read.ErrorKind
            );
        }

        ValidateNoDuplicateProperties(bytes);
        var metadata = JsonSerializer.Deserialize(
            bytes,
            LunapackJsonContext.Default.PackContentCacheMetadata
        );
        return metadata is null
            ? ManifestOperationResult<PackContentCacheMetadata>.Failure(
                "The pack-content cache metadata is null."
            )
            : ManifestOperationResult<PackContentCacheMetadata>.Success(metadata);
    }

    private static ManifestOperationResult<PackContentIntegrityManifest> ReadIntegrity(
        IFileSystem fileSystem,
        string path,
        long maximumBytes,
        CancellationToken cancellationToken
    )
    {
        var read = ReadBytes(fileSystem, path, maximumBytes, cancellationToken);
        if (read.Value is not { } bytes)
        {
            return ManifestOperationResult<PackContentIntegrityManifest>.Failure(
                read.Error ?? "Unable to read the pack-content integrity manifest.",
                read.ErrorKind
            );
        }

        ValidateNoDuplicateProperties(bytes);
        var manifest = JsonSerializer.Deserialize(
            bytes,
            LunapackJsonContext.Default.PackContentIntegrityManifest
        );
        return manifest is null
            ? ManifestOperationResult<PackContentIntegrityManifest>.Failure(
                "The pack-content integrity manifest is null."
            )
            : ManifestOperationResult<PackContentIntegrityManifest>.Success(manifest);
    }

    private static ManifestOperationResult<byte[]> ReadBytes(
        IFileSystem fileSystem,
        string path,
        long maximumBytes,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        using var input = fileSystem.File.Open(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read
        );
        if (input.Length > maximumBytes)
        {
            return ManifestOperationResult<byte[]>.Failure(
                $"The pack-content cache metadata exceeds its {maximumBytes} byte limit.",
                ManifestOperationErrorKind.ResourceLimitExceeded
            );
        }

        using var buffer = new MemoryStream();
        var readBuffer = new byte[81_920];
        long total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = input.Read(readBuffer);
            if (read == 0)
            {
                break;
            }

            if (read > maximumBytes - total)
            {
                return ManifestOperationResult<byte[]>.Failure(
                    $"The pack-content cache metadata exceeds its {maximumBytes} byte limit.",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            buffer.Write(readBuffer, 0, read);
            total += read;
        }

        return ManifestOperationResult<byte[]>.Success(buffer.ToArray());
    }

    private static ManifestOperationResult<bool> ValidateTopLevelLayout(
        IFileSystem fileSystem,
        string entryPath,
        CancellationToken cancellationToken
    )
    {
        var rootAttributes = fileSystem.File.GetAttributes(entryPath);
        if (
            rootAttributes.HasFlag(FileAttributes.ReparsePoint)
            || !rootAttributes.HasFlag(FileAttributes.Directory)
        )
        {
            return ManifestOperationResult<bool>.Failure(
                "The pack-content cache entry must be a regular directory."
            );
        }

        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (
            var child in fileSystem.Directory.EnumerateFileSystemEntries(
                entryPath,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (found.Count == 3)
            {
                return ManifestOperationResult<bool>.Failure(
                    "The pack-content cache entry has an unexpected top-level item."
                );
            }

            var name = fileSystem.Path.GetFileName(child);
            var attributes = fileSystem.File.GetAttributes(child);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return ManifestOperationResult<bool>.Failure(
                    "The pack-content cache entry contains a link or reparse point."
                );
            }

            var valid = name switch
            {
                PackContentCache.MetadataFileName or PackContentCache.IntegrityFileName =>
                    IsRegularFile(attributes),
                PackContentCache.ContentDirectoryName => attributes.HasFlag(
                    FileAttributes.Directory
                ),
                _ => false,
            };
            if (!valid || !found.Add(name))
            {
                return ManifestOperationResult<bool>.Failure(
                    "The pack-content cache entry has an invalid top-level layout."
                );
            }
        }

        return found.Count == 3
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                "The pack-content cache entry is missing an owned top-level item."
            );
    }

    private static string? ValidateMetadata(
        IFileSystem fileSystem,
        string entryPath,
        PackContentCacheMetadata metadata,
        ResourceLimits limits
    )
    {
        if (
            metadata.Version != PackContentCacheMetadata.CurrentVersion
            || string.IsNullOrWhiteSpace(metadata.NormalizedIdentity)
            || string.IsNullOrWhiteSpace(metadata.ImmutableRevision)
            || string.IsNullOrWhiteSpace(metadata.SelectedPackRoot)
            || string.IsNullOrWhiteSpace(metadata.IntegrityManifestPath)
            || !Enum.IsDefined(metadata.Provider)
            || ProjectPath.ContainsUnsafePathCharacters(metadata.NormalizedIdentity)
            || ContainsUriCredentials(metadata.NormalizedIdentity)
            || !HasValidProviderIdentity(metadata.Provider, metadata.NormalizedIdentity)
            || ProjectPath.ContainsUnsafePathCharacters(metadata.ImmutableRevision)
            || !string.Equals(
                metadata.IntegrityManifestPath,
                PackContentCache.IntegrityFileName,
                StringComparison.Ordinal
            )
        )
        {
            return "The pack-content cache metadata has unsupported or invalid fields.";
        }

        var relative = ProjectPath.NormalizeProjectRelativePath(
            fileSystem,
            entryPath,
            metadata.SelectedPackRoot
        );
        if (
            !relative.IsSuccess
            || !string.Equals(metadata.SelectedPackRoot, relative.Value, StringComparison.Ordinal)
            || metadata.NormalizedIdentity.Length > limits.LockFileBytes
            || metadata.ImmutableRevision.Length > limits.LockFileBytes
            || metadata.SelectedPackRoot.Length > limits.LockFileBytes
            || metadata.PackManifestIdentity?.Length > limits.LockFileBytes
            || metadata.OciManifestDigest?.Length > limits.LockFileBytes
            || metadata.OciMetadataDigest?.Length > limits.LockFileBytes
            || metadata.OciContentLayerDigest?.Length > limits.LockFileBytes
        )
        {
            return "The pack-content cache metadata contains an unsafe path or oversized identity.";
        }

        return metadata.Provider switch
        {
            PackContentCacheProvider.Git
                when PackContentCache.IsCommit(metadata.ImmutableRevision)
                    && IsLowerHex(metadata.PackManifestIdentity, 64)
                    && metadata.OciManifestDigest is null
                    && metadata.OciMetadataDigest is null
                    && metadata.OciContentLayerDigest is null => null,
            PackContentCacheProvider.Oci
                when IsDigest(metadata.OciManifestDigest)
                    && IsDigest(metadata.OciMetadataDigest)
                    && IsDigest(metadata.OciContentLayerDigest)
                    && string.Equals(
                        metadata.ImmutableRevision,
                        metadata.OciManifestDigest,
                        StringComparison.Ordinal
                    )
                    && metadata.PackManifestIdentity is null => null,
            _ => "The pack-content cache metadata has invalid provider descriptors.",
        };
    }

    private static string? ValidateManifest(
        IFileSystem fileSystem,
        PackContentIntegrityManifest manifest,
        ResourceLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (
            manifest.Version != PackContentCacheMetadata.CurrentVersion
            || manifest.Files is null
            || manifest.Files.Count == 0
            || manifest.Files.Count > limits.FilesPerPack
        )
        {
            return "The pack-content integrity manifest is invalid or exceeds file limits.";
        }

        var paths = new HashSet<string>(ProjectPath.ProjectRelativePathComparer(fileSystem));
        long total = 0;
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (
                file is null
                || string.IsNullOrEmpty(file.Path)
                || string.IsNullOrEmpty(file.Sha256)
                || !paths.Add(file.Path)
                || file.SizeBytes < 0
                || file.SizeBytes > limits.PackSnapshotBytes
                || !IsLowerHex(file.Sha256, 64)
            )
            {
                return "The pack-content integrity manifest contains an invalid file record.";
            }

            var normalized = PackContentCache.NormalizeRelativePath(file.Path);
            if (
                normalized is null
                || !string.Equals(normalized, file.Path, StringComparison.Ordinal)
            )
            {
                return "The pack-content integrity manifest contains an unsafe path.";
            }

            if (file.SizeBytes > limits.PackSnapshotBytes - total)
            {
                return "The pack-content integrity manifest exceeds the total byte limit.";
            }

            total += file.SizeBytes;
        }

        return null;
    }

    private static void ValidateNoDuplicateProperties(byte[] contents)
    {
        using var document = JsonDocument.Parse(contents);
        ValidateNoDuplicateProperties(document.RootElement);
    }

    private static void ValidateNoDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                ValidateNoDuplicateProperties(child);
            }

            return;
        }

        if (element.ValueKind is not JsonValueKind.Object)
        {
            return;
        }

        var properties = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!properties.Add(property.Name))
            {
                throw new JsonException(
                    $"The pack-content cache metadata contains duplicate property '{property.Name}'."
                );
            }

            ValidateNoDuplicateProperties(property.Value);
        }
    }

    private static bool HasValidProviderIdentity(
        PackContentCacheProvider provider,
        string identity
    ) =>
        provider switch
        {
            PackContentCacheProvider.Git => identity.StartsWith("git:", StringComparison.Ordinal)
                && identity.Length > "git:".Length,
            PackContentCacheProvider.Oci => Uri.TryCreate(identity, UriKind.Absolute, out var uri)
                && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(uri.Host)
                && string.IsNullOrEmpty(uri.UserInfo),
            _ => false,
        };

    private static bool ContainsUriCredentials(string identity)
    {
        var uriCandidate = identity.StartsWith("git:", StringComparison.Ordinal)
            ? identity["git:".Length..]
            : identity;
        if (
            Uri.TryCreate(uriCandidate, UriKind.Absolute, out var uri)
            && !string.IsNullOrEmpty(uri.UserInfo)
        )
        {
            return true;
        }

        var schemeSeparator = identity.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator < 0)
        {
            return false;
        }

        var authorityStart = schemeSeparator + 3;
        var authorityEnd = identity.IndexOfAny(['/', '?', '#'], authorityStart);
        if (authorityEnd < 0)
        {
            authorityEnd = identity.Length;
        }

        return identity.AsSpan(authorityStart, authorityEnd - authorityStart).Contains('@');
    }

    internal static bool IsDigest(string? value) =>
        value is not null
        && value.StartsWith("sha256:", StringComparison.Ordinal)
        && IsLowerHex(value.AsSpan("sha256:".Length), 64);

    internal static bool IsLowerHex(string? value, int expectedLength = -1) =>
        value is not null && IsLowerHex(value.AsSpan(), expectedLength);

    internal static bool IsLowerHex(ReadOnlySpan<char> value, int expectedLength = -1)
    {
        if (value.IsEmpty || (expectedLength >= 0 && value.Length != expectedLength))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiDigit(character) && character is < 'a' or > 'f')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsRegularFile(FileAttributes attributes) =>
        !attributes.HasFlag(FileAttributes.Directory)
        && !attributes.HasFlag(FileAttributes.ReparsePoint)
        && !attributes.HasFlag(FileAttributes.Device);

    private static ManifestOperationResult<(
        PackContentCacheMetadata Metadata,
        PackContentIntegrityManifest Manifest
    )> Failure(
        string error,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General
    ) =>
        ManifestOperationResult<(PackContentCacheMetadata, PackContentIntegrityManifest)>.Failure(
            error,
            errorKind
        );
}
