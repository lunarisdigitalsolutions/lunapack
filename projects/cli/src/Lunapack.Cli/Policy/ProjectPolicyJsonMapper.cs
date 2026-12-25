using Lunapack.Cli.Application.Diagnostics;

namespace Lunapack.Cli.Policy;

/// <summary>
/// Maps policy results for all commands that report them as JSON.
/// </summary>
internal static class ProjectPolicyJsonMapper
{
    /// <summary>
    /// Gets the configured mode. An evaluation without findings does not keep it.
    /// </summary>
    public static string? GetEnforcement(ProjectPolicy? policy) =>
        policy is null ? null : policy.Enforcement ?? ProjectPolicy.EnforcementModes.Report;

    /// <param name="commandPrefix">The first part of the finding code.</param>
    /// <param name="subject">The reported subject, which can differ from the waiver subject.</param>
    public static CliJsonFinding MapFinding(
        ProjectPolicyFinding finding,
        string commandPrefix,
        string subject
    ) =>
        new(
            $"{commandPrefix}.policy.{finding.Rule}",
            finding.Severity,
            new CliJsonFinding.SubjectInfo("policy-subject", subject),
            $"{finding.Message}.",
            Disposition: finding.IsWaived ? CliJsonDisposition.Waived
                : finding.IsBlocking ? CliJsonDisposition.Blocking
                : CliJsonDisposition.ReportOnly,
            Origin: finding.Origin,
            Waiver: finding.Waiver is { } waiver
                ? new CliJsonFinding.WaiverInfo(waiver.Reason, waiver.ExpiresOn)
                : null
        );
}
