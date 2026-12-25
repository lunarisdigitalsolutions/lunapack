using Lunapack.Cli.Policy;

namespace Lunapack.Cli.Audit;

/// <param name="Evaluation">
/// The complete evaluation, or <see langword="null"/> when the audit could not run.
/// </param>
/// <param name="Policy">
/// The policy evaluation, which stays available when the file scan fails after it.
/// </param>
internal sealed record StrictAuditResult(
    StrictAuditEvaluation? Evaluation,
    ProjectPolicyEvaluation? Policy,
    string? Error
);
