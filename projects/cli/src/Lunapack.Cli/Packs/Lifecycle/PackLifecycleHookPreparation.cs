using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Lifecycle;

internal sealed class PackLifecycleHookPreparation(
    LifecycleHookPlanner planner,
    LifecycleHookAuthorizer authorizer,
    CliConsole console
)
{
    public async Task<ManifestOperationResult<AuthorizedLifecycleHooks>> AuthorizeHooksAsync(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration configuration,
        ResolvedPackGraph graph,
        ResolvedPackParameters parameters,
        ScriptExecutionMode scriptMode,
        bool skipInstructions
    )
    {
        var lifecyclePlan = PackLifecyclePlanner.Plan(graph, state.LockFile);
        return await AuthorizeLifecyclePlanAsync(
            projectDirectory,
            configuration,
            state.Renames,
            lifecyclePlan,
            parameters,
            scriptMode,
            skipInstructions
        );
    }

    public async Task<
        ManifestOperationResult<AuthorizedLifecycleHooks>
    > AuthorizeLifecyclePlanAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<PackRename> renames,
        PackLifecyclePlan lifecyclePlan,
        ResolvedPackParameters parameters,
        ScriptExecutionMode scriptMode,
        bool skipInstructions
    )
    {
        var planned = PlanHooks(lifecyclePlan, parameters, skipInstructions);
        if (planned.Value is not { } invocations)
        {
            return ManifestOperationResult<AuthorizedLifecycleHooks>.Failure(
                planned.Error ?? "Unable to plan lifecycle hooks."
            );
        }

        var authorized = await authorizer.AuthorizeWithDiagnosticsAsync(
            projectDirectory,
            configuration,
            scriptMode,
            [.. invocations.PreMutation, .. invocations.PostMutation],
            renames
        );
        if (authorized.Value is not { } authorization)
        {
            return ManifestOperationResult<AuthorizedLifecycleHooks>.Failure(
                authorized.Error ?? "Unable to authorize lifecycle hooks."
            );
        }

        foreach (var deniedScript in authorization.DeniedScripts)
        {
            console.Warning(LifecycleScriptDenialFormatter.Format(deniedScript));
        }

        var hooks = authorization.DispatchHooks ?? authorization.AuthorizedHooks;

        return ManifestOperationResult<AuthorizedLifecycleHooks>.Success(
            new AuthorizedLifecycleHooks(
                [
                    .. hooks.Where(hook =>
                        hook.Invocation.Hook
                            is LifecycleHook.PreInstall
                                or LifecycleHook.PreUpdate
                                or LifecycleHook.PreUninstall
                    ),
                ],
                [
                    .. hooks.Where(hook =>
                        hook.Invocation.Hook
                            is LifecycleHook.PostInstall
                                or LifecycleHook.PostUpdate
                                or LifecycleHook.PostUninstall
                    ),
                ],
                scriptMode == ScriptExecutionMode.Skip || authorization.DeniedScripts.Count > 0
            )
        );
    }

    public async Task<ManifestOperationResult<LifecycleDryRunPlan>> CreateDryRunLifecyclePlanAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<PackRename> renames,
        PackLifecyclePlan lifecyclePlan,
        ResolvedPackParameters parameters,
        ScriptExecutionMode scriptMode,
        bool skipInstructions
    )
    {
        var planned = PlanHooks(lifecyclePlan, parameters, skipInstructions);
        if (planned.Value is not { } invocations)
        {
            return ManifestOperationResult<LifecycleDryRunPlan>.Failure(
                planned.Error ?? "Unable to plan lifecycle hooks."
            );
        }

        var scriptHooks = invocations
            .PreMutation.Concat(invocations.PostMutation)
            .Where(static hook => hook.IsScript)
            .ToArray();
        IReadOnlyList<ScriptDenialOrigin> denyingScopes = [];
        IReadOnlyDictionary<LifecycleHookInvocation, IReadOnlyList<TrustScope>> trustScopes =
            new Dictionary<LifecycleHookInvocation, IReadOnlyList<TrustScope>>();
        if (scriptHooks.Length > 0)
        {
            var policy = await authorizer.EvaluateScriptPolicyAsync(
                projectDirectory,
                configuration,
                renames
            );
            if (policy.Value is not { } evaluation)
            {
                return ManifestOperationResult<LifecycleDryRunPlan>.Failure(
                    policy.Error ?? "Unable to evaluate lifecycle script policy."
                );
            }

            denyingScopes = evaluation.DenyingScopes;
            if (scriptMode == ScriptExecutionMode.Prompt && !evaluation.IsDenied)
            {
                trustScopes = scriptHooks.ToDictionary(
                    hook => hook,
                    hook =>
                        authorizer.GetTrustScopes(projectDirectory, configuration, evaluation, hook)
                );
            }
        }

        return ManifestOperationResult<LifecycleDryRunPlan>.Success(
            new LifecycleDryRunPlan(
                scriptMode,
                invocations.PreMutation,
                invocations.PostMutation,
                lifecyclePlan.Changes,
                denyingScopes,
                trustScopes
            )
        );
    }

    public async Task CarryRenamedTrustAsync(
        string projectDirectory,
        IReadOnlyList<PackRename> renames
    )
    {
        var carried = await authorizer.SaveRenamedTrustAsync(projectDirectory, renames);
        if (!carried.IsSuccess)
        {
            var commands = renames
                .Select(rename => $"'luna trust pack {rename.NewId} --source {rename.SourceName}'")
                .Distinct(StringComparer.Ordinal);
            console.Warning(
                $"The project was updated, but script approvals for renamed packs could not be carried over: {carried.Error} Luna asks again before it runs their scripts. To restore an earlier approval, run {string.Join(" or ", commands)}."
            );
        }
    }

    private ManifestOperationResult<PlannedInvocations> PlanHooks(
        PackLifecyclePlan lifecyclePlan,
        ResolvedPackParameters parameters,
        bool skipInstructions
    )
    {
        var preHooks = planner.PlanPreMutation(lifecyclePlan, parameters, skipInstructions);
        var postHooks = planner.PlanPostMutation(lifecyclePlan, parameters, skipInstructions);
        return preHooks.Value is { } preMutation && postHooks.Value is { } postMutation
            ? ManifestOperationResult<PlannedInvocations>.Success(new(preMutation, postMutation))
            : ManifestOperationResult<PlannedInvocations>.Failure(
                preHooks.Error ?? postHooks.Error ?? "Unable to plan lifecycle hooks."
            );
    }

    private sealed record PlannedInvocations(
        IReadOnlyList<LifecycleHookInvocation> PreMutation,
        IReadOnlyList<LifecycleHookInvocation> PostMutation
    );
}
