using System.Globalization;
using System.Text.Json;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Serialization;

namespace Lunapack.Cli.Sources.Oci;

/// <summary>
/// The tombstone stored in the repository of a renamed pack. It has its own immutable tag, so the
/// original release stays unchanged and CLI versions without rename support ignore it.
/// </summary>
internal static class OciPackRedirectArtifact
{
    internal const int MaximumMetadataBytes = 64 * 1024;

    private const int FormatVersion = 1;
    private const int MaximumTagLength = 128;
    private const string TagPrefix = "lunapack-redirect-";

    internal sealed record OciPackRedirectConfig
    {
        public required int FormatVersion { get; init; }

        public required string Id { get; init; }

        public required string ReplacedBy { get; init; }

        public required string Version { get; init; }
    }

    internal sealed record PreparedRedirect(
        byte[] ConfigContent,
        OciRegistryDescriptor ConfigDescriptor,
        byte[] LayerContent,
        OciRegistryDescriptor LayerDescriptor,
        byte[] ManifestContent,
        OciRegistryDescriptor ManifestDescriptor
    );

    public static ManifestOperationResult<string> CreateTag(string versionTag)
    {
        var tag = $"{TagPrefix}{versionTag}";
        return tag.Length <= MaximumTagLength
            ? ManifestOperationResult<string>.Success(tag)
            : ManifestOperationResult<string>.Failure(
                $"Version tag '{versionTag}' is too long for a pack redirect."
            );
    }

    /// <summary>Returns the version tag a redirect tag refers to, or null for other tags.</summary>
    public static string? ReadVersionTag(string tag) =>
        tag.StartsWith(TagPrefix, StringComparison.Ordinal) ? tag[TagPrefix.Length..] : null;

    public static PreparedRedirect Create(string packId, string replacedBy, string version)
    {
        var config = JsonSerializer.SerializeToUtf8Bytes(
            new OciPackRedirectConfig
            {
                FormatVersion = FormatVersion,
                Id = packId,
                ReplacedBy = replacedBy,
                Version = version,
            },
            LunapackJsonContext.Default.OciPackRedirectConfig
        );
        var configDescriptor = OciPackArtifact.CreateDescriptor(
            OciPackMediaTypes.RedirectConfig,
            config
        );
        var layer = "{}"u8.ToArray();
        var layerDescriptor = OciPackArtifact.CreateDescriptor(OciPackMediaTypes.Empty, layer);
        var manifest = JsonSerializer.SerializeToUtf8Bytes(
            new OciPackArtifact.OciPackImageManifest
            {
                SchemaVersion = 2,
                MediaType = OciPackMediaTypes.Manifest,
                ArtifactType = OciPackMediaTypes.RedirectArtifact,
                Config = OciPackArtifact.ToArtifactDescriptor(configDescriptor),
                Layers = [OciPackArtifact.ToArtifactDescriptor(layerDescriptor)],
                Annotations = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["io.lunapack.redirect.format-version"] = FormatVersion.ToString(
                        CultureInfo.InvariantCulture
                    ),
                    ["org.opencontainers.image.description"] =
                        $"LunaPack pack '{packId}@{version}' was renamed to '{replacedBy}@{version}'.",
                },
            },
            LunapackJsonContext.Default.OciPackImageManifest
        );
        return new PreparedRedirect(
            config,
            configDescriptor,
            layer,
            layerDescriptor,
            manifest,
            OciPackArtifact.CreateDescriptor(OciPackMediaTypes.Manifest, manifest)
        );
    }

    public static ManifestOperationResult<OciRegistryDescriptor> ReadManifest(
        OciRegistryManifest manifest
    )
    {
        if (
            manifest.Content.Length > MaximumMetadataBytes
            || !OciPackArtifact.MatchesDescriptor(manifest.Content, manifest.Descriptor)
        )
        {
            return Invalid<OciRegistryDescriptor>();
        }

        try
        {
            var image = JsonSerializer.Deserialize(
                manifest.Content,
                LunapackJsonContext.Default.OciPackImageManifest
            );
            if (
                image is not { SchemaVersion: 2, Config: { } config }
                || !string.Equals(
                    image.MediaType,
                    OciPackMediaTypes.Manifest,
                    StringComparison.Ordinal
                )
                || !string.Equals(
                    image.ArtifactType,
                    OciPackMediaTypes.RedirectArtifact,
                    StringComparison.Ordinal
                )
                || !string.Equals(
                    config.MediaType,
                    OciPackMediaTypes.RedirectConfig,
                    StringComparison.Ordinal
                )
                || !OciPackArtifact.IsValidDigest(config.Digest)
                || config.Size is <= 0 or > MaximumMetadataBytes
            )
            {
                return Invalid<OciRegistryDescriptor>();
            }

            return ManifestOperationResult<OciRegistryDescriptor>.Success(
                new OciRegistryDescriptor(config.MediaType, config.Digest, config.Size)
            );
        }
        catch (JsonException)
        {
            return Invalid<OciRegistryDescriptor>();
        }
    }

    /// <summary>Reads the ID of the pack that replaces the given release.</summary>
    public static ManifestOperationResult<string> ReadReplacement(
        byte[] content,
        OciRegistryDescriptor descriptor,
        string packId,
        string versionTag
    )
    {
        if (!OciPackArtifact.MatchesDescriptor(content, descriptor))
        {
            return Invalid<string>();
        }

        try
        {
            var config = JsonSerializer.Deserialize(
                content,
                LunapackJsonContext.Default.OciPackRedirectConfig
            );
            return
                config is { FormatVersion: FormatVersion, ReplacedBy: { } replacedBy }
                && string.Equals(config.Id, packId, StringComparison.Ordinal)
                && !string.Equals(replacedBy, packId, StringComparison.Ordinal)
                && config.Version is { } version
                && string.Equals(
                    OciRepositoryTagMapper.CreateTag(version).Value,
                    versionTag,
                    StringComparison.Ordinal
                )
                && SourceIdentityNormalizer.ValidateOciRepositoryComponent(replacedBy).IsSuccess
                ? ManifestOperationResult<string>.Success(replacedBy)
                : Invalid<string>();
        }
        catch (JsonException)
        {
            return Invalid<string>();
        }
    }

    private static ManifestOperationResult<T> Invalid<T>() =>
        ManifestOperationResult<T>.Failure("The pack redirect is invalid or not supported.");
}
