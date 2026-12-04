using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonSearchResult(
    [property: JsonPropertyName("term")] string Term,
    [property: JsonPropertyName("packs")] IReadOnlyList<CliJsonCatalogPack> Packs,
    [property: JsonPropertyName("links")] IReadOnlyList<CliJsonSearchResult.MatchingLink> Links
)
{
    internal sealed record MatchingLink(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("source")] string Source,
        [property: JsonPropertyName("target")] string Target,
        [property: JsonPropertyName("status")] string Status
    );
}
