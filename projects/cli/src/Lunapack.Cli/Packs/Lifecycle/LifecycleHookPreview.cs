using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Lifecycle;

/// <summary>
/// Describes how a lifecycle plan handles its hooks. Text and JSON previews both use it.
/// </summary>
/// <param name="Position">The one-based position in the event, or null for a suppressed event.</param>
/// <param name="Type">The hook type, or null for a suppressed event.</param>
/// <param name="Condition">
/// The state of a condition that uses script results, or null when the hook has none.
/// </param>
internal sealed record LifecycleHookPreview(
    string PackId,
    string Version,
    string Event,
    int? Position,
    string? Type,
    LifecycleHookDisposition Disposition,
    LifecycleHookConditionState? Condition
)
{
    /// <summary>
    /// Lists the hooks in execution order, followed by the suppressed events.
    /// </summary>
    public static IReadOnlyList<LifecycleHookPreview> Create(LifecycleDryRunPlan lifecycle) =>
        [
            .. lifecycle
                .PreMutation.Concat(lifecycle.PostMutation)
                .Select(hook => new LifecycleHookPreview(
                    hook.Pack.Manifest.Id,
                    hook.Pack.Manifest.Version,
                    LifecycleHookPlanner.ToManifestValue(hook.Hook),
                    hook.Position,
                    hook.Script.Type,
                    GetDisposition(lifecycle, hook),
                    GetConditionState(lifecycle, hook)
                )),
            .. GetSuppressedEvents(lifecycle)
                .SelectMany(suppressed =>
                    suppressed.Events.Select(name => new LifecycleHookPreview(
                        suppressed.PackId,
                        suppressed.Version,
                        name,
                        null,
                        null,
                        LifecycleHookDisposition.Suppressed,
                        null
                    ))
                ),
        ];

    public static LifecycleHookDisposition GetDisposition(
        LifecycleDryRunPlan lifecycle,
        LifecycleHookInvocation hook
    ) =>
        hook.IsInstruction ? LifecycleHookDisposition.Shown
        : lifecycle.ScriptDenialScopes is { Count: > 0 } ? LifecycleHookDisposition.Blocked
        : lifecycle.ScriptMode == ScriptExecutionMode.Skip ? LifecycleHookDisposition.Skipped
        : lifecycle.ScriptMode == ScriptExecutionMode.Run
        || GetTrustScopes(lifecycle, hook).Count > 0
            ? LifecycleHookDisposition.Allowed
        : LifecycleHookDisposition.ConfirmationRequired;

    public static IReadOnlyList<TrustScope> GetTrustScopes(
        LifecycleDryRunPlan lifecycle,
        LifecycleHookInvocation hook
    ) => lifecycle.ScriptTrustScopes?.GetValueOrDefault(hook) ?? [];

    public static LifecycleHookConditionState? GetConditionState(
        LifecycleDryRunPlan lifecycle,
        LifecycleHookInvocation hook
    ) =>
        hook.RuntimeCondition is not { } condition ? null
        : condition.DependsOnPreviousScriptState ? LifecycleHookConditionState.RuntimeDependent
        : condition.Evaluate(
            hook.ParameterValues
                ?? new Dictionary<string, ResolvedPackParameterValue>(StringComparer.Ordinal),
            new(
                lifecycle.ScriptMode == ScriptExecutionMode.Skip
                    || lifecycle.ScriptDenialScopes?.Count > 0,
                LifecycleScriptState.None
            )
        )
            ? LifecycleHookConditionState.Met
        : LifecycleHookConditionState.NotMet;

    public static IEnumerable<(
        string PackId,
        string Version,
        IReadOnlyList<string> Events
    )> GetSuppressedEvents(LifecycleDryRunPlan lifecycle)
    {
        foreach (var change in lifecycle.Changes.Where(change => change.DisabledHooks.Count > 0))
        {
            var incomingPack = change.IncomingPack
                ?? throw new InvalidOperationException(
                    "A lifecycle change with disabled hooks must include an incoming pack."
                );
            yield return (
                incomingPack.Manifest.Id,
                incomingPack.Manifest.Version,
                [.. change.DisabledHooks.OrderBy(value => value, StringComparer.Ordinal)]
            );
        }
    }
}
