using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonPackPlanResult(
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("packs")] IReadOnlyList<CliJsonPackPlanResult.PlannedPack> Packs,
    [property: JsonPropertyName("remappings")]
        IReadOnlyList<CliJsonPackPlanResult.Remapping> Remappings,
    [property: JsonPropertyName("files")] IReadOnlyList<CliJsonPackPlanResult.PlannedFile> Files,
    [property: JsonPropertyName("sources")] IReadOnlyList<CliJsonPackPlanResult.Source> Sources,
    [property: JsonPropertyName("policy")] CliJsonPolicy Policy,
    [property: JsonPropertyName("hooks")] IReadOnlyList<CliJsonPackPlanResult.Hook> Hooks
)
{
    internal sealed record PlannedPack(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("previousId")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? PreviousId,
        [property: JsonPropertyName("change")] string Change,
        [property: JsonPropertyName("fromVersion")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? FromVersion,
        [property: JsonPropertyName("toVersion")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? ToVersion,
        [property: JsonPropertyName("direct")] bool Direct
    );

    internal sealed record Remapping(
        [property: JsonPropertyName("packId")] string PackId,
        [property: JsonPropertyName("declaredTargetPath")] string DeclaredTargetPath,
        [property: JsonPropertyName("targetPath")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? TargetPath,
        [property: JsonPropertyName("origin")] string Origin
    );

    internal sealed record PlannedFile(
        [property: JsonPropertyName("targetPath")] string TargetPath,
        [property: JsonPropertyName("previousTargetPath")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? PreviousTargetPath,
        [property: JsonPropertyName("owner")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            CliJsonOwner? Owner,
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("localModification")] string LocalModification,
        [property: JsonPropertyName("backupPath")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? BackupPath
    );

    internal sealed record Source(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("change")] string Change,
        [property: JsonPropertyName("packId")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? PackId,
        [property: JsonPropertyName("previousName")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? PreviousName,
        [property: JsonPropertyName("approvalRequired")] bool ApprovalRequired
    );

    internal sealed record Hook(
        [property: JsonPropertyName("packId")] string PackId,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("event")] string Event,
        [property: JsonPropertyName("position")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            int? Position,
        [property: JsonPropertyName("type")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? Type,
        [property: JsonPropertyName("disposition")] string Disposition,
        [property: JsonPropertyName("condition")]
        [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            string? Condition
    );
}
