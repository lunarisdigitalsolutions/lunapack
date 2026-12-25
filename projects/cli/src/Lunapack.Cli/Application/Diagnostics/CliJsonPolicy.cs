using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonPolicy(
    [property: JsonPropertyName("enforcement")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        string? Enforcement,
    [property: JsonPropertyName("complete")] bool Complete
);
