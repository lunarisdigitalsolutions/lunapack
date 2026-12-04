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
        PackContentCacheMetadata,
        PackContentIntegrityManifest
    )> Parse(IFileSystem fileSystem, string entryPath, ResourceLimits limits)
    {
        try
        {
            var metadataPath = fileSystem.Path.Combine(
                entryPath,
                PackContentCache.MetadataFileName
            );
            var manifestPath = fileSystem.Path.Combine(
                entryPath,
                PackContentCache.IntegrityFileName
            );
            var metadata = ReadMetadata(fileSystem, metadataPath, limits.LockFileBytes);
            var manifest = ReadIntegrity(fileSystem, manifestPath, limits.LockFileBytes);
            return Validate(entryPath, metadata, manifest, limits);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or NotSupportedException
            )
        {
            return ManifestOperationResult<(
                PackContentCacheMetadata,
                PackContentIntegrityManifest
            )>.Failure("The pack-content cache entry metadata is malformed or unreadable.");
        }
    }

    private static PackContentCacheMetadata ReadMetadata(
        IFileSystem fileSystem,
        string path,
        long maximumBytes
    )
    {
        var read = BoundedFileReader.ReadBytes(
            fileSystem,
            path,
            maximumBytes,
            "pack-content cache metadata"
        );
        if (read.Value is not { } bytes)
        {
            throw new IOException(read.Error);
        }

        return JsonSerializer.Deserialize(
                bytes,
                LunapackJsonContext.Default.PackContentCacheMetadata
            ) ?? throw new JsonException("Unable to parse pack-content cache metadata.");
    }

    private static PackContentIntegrityManifest ReadIntegrity(
        IFileSystem fileSystem,
        string path,
        long maximumBytes
    )
    {
        var read = BoundedFileReader.ReadBytes(
            fileSystem,
            path,
            maximumBytes,
            "pack-content integrity manifest"
        );
        if (read.Value is not { } bytes)
        {
            throw new IOException(read.Error);
        }

        return JsonSerializer.Deserialize(
                bytes,
                LunapackJsonContext.Default.PackContentIntegrityManifest
            ) ?? throw new JsonException("Unable to parse pack-content integrity manifest.");
    }

    private static ManifestOperationResult<(
        PackContentCacheMetadata,
        PackContentIntegrityManifest
    )> Validate(
        string entryPath,
        PackContentCacheMetadata metadata,
        PackContentIntegrityManifest manifest,
        ResourceLimits limits
    )
    {
        var issue = ValidateMetadata(metadata, limits);
        if (issue is null)
        {
            issue = ValidateManifest(entryPath, metadata, manifest, limits);
        }

        return issue is null
            ? ManifestOperationResult<(
                PackContentCacheMetadata,
                PackContentIntegrityManifest
            )>.Success((metadata, manifest))
            : ManifestOperationResult<(
                PackContentCacheMetadata,
                PackContentIntegrityManifest
            )>.Failure(issue);
    }

    private static string? ValidateMetadata(
        PackContentCacheMetadata metadata,
        ResourceLimits limits
    )
    {
        if (
            metadata.Version != PackContentCacheMetadata.CurrentVersion
            || metadata.NormalizedIdentity.Length == 0
            || metadata.ImmutableRevision.Length == 0
            || metadata.SelectedPackRoot.Length == 0
            || !Enum.IsDefined(metadata.Provider)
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
            new FileSystem(),
            Environment.CurrentDirectory,
            metadata.SelectedPackRoot
        );
        if (
            !relative.IsSuccess
            || !string.Equals(metadata.SelectedPackRoot, relative.Value, StringComparison.Ordinal)
            || metadata.NormalizedIdentity.Length > limits.LockFileBytes
            || metadata.ImmutableRevision.Length > limits.LockFileBytes
        )
        {
            return "The pack-content cache metadata contains an unsafe path or oversized identity.";
        }

        return metadata.Provider switch
        {
            PackContentCacheProvider.Git
                when PackContentCache.IsCommit(metadata.ImmutableRevision)
                    && !string.IsNullOrWhiteSpace(metadata.PackManifestIdentity)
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
        string entryPath,
        PackContentCacheMetadata metadata,
        PackContentIntegrityManifest manifest,
        ResourceLimits limits
    )
    {
        if (
            manifest.Version != PackContentCacheMetadata.CurrentVersion
            || manifest.Files is null
            || manifest.Files.Count == 0
            || manifest.Files.Count > limits.FilesPerPack
            || manifest.Files.Any(file => file is null)
        )
        {
            return "The pack-content integrity manifest is invalid or exceeds file limits.";
        }

        var paths = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var file in manifest.Files)
        {
            if (
                file.Path.Length == 0
                || !paths.Add(file.Path)
                || file.SizeBytes < 0
                || file.SizeBytes > limits.PackSnapshotBytes
                || !IsLowerHex(file.Sha256, 64)
            )
            {
                return "The pack-content integrity manifest contains an invalid file record.";
            }

            var relative = PackContentCache.NormalizeRelativePath(file.Path);
            if (
                relative is null
                || !string.Equals(relative, file.Path, StringComparison.Ordinal)
                || string.Equals(
                    relative,
                    PackContentCache.MetadataFileName,
                    StringComparison.Ordinal
                )
                || string.Equals(
                    relative,
                    PackContentCache.IntegrityFileName,
                    StringComparison.Ordinal
                )
            )
            {
                return "The pack-content integrity manifest contains an unsafe path.";
            }

            total = checked(total + file.SizeBytes);
            if (total > limits.PackSnapshotBytes)
            {
                return "The pack-content integrity manifest exceeds the total byte limit.";
            }
        }

        return null;
    }

    internal static bool IsDigest(string? value) =>
        value is not null
        && value.StartsWith("sha256:", StringComparison.Ordinal)
        && IsLowerHex(value.AsSpan("sha256:".Length), 64);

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
}
