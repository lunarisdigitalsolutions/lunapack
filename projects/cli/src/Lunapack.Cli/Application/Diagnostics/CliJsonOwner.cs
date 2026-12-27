using System.Text.Json.Serialization;
using Lunapack.Cli.Packs.ManagedFiles;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonOwner(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        string? Version
)
{
    public static CliJsonOwner Create(ManagedRootOwner owner) =>
        new(
            owner.Kind switch
            {
                ManagedRootKind.Pack => "pack",
                ManagedRootKind.Link => "link",
                _ => throw new ArgumentOutOfRangeException(nameof(owner)),
            },
            owner.Name,
            owner.Version
        );

    /// <summary>
    /// Formats the owner like policy findings name locked packs and links.
    /// </summary>
    public string FormatOrigin() => Version is null ? $"{Kind} {Name}" : $"{Kind} {Name}@{Version}";
}
