using System.Text.Json.Serialization;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed record CliJsonFinding(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("subject")] CliJsonFinding.SubjectInfo Subject,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("line")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? Line = null,
    [property: JsonPropertyName("column")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        int? Column = null,
    [property: JsonPropertyName("codePoint")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? CodePoint = null,
    [property: JsonPropertyName("disposition")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Disposition = null,
    [property: JsonPropertyName("origin")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? Origin = null,
    [property: JsonPropertyName("waiver")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        CliJsonFinding.WaiverInfo? Waiver = null
)
{
    internal sealed record SubjectInfo(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("packId")] string? PackId = null,
        [property: JsonPropertyName("path")] string? Path = null
    );

    internal sealed record WaiverInfo(
        [property: JsonPropertyName("reason")] string? Reason,
        [property: JsonPropertyName("expiresOn")] string? ExpiresOn
    );
}
