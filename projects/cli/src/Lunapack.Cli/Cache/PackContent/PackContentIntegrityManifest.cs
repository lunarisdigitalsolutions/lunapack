using System.Text.Json.Serialization;

namespace Lunapack.Cli.Cache.PackContent;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PackContentIntegrityManifest
{
    public required int Version { get; init; } = PackContentCacheMetadata.CurrentVersion;
    public required List<PackContentIntegrityFile> Files { get; init; }
}
