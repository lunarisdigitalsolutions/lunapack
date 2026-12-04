namespace Lunapack.Cli.Cache.PackContent;

internal sealed record PackContentIntegrityFile
{
    public required string Path { get; init; }
    public required long SizeBytes { get; init; }
    public required string Sha256 { get; init; }
}
