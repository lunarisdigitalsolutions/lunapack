namespace Lunapack.Cli.Cache.PackContent;

internal sealed record PackContentIntegrityManifest
{
    public int Version { get; init; } = PackContentCacheMetadata.CurrentVersion;
    public required List<PackContentIntegrityFile> Files { get; init; }
}
