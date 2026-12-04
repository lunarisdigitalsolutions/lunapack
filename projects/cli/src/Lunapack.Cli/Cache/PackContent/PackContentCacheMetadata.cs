namespace Lunapack.Cli.Cache.PackContent;

internal sealed record PackContentCacheMetadata
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public required PackContentCacheProvider Provider { get; init; }
    public required string NormalizedIdentity { get; init; }
    public required string ImmutableRevision { get; init; }
    public required string SelectedPackRoot { get; init; }
    public string? PackManifestIdentity { get; init; }
    public string? OciManifestDigest { get; init; }
    public string? OciMetadataDigest { get; init; }
    public string? OciContentLayerDigest { get; init; }
    public required string IntegrityManifestPath { get; init; }
}
