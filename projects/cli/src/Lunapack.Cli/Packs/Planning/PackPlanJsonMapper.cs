using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Maps the plans that text previews render to the documented JSON contract. A failed plan is
/// filled from the trace, which holds what was determined before planning stopped.
/// </summary>
internal static class PackPlanJsonMapper
{
    public const string Rejected = "rejected";
    private const string Planned = "planned";
    private const string Partial = "partial";
    private const string SourceSwitch = "switch";

    public static PackPlanJsonDocument MapInstall(
        PackPlanTrace trace,
        PackReference requested,
        PackUpdatePlan? plan,
        PackPlanFailure? failure,
        PackReference? promotedRelease = null
    ) =>
        Map(
            trace,
            plan,
            promotedRelease is { } promoted
                ? [new(promoted.Id, null, "promote", promoted.Version, promoted.Version, true)]
                : PackPlanPackJsonMapper.MapInstall(
                    trace,
                    plan?.Lifecycle?.Changes ?? PlanChanges(trace)
                ),
            MapSources((plan ?? trace.UpdatePlan)?.ExternalSources ?? trace.ExternalSources),
            requested.Id,
            failure
        );

    /// <param name="requested">The requested pack, or null when all packs are updated.</param>
    public static PackPlanJsonDocument MapUpdate(
        PackPlanTrace trace,
        PackReference? requested,
        PackUpdateService.UpdateResult result
    )
    {
        var plan = result.FileChangePlan;
        var isRejected = result.Error is not null;
        return Map(
            trace,
            plan,
            PackPlanPackJsonMapper.MapUpdate(
                trace,
                plan?.Lifecycle?.Changes ?? PlanChanges(trace),
                isRejected
            ),
            MapSources(
                plan?.ExternalSources ?? trace.ExternalSources,
                MapSourceSwitch(trace.State, result.ProposedSourceSwitch)
            ),
            requested?.Id,
            isRejected ? new PackPlanFailure(result.Rejection) : null
        );
    }

    public static PackPlanJsonDocument MapUninstall(
        PackPlanTrace trace,
        PackReference requested,
        PackUninstallPlan? plan,
        PackPlanFailure? failure
    )
    {
        var hooks = MapHooks(plan?.Lifecycle);
        return Create(
            trace,
            PackPlanPackJsonMapper.MapUninstall(trace, requested),
            [],
            PackPlanFileJsonMapper.MapRemovals(plan?.Files ?? []),
            [
                .. (plan?.UnusedExternalSources ?? [])
                    .Order(StringComparer.Ordinal)
                    .Select(name => new CliJsonPackPlanResult.Source(
                        name,
                        ProjectConfigurationSourceTypes.Git,
                        "unused",
                        PackId: null,
                        PreviousName: null,
                        ApprovalRequired: false
                    )),
            ],
            hooks,
            requested.Id,
            failure,
            plan?.AreHooksUnavailable is true
        );
    }

    private static PackPlanJsonDocument Map(
        PackPlanTrace trace,
        PackUpdatePlan? plan,
        IReadOnlyList<CliJsonPackPlanResult.PlannedPack> packs,
        IReadOnlyList<CliJsonPackPlanResult.Source> sources,
        string? requestedId,
        PackPlanFailure? failure
    )
    {
        var files = plan ?? trace.UpdatePlan ?? new PackUpdatePlan([]);
        return Create(
            trace,
            packs,
            PackPlanFileJsonMapper.MapRemappings(files.Remappings),
            PackPlanFileJsonMapper.MapFiles(files),
            sources,
            MapHooks(files.Lifecycle),
            requestedId,
            failure,
            areHooksUnavailable: false
        );
    }

    private static PackPlanJsonDocument Create(
        PackPlanTrace trace,
        IReadOnlyList<CliJsonPackPlanResult.PlannedPack> packs,
        IReadOnlyList<CliJsonPackPlanResult.Remapping> remappings,
        IReadOnlyList<CliJsonPackPlanResult.PlannedFile> files,
        IReadOnlyList<CliJsonPackPlanResult.Source> sources,
        IReadOnlyList<CliJsonPackPlanResult.Hook> hooks,
        string? requestedId,
        PackPlanFailure? failure,
        bool areHooksUnavailable
    )
    {
        var isPartial =
            areHooksUnavailable
            || hooks.Any(hook =>
                string.Equals(hook.Condition, RuntimeDependent, StringComparison.Ordinal)
            );
        var outcome =
            failure is not null ? Rejected
            : isPartial ? Partial
            : Planned;
        return new PackPlanJsonDocument(
            new CliJsonPackPlanResult(
                "dry-run",
                outcome,
                Complete: string.Equals(outcome, Planned, StringComparison.Ordinal),
                packs,
                remappings,
                files,
                sources,
                new CliJsonPolicy(
                    ProjectPolicyJsonMapper.GetEnforcement(trace.State?.Configuration.Policy),
                    Complete: failure is null || trace.IsPolicyComplete
                ),
                hooks
            ),
            PackPlanFindingJsonMapper.Map(
                trace,
                requestedId,
                failure,
                sources.FirstOrDefault(source =>
                    string.Equals(source.Change, SourceSwitch, StringComparison.Ordinal)
                ),
                areHooksUnavailable
            )
        );
    }

    private static IReadOnlyList<PackLifecyclePlan.Entry> PlanChanges(PackPlanTrace trace) =>
        trace is { Graph: { } graph, State: { } state }
            ? PackLifecyclePlanner.Plan(graph, state.LockFile).Changes
            : [];

    private static CliJsonPackPlanResult.Source? MapSourceSwitch(
        ProjectState? state,
        LockedSourceUpdateSelector.SourceSwitch? sourceSwitch
    )
    {
        if (
            sourceSwitch is null
            || FindSource(state, sourceSwitch.SelectedSource) is not { } selected
        )
        {
            return null;
        }

        // The previous source may no longer be configured. The lock file keeps its name.
        var previousName = FindSource(state, sourceSwitch.CurrentSource)?.Name
            ?? state
                ?.LockFile.Packs.Find(pack =>
                    string.Equals(pack.Id, sourceSwitch.PackId, StringComparison.Ordinal)
                )
                ?.SourceName;
        return new CliJsonPackPlanResult.Source(
            selected.Name,
            ProjectSourceKindMap.GetType(selected.Kind),
            SourceSwitch,
            sourceSwitch.PackId,
            previousName,
            ApprovalRequired: true
        );
    }

    private static ProjectConfiguration.Source? FindSource(
        ProjectState? state,
        ConfiguredSourceIdentity identity
    ) =>
        state?.Configuration.Sources.Find(source =>
            ConfiguredSourceIdentity.Create(source) == identity
        );

    private static List<CliJsonPackPlanResult.Source> MapSources(
        ExternalSourceRequirementPlan? externalSources,
        CliJsonPackPlanResult.Source? switchedSource = null
    )
    {
        var sources = (externalSources?.Groups ?? []).Select(
            group => new CliJsonPackPlanResult.Source(
                group.WorkspaceSourceName,
                ProjectConfigurationSourceTypes.Git,
                group.IsExisting ? "unchanged" : "add",
                PackId: null,
                PreviousName: null,
                ApprovalRequired: !group.IsExisting
            )
        );
        if (switchedSource is not null)
        {
            sources = sources
                .Where(source =>
                    !string.Equals(source.Name, switchedSource.Name, StringComparison.Ordinal)
                )
                .Append(switchedSource);
        }

        return [.. sources.OrderBy(source => source.Name, StringComparer.Ordinal)];
    }

    private const string RuntimeDependent = "runtime-dependent";

    private static List<CliJsonPackPlanResult.Hook> MapHooks(LifecycleDryRunPlan? lifecycle) =>
        lifecycle is null
            ? []
            :
            [
                .. LifecycleHookPreview
                    .Create(lifecycle)
                    .Select(hook => new CliJsonPackPlanResult.Hook(
                        hook.PackId,
                        hook.Version,
                        System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(hook.Event),
                        hook.Position,
                        hook.Type,
                        MapDisposition(hook.Disposition),
                        MapCondition(hook.Condition)
                    )),
            ];

    internal static string MapDisposition(LifecycleHookDisposition disposition) =>
        disposition switch
        {
            LifecycleHookDisposition.Blocked => "blocked",
            LifecycleHookDisposition.Skipped => "skipped",
            LifecycleHookDisposition.Allowed => "allowed",
            LifecycleHookDisposition.ConfirmationRequired => "confirmation-required",
            LifecycleHookDisposition.Shown => "shown",
            LifecycleHookDisposition.Suppressed => "suppressed",
            _ => throw new ArgumentOutOfRangeException(nameof(disposition)),
        };

    internal static string? MapCondition(LifecycleHookConditionState? condition) =>
        condition switch
        {
            null => null,
            LifecycleHookConditionState.Met => "met",
            LifecycleHookConditionState.NotMet => "not-met",
            LifecycleHookConditionState.RuntimeDependent => RuntimeDependent,
            _ => throw new ArgumentOutOfRangeException(nameof(condition)),
        };
}
