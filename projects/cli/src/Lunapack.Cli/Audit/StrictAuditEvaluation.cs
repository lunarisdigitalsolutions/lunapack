using Lunapack.Cli.Policy;

namespace Lunapack.Cli.Audit;

/// <param name="PolicyEnforcement">
/// The configured enforcement mode, or <see langword="null"/> when the project has no policy.
/// </param>
internal sealed record StrictAuditEvaluation(
    string? PolicyEnforcement,
    ProjectPolicyEvaluation Policy,
    ManagedFileScanResult Integrity,
    bool FailFast
)
{
    public int ViolationCount =>
        Policy.Findings.Count(finding => finding.IsBlocking)
        + Integrity.Targets.Count(target => target.IsViolation);
}
