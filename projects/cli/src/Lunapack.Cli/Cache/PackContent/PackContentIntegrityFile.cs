using System.Text.Json.Serialization;

namespace Lunapack.Cli.Cache.PackContent;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PackContentIntegrityFile
{
    public required string Path { get; init; }
    public required long SizeBytes { get; init; }
    public required string Sha256 { get; init; }
}
