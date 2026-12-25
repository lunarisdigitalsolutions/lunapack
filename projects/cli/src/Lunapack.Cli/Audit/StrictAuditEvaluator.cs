using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Audit;

internal sealed class StrictAuditEvaluator(
    AuditService auditService,
    ProjectStateStore projectStateStore,
    ProjectPolicyEvaluator policyEvaluator
)
{
    public async Task<StrictAuditResult> EvaluateAsync(string projectDirectory, bool failFast)
    {
        var loaded = await projectStateStore.LoadAsync(projectDirectory);
        if (loaded.Value is not { } state)
        {
            return new StrictAuditResult(null, null, loaded.Error);
        }

        var evaluated = policyEvaluator.EvaluateState(state);
        if (evaluated.Value is not { } policy)
        {
            return new StrictAuditResult(
                null,
                null,
                evaluated.Error ?? "Unable to evaluate project policy."
            );
        }

        var inspected = auditService.InspectManagedFiles(
            projectDirectory,
            state.LockFile,
            failFast
        );
        return inspected.Value is { } integrity
            ? new StrictAuditResult(
                new StrictAuditEvaluation(
                    GetEnforcement(state.Configuration.Policy),
                    policy,
                    integrity,
                    failFast
                ),
                policy,
                null
            )
            : new StrictAuditResult(null, policy, inspected.Error);
    }

    // An evaluation without findings does not keep the configured mode.
    private static string? GetEnforcement(ProjectPolicy? policy) =>
        policy is null ? null : policy.Enforcement ?? ProjectPolicy.EnforcementModes.Report;
}
