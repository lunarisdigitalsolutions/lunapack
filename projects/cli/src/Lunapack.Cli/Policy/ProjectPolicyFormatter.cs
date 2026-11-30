namespace Lunapack.Cli.Policy;

internal static class ProjectPolicyFormatter
{
    public static string Format(ProjectPolicyFinding finding)
    {
        var state =
            finding.IsWaived ? "waived"
            : finding.IsBlocking ? "blocked"
            : "reported";
        var waiver = finding.Waiver is { } active
            ? $" Waiver: {active.Reason} (through {active.ExpiresOn})."
            : string.Empty;
        return $"Project policy {state} [{finding.Rule}] {finding.Subject} for {finding.Origin}: {finding.Message}.{waiver}";
    }

    public static string FormatFailure(ProjectPolicyEvaluation evaluation)
    {
        var blocking = evaluation.Findings.Where(finding => finding.IsBlocking);
        return string.Join(Environment.NewLine, blocking.Select(Format));
    }
}
