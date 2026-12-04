using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonDiscoverResult(
    [property: JsonPropertyName("packs")] IReadOnlyList<CliJsonCatalogPack> Packs
);
