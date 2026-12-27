using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using Spectre.Console;

namespace Lunapack.Cli.Packs.Commands;

internal static class PackDryRunFormatter
{
    public static IReadOnlyList<string> FormatInstall(PackInstallDryRunResult dryRun)
    {
        var selectedVersion = dryRun.SelectedRelease.Version
            ?? throw new InvalidOperationException(
                "An install plan must select a release version."
            );
        var lines = new List<string>(dryRun.UpdatePlan.Actions.Count + 1)
        {
            "[bold]Install plan[/]",
            $"[cyan]*[/] Selected release  [bold]{Markup.Escape(dryRun.SelectedRelease.Id)}@{Markup.Escape(selectedVersion)}[/]",
        };
        if (dryRun.SourceSelection is not null)
        {
            lines.Add(FormatSourceSelection(dryRun.SourceSelection));
        }
        if (dryRun.IsDependencyPromotion)
        {
            lines.Add(
                "[cyan]*[/] Add the installed dependency as a requested pack in lunapack.yml."
            );
        }
        AddSection(lines, "Renamed packs", FormatRenames(dryRun.UpdatePlan.Renames));
        AddSection(
            lines,
            "External sources",
            FormatExternalSources(dryRun.UpdatePlan.ExternalSources)
        );
        AddSection(lines, "File changes", FormatFileChanges(dryRun.UpdatePlan));
        AddSection(lines, "Lifecycle", FormatLifecycle(dryRun.UpdatePlan.Lifecycle));
        return lines;
    }

    public static IReadOnlyList<string> FormatUpdate(
        IReadOnlyList<PackUpdateService.UpdateOutcome> outcomes,
        PackUpdatePlan updatePlan,
        LockedSourceUpdateSelector.SourceSwitch? proposedSourceSwitch = null
    )
    {
        var lines = new List<string>(outcomes.Count + updatePlan.Actions.Count)
        {
            "[bold]Update plan[/]",
        };
        if (outcomes.Count == 0 && updatePlan.Renames.Count == 0)
        {
            lines.Add("[grey]-[/] No updates are available.");
        }
        else
        {
            foreach (var outcome in outcomes)
            {
                lines.Add(FormatOutcome(outcome));
                if (outcome.SourceSelection is not null)
                {
                    lines.Add(FormatSourceSelection(outcome.SourceSelection));
                }
            }
        }

        AddSection(lines, "Renamed packs", FormatRenames(updatePlan.Renames));
        AddSection(lines, "External sources", FormatExternalSources(updatePlan.ExternalSources));
        AddSection(lines, "File changes", FormatFileChanges(updatePlan));
        AddSection(lines, "Lifecycle", FormatLifecycle(updatePlan.Lifecycle));
        if (proposedSourceSwitch is not null)
        {
            AddSection(
                lines,
                "Source switch",
                [
                    $"[yellow]~[/] {Markup.Escape(proposedSourceSwitch.PackId)}  {Markup.Escape(SourceOutputFormatter.FormatIdentity(proposedSourceSwitch.CurrentSource))} -> {Markup.Escape(SourceOutputFormatter.FormatIdentity(proposedSourceSwitch.SelectedSource))}",
                ]
            );
        }
        return lines;
    }

    public static IReadOnlyList<string> FormatUninstall(PackUninstallPlan plan)
    {
        var lines = new List<string>(plan.RemovedPacks.Count + plan.Files.Count + 1)
        {
            "[bold]Uninstall plan[/]",
        };
        lines.AddRange(
            plan.RemovedPacks.Select(pack => FormatRemovedPack(pack, plan.RequestedRoot.Id))
        );
        if (plan.KeptDependency is { } dependency)
        {
            lines.Add(
                $"[grey]=[/] Keep    [bold]{Markup.Escape(dependency.Id)}@{Markup.Escape(dependency.Version)}[/] [grey](required by another pack; only its entry in lunapack.yml is removed)[/]"
            );
        }

        AddSection(lines, "Renamed packs", FormatRenames(plan.NextState.Renames));
        AddSection(
            lines,
            "External sources",
            plan.UnusedExternalSources.Select(sourceName =>
                $"[grey]=[/] Unused  {Markup.Escape(sourceName)} [grey](stays configured)[/]"
            )
        );
        AddSection(lines, "File changes", plan.Files.Select(FormatRemoval));
        AddSection(
            lines,
            "Lifecycle",
            plan.AreHooksUnavailable
                ? ["[yellow]![/] Uninstall hooks are unavailable and would not run"]
                : FormatLifecycle(plan.Lifecycle)
        );
        return lines;
    }

    private static string FormatRemovedPack(ProjectLockFile.ResolvedPack pack, string rootId)
    {
        var isDependency = !string.Equals(pack.Id, rootId, StringComparison.Ordinal);
        return $"[red]-[/] Remove  [bold]{Markup.Escape(pack.Id)}@{Markup.Escape(pack.Version)}[/]{(isDependency ? " [grey](no longer required)[/]" : string.Empty)}";
    }

    private static string FormatRemoval(PlannedManagedFileRemoval file)
    {
        var target = Markup.Escape(file.ManagedFile.TargetPath);
        return file.Action switch
        {
            ManagedFileRemovalAction.Delete => $"[red]-[/] Delete  {target}",
            ManagedFileRemovalAction.RemoveSection =>
                $"[yellow]~[/] Remove  {target} [grey](section)[/]",
            ManagedFileRemovalAction.Retain when file.IsShared =>
                $"[grey]=[/] Keep    {target} [grey](used by another pack)[/]",
            ManagedFileRemovalAction.Retain =>
                $"[grey]=[/] Keep    {target} [grey](merged content stays)[/]",
            ManagedFileRemovalAction.Forget =>
                $"[grey]=[/] Forget  {target} [grey](already missing)[/]",
            _ => throw new ArgumentOutOfRangeException(
                nameof(file),
                file.Action,
                "Unsupported planned managed file removal."
            ),
        };
    }

    private static IEnumerable<string> FormatRenames(IReadOnlyList<PackRename> renames) =>
        renames.Select(rename =>
            $"[yellow]~[/] {Markup.Escape(rename.OldId)}@{Markup.Escape(rename.Version)} -> {Markup.Escape(rename.NewId)}@{Markup.Escape(rename.Version)}  [grey]updates lunapack.yml and lunapack-lock.yml[/]"
        );

    public static IEnumerable<string> FormatFileChanges(PackUpdatePlan updatePlan) =>
        updatePlan
            .Remappings.Select(ManagedFileRemappingFormatter.Format)
            .Concat(updatePlan.Actions.Select(FormatAction))
            .Concat(updatePlan.SkippedExistingTargets.Select(FormatSkippedExistingTarget));

    private static string FormatSkippedExistingTarget(string target) =>
        $"[yellow]=[/] Skip    {Markup.Escape(target)} [grey](already exists and is not managed by LunaPack; left unchanged)[/]";

    public static IReadOnlyList<string> FormatAppliedFileChanges(PackUpdatePlan updatePlan)
    {
        var lines = new List<string>();
        AddSection(lines, "File changes", FormatFileChanges(updatePlan));
        return lines;
    }

    internal static string FormatSourceSelection(PackSourceSelection selection) =>
        $"[cyan]>[/] Selected source   [bold]{Markup.Escape(selection.SourceName)}[/] ({Markup.Escape(selection.SourceType)})";

    private static void AddSection(List<string> lines, string heading, IEnumerable<string> content)
    {
        var sectionLines = content.ToList();
        if (sectionLines.Count == 0)
        {
            return;
        }

        lines.Add(string.Empty);
        lines.Add($"[bold]{heading}[/]");
        lines.AddRange(sectionLines);
    }

    private static IEnumerable<string> FormatExternalSources(
        ExternalSourceRequirementPlan? externalSources
    )
    {
        if (externalSources is null)
        {
            return [];
        }

        return externalSources
            .Mappings.Select(mapping =>
                $"[cyan]>[/] Map  {Markup.Escape(mapping.PackId)}: {Markup.Escape(mapping.Alias)} -> {Markup.Escape(mapping.WorkspaceSourceName)}"
            )
            .Concat(
                externalSources.Proposed.Select(group =>
                    $"[green]+[/] Add  {Markup.Escape(group.WorkspaceSourceName)} git(identity={Markup.Escape(group.Fingerprint.Identity)}, ref={Markup.Escape(group.Fingerprint.Ref ?? string.Empty)}, path={Markup.Escape(group.Fingerprint.Path ?? string.Empty)}) [yellow]approval required[/]"
                )
            );
    }

    private static string FormatOutcome(PackUpdateService.UpdateOutcome outcome) =>
        outcome.IsCurrent
            ? $"[grey]-[/] {Markup.Escape(outcome.Id)}  {Markup.Escape(outcome.CurrentVersion)} is current"
            : $"[cyan]*[/] {Markup.Escape(outcome.Id)}  {Markup.Escape(outcome.CurrentVersion)} -> [bold]{Markup.Escape(outcome.SelectedVersion)}[/]";

    private static string FormatAction(PlannedPackUpdateAction action) =>
        action switch
        {
            CreateManagedFileUpdateAction =>
                $"[green]+[/] Create  {Markup.Escape(action.TargetPathRelativeToProject)}",
            CopyManagedFileUpdateAction =>
                $"[cyan]>[/] Copy    {Markup.Escape(action.TargetPathRelativeToProject)}",
            BackupAndCopyManagedFileUpdateAction backupAndCopy =>
                $"[yellow]![/] Replace {Markup.Escape(action.TargetPathRelativeToProject)}  [grey](backup: {Markup.Escape(backupAndCopy.BackupPath)})[/]",
            MergeLinesManagedFileUpdateAction =>
                $"[yellow]~[/] Merge   {Markup.Escape(action.TargetPathRelativeToProject)} [grey](lines)[/]",
            MergeSectionManagedFileUpdateAction =>
                $"[yellow]~[/] Merge   {Markup.Escape(action.TargetPathRelativeToProject)} [grey](section)[/]",
            MergeJsonManagedFileUpdateAction =>
                $"[yellow]~[/] Merge   {Markup.Escape(action.TargetPathRelativeToProject)} [grey](JSON)[/]",
            SkipManagedFileUpdateAction =>
                $"[grey]=[/] Skip    {Markup.Escape(action.TargetPathRelativeToProject)}",
            DeleteManagedFileUpdateAction deleteAction when deleteAction.WasModifiedAtPlanning =>
                $"[red]-[/] Delete  {Markup.Escape(action.TargetPathRelativeToProject)} [yellow](locally modified; --remove-modified)[/]",
            DeleteManagedFileUpdateAction =>
                $"[red]-[/] Delete  {Markup.Escape(action.TargetPathRelativeToProject)}",
            PreserveManagedFileUpdateAction =>
                $"[yellow]=[/] Preserve {Markup.Escape(action.TargetPathRelativeToProject)} [grey](locally modified)[/]",
            _ => throw new ArgumentOutOfRangeException(
                nameof(action),
                action.GetType().Name,
                "Unsupported planned pack update action."
            ),
        };

    private static List<string> FormatLifecycle(LifecycleDryRunPlan? lifecycle)
    {
        if (lifecycle is null)
        {
            return [];
        }

        var lines = new List<string> { $"[magenta]>[/] Scripts    {lifecycle.ScriptMode.Value}" };
        lines.AddRange(
            lifecycle.PreMutation.SelectMany(hook => FormatHook("Pre-hook ", hook, lifecycle))
        );
        lines.AddRange(
            lifecycle.PostMutation.SelectMany(hook => FormatHook("Post-hook", hook, lifecycle))
        );
        lines.AddRange(
            LifecycleHookPreview
                .GetSuppressedEvents(lifecycle)
                .Select(suppressed =>
                    $"[grey]-[/] Suppressed  {Markup.Escape(suppressed.PackId)}@{Markup.Escape(suppressed.Version)} {Markup.Escape(string.Join(", ", suppressed.Events))}"
                )
        );

        return lines;
    }

    private static IEnumerable<string> FormatHook(
        string phase,
        LifecycleHookInvocation hook,
        LifecycleDryRunPlan lifecycle
    )
    {
        yield return $"[magenta]>[/] {phase}  {Markup.Escape(hook.Pack.Manifest.Id)}@{Markup.Escape(hook.Pack.Manifest.Version)}";
        if (hook.Instruction is { } instruction)
        {
            yield return $"    Instruction  {Markup.Escape(instruction.PackedFile.RelativePath)}";
            yield return $"    Templating   {(instruction.Templating ? "enabled" : "disabled")}";
            yield return $"    Steps        {instruction.Document.Steps.Count}";
        }
        else
        {
            yield return $"    Script       {GetConsentStatus(lifecycle, hook)}";
        }

        if (LifecycleHookPreview.GetConditionState(lifecycle, hook) is { } condition)
        {
            var result = condition switch
            {
                LifecycleHookConditionState.Met => "true",
                LifecycleHookConditionState.NotMet => "false",
                _ => "runtime-dependent",
            };
            yield return $"    Condition    {Markup.Escape(hook.Script.Condition ?? string.Empty)} ({result})";
        }
    }

    private static string GetConsentStatus(
        LifecycleDryRunPlan lifecycle,
        LifecycleHookInvocation hook
    ) =>
        LifecycleHookPreview.GetDisposition(lifecycle, hook) switch
        {
            LifecycleHookDisposition.Blocked =>
                $"blocked (policy: {string.Join(", ", (lifecycle.ScriptDenialScopes ?? []).Select(ScriptDenialOriginFormatter.Format))})",
            LifecycleHookDisposition.Skipped => "skipped (--scripts skip)",
            LifecycleHookDisposition.Allowed when lifecycle.ScriptMode == ScriptExecutionMode.Run =>
                "allowed (--scripts run)",
            LifecycleHookDisposition.Allowed =>
                $"allowed (trust: {string.Join(", ", LifecycleHookPreview.GetTrustScopes(lifecycle, hook).Select(TrustOutputFormatter.FormatScope))})",
            _ => "confirmation required",
        };
}
