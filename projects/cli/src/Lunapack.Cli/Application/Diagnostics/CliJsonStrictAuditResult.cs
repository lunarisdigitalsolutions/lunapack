using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonStrictAuditResult(
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("policy")] CliJsonPolicy Policy,
    [property: JsonPropertyName("integrity")] CliJsonStrictAuditResult.IntegrityInfo Integrity,
    [property: JsonPropertyName("counts")] CliJsonStrictAuditResult.DispositionCounts Counts
)
{
    internal sealed record IntegrityInfo(
        [property: JsonPropertyName("failFast")] bool FailFast,
        [property: JsonPropertyName("complete")] bool Complete,
        [property: JsonPropertyName("targetsRecorded")] int TargetsRecorded,
        [property: JsonPropertyName("targetsInspected")] int TargetsInspected,
        [property: JsonPropertyName("targets")] IReadOnlyList<Target> Targets
    );

    internal sealed record Target(
        [property: JsonPropertyName("owner")] CliJsonOwner Owner,
        [property: JsonPropertyName("targetPath")] string TargetPath,
        [property: JsonPropertyName("status")] string Status
    );

    internal sealed record DispositionCounts(
        [property: JsonPropertyName("blocking")] int Blocking,
        [property: JsonPropertyName("reportOnly")] int ReportOnly,
        [property: JsonPropertyName("waived")] int Waived
    );
}
