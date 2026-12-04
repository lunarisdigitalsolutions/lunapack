namespace Lunapack.Cli.Cache.PackContent;

internal sealed record PackContentCacheIdentity(
    PackContentCacheProvider Provider,
    string NormalizedIdentity,
    string ImmutableRevision,
    string SelectedPackRoot,
    string? PackManifestIdentity = null,
    string? OciManifestDigest = null,
    string? OciMetadataDigest = null,
    string? OciContentLayerDigest = null
);
