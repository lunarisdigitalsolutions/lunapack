using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.Catalog;

internal sealed record LocalPackValidationResult(
    string ManifestPath,
    PackManifest? Manifest,
    IReadOnlyList<string> Issues,
    long ManifestByteCount = 0
)
{
    public string? ManifestSha256 { get; init; }

    /// <summary>The rename that led from the requested ID to this pack.</summary>
    public PackRename? Rename { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? DiscoveryReason { get; init; }

    public bool IsValid => Manifest is not null && Issues.Count == 0;
}
