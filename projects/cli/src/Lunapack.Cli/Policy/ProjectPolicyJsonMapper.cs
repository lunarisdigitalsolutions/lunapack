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

    /// <summary>
    /// Creates the canonical subject, which is the value that a waiver names.
    /// </summary>
    public static CliJsonFinding.SubjectInfo CreateSubject(ProjectPolicyFinding finding) =>
        new("policy-subject", finding.Subject);

    /// <param name="commandPrefix">The first part of the finding code.</param>
    public static CliJsonFinding MapFinding(
        ProjectPolicyFinding finding,
        string commandPrefix,
        CliJsonFinding.SubjectInfo subject
    ) =>
        new(
            $"{commandPrefix}.policy.{finding.Rule}",
            finding.Severity,
            subject,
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
