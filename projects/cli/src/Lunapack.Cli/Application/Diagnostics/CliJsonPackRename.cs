using System.Text.Json.Serialization;
using Lunapack.Cli.Catalog;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonPackRename(
    [property: JsonPropertyName("oldId")] string OldId,
    [property: JsonPropertyName("newId")] string NewId,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("sourceName")] string SourceName
)
{
    public static CliJsonPackRename Create(PackRename rename) =>
        new(rename.OldId, rename.NewId, rename.Version, rename.SourceName);
}
