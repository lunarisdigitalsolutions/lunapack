using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonStrictAuditResult(
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("policy")] CliJsonStrictAuditResult.PolicyInfo Policy,
    [property: JsonPropertyName("integrity")] CliJsonStrictAuditResult.IntegrityInfo Integrity,
    [property: JsonPropertyName("counts")] CliJsonStrictAuditResult.DispositionCounts Counts
)
{
    internal sealed record PolicyInfo(
        [property: JsonPropertyName("enforcement")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? Enforcement,
        [property: JsonPropertyName("complete")] bool Complete
    );

    internal sealed record IntegrityInfo(
        [property: JsonPropertyName("failFast")] bool FailFast,
        [property: JsonPropertyName("complete")] bool Complete,
        [property: JsonPropertyName("targetsRecorded")] int TargetsRecorded,
        [property: JsonPropertyName("targetsInspected")] int TargetsInspected,
        [property: JsonPropertyName("targets")] IReadOnlyList<Target> Targets
    );

    internal sealed record Target(
        [property: JsonPropertyName("owner")] TargetOwner Owner,
        [property: JsonPropertyName("targetPath")] string TargetPath,
        [property: JsonPropertyName("status")] string Status
    );

    internal sealed record TargetOwner(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? Version
    );

    internal sealed record DispositionCounts(
        [property: JsonPropertyName("blocking")] int Blocking,
        [property: JsonPropertyName("reportOnly")] int ReportOnly,
        [property: JsonPropertyName("waived")] int Waived
    );
}
