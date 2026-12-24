namespace Lunapack.Cli.Packs.Publishing;

internal sealed record PackPublicationResult(
    string PackId,
    string Version,
    string SourceName,
    string Reference,
    string ManifestDigest
)
{
    /// <summary>Earlier pack IDs whose release now redirects to this pack.</summary>
    public IReadOnlyList<string> RedirectedIds { get; init; } = [];

    /// <summary>Information that needs no action.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>Problems that do not make the publication incomplete.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
