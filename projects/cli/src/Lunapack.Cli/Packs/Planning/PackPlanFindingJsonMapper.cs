using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Policy;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Maps policy findings and the rejection of a plan. Messages are fixed texts, because the
/// detailed messages on standard error can contain paths, locations, and values.
/// </summary>
internal static class PackPlanFindingJsonMapper
{
    private const string Command = "plan";
    private const string Workspace = "workspace";

    /// <param name="requestedId">The requested pack, or null when all packs are updated.</param>
    /// <param name="sourceSwitch">The planned change of the pack's own source, if any.</param>
    public static IReadOnlyList<CliJsonFinding> Map(
        PackPlanTrace trace,
        string? requestedId,
        PackPlanFailure? failure,
        CliJsonPackPlanResult.Source? sourceSwitch,
        bool areHooksUnavailable
    )
    {
        var policy = ProjectPolicyEvaluation.Combine([
            .. trace.PolicyEvaluations,
            failure?.Rejection?.Policy ?? ProjectPolicyEvaluation.Empty,
        ]);
        var findings = policy
            .Findings.Select(MapPolicyFinding)
            .OrderBy(finding => finding.Code, StringComparer.Ordinal)
            .ThenBy(finding => finding.Origin, StringComparer.Ordinal)
            .ToList();
        if (failure is not null && failure.Rejection?.Kind != PackPlanRejectionKind.PolicyDenied)
        {
            findings.Add(MapRejection(failure.Rejection, requestedId));
        }

        if (sourceSwitch is not null)
        {
            findings.Add(
                new CliJsonFinding(
                    "plan.source.switch-confirmation-required",
                    "warning",
                    new CliJsonFinding.SubjectInfo(
                        "source",
                        sourceSwitch.Name,
                        sourceSwitch.PackId
                    ),
                    "The pack would switch to another source. The command asks for confirmation in a terminal and fails without one. No option confirms the switch.",
                    Disposition: CliJsonDisposition.ReportOnly
                )
            );
        }

        if (areHooksUnavailable)
        {
            findings.Add(
                new CliJsonFinding(
                    "plan.hooks.unavailable",
                    "warning",
                    CreateSubject("pack", requestedId),
                    "The installed release cannot be loaded, so its uninstall hooks are unknown and would not run.",
                    Disposition: CliJsonDisposition.ReportOnly
                )
            );
        }

        return findings;
    }

    // The canonical subject of a source rule contains the location of the source, so a plan names
    // its origin instead. The other kind keeps consumers from comparing it with a waiver subject.
    private static CliJsonFinding MapPolicyFinding(ProjectPolicyFinding finding) =>
        ProjectPolicyJsonMapper.MapFinding(
            finding,
            Command,
            string.Equals(
                finding.Rule,
                ProjectPolicy.RuleCodes.ScriptModeNotAllowed,
                StringComparison.Ordinal
            )
                ? ProjectPolicyJsonMapper.CreateSubject(finding)
                : new CliJsonFinding.SubjectInfo("policy-origin", finding.Origin)
        );

    private static CliJsonFinding MapRejection(PackPlanRejection? rejection, string? requestedId)
    {
        var (code, subjectKind, message) = Describe(rejection?.Kind);
        return new CliJsonFinding(
            code,
            "error",
            rejection?.Subject is { } subject ? CreateSubject(subjectKind, subject)
                : string.Equals(subjectKind, Workspace, StringComparison.Ordinal)
                    ? CreateSubject(subjectKind, null)
                : CreateSubject("pack", requestedId),
            message,
            Disposition: CliJsonDisposition.Blocking,
            Origin: rejection?.Owner is { } owner ? CliJsonOwner.Create(owner).FormatOrigin() : null
        );
    }

    private static CliJsonFinding.SubjectInfo CreateSubject(string kind, string? id) =>
        id is null || string.Equals(kind, Workspace, StringComparison.Ordinal)
            ? new(Workspace, Workspace)
        : string.Equals(kind, "file", StringComparison.Ordinal) ? new(kind, id, Path: id)
        : new(kind, id);

    internal static (string Code, string SubjectKind, string Message) Describe(
        PackPlanRejectionKind? kind
    ) =>
        kind switch
        {
            null => (
                "plan.rejected",
                "pack",
                "The command would fail. Standard error has details."
            ),
            PackPlanRejectionKind.UnmanagedTarget => (
                "plan.conflict.unmanaged-target",
                "file",
                "The target exists and is not managed by LunaPack."
            ),
            PackPlanRejectionKind.ModifiedTarget => (
                "plan.conflict.modified-target",
                "file",
                "The target to remove was modified."
            ),
            PackPlanRejectionKind.OwnedTarget => (
                "plan.conflict.owned-target",
                "file",
                "The target is managed by another pack or link."
            ),
            PackPlanRejectionKind.ExistingTarget => (
                "plan.conflict.target-exists",
                "file",
                "The target exists and its strategy does not replace it."
            ),
            PackPlanRejectionKind.FailedMerge => (
                "plan.conflict.merge-failed",
                "file",
                "The pack content cannot be merged into the target."
            ),
            PackPlanRejectionKind.SourceIdentifierConflict => (
                "plan.source.identifier-conflict",
                "source",
                "The name of the new external source is already in use."
            ),
            PackPlanRejectionKind.SourceApprovalRequired => (
                "plan.source.approval-required",
                "source",
                "The new external source needs approval. Use --accept-sources to approve it."
            ),
            PackPlanRejectionKind.SourceDrift => (
                "plan.source.drift",
                "source",
                "The configured source does not match the source recorded in the lock file."
            ),
            PackPlanRejectionKind.ParameterRequired => (
                "plan.parameter.required",
                "parameter",
                "The required parameter has no value. Use --parameter to set it."
            ),
            PackPlanRejectionKind.HiddenCharacters => (
                "plan.content.hidden-characters",
                "file",
                "The content contains hidden characters. Use --allow-hidden-characters after a review."
            ),
            PackPlanRejectionKind.InvalidState => (
                "plan.state.invalid",
                Workspace,
                "The resulting project state cannot be saved. Standard error has details."
            ),
            _ => DescribePack(kind.Value),
        };

    private static (string Code, string SubjectKind, string Message) DescribePack(
        PackPlanRejectionKind kind
    ) =>
        kind switch
        {
            PackPlanRejectionKind.PackAlreadyInstalled => (
                "plan.pack.already-installed",
                "pack",
                "The pack is already installed."
            ),
            PackPlanRejectionKind.PackNotInstalled => (
                "plan.pack.not-installed",
                "pack",
                "The pack is not installed."
            ),
            PackPlanRejectionKind.PackVersionConflict => (
                "plan.pack.version-conflict",
                "pack",
                "Another version of the pack is installed."
            ),
            PackPlanRejectionKind.PackUnavailable => (
                "plan.pack.unavailable",
                "pack",
                "The pack, or a pack that it requires, is not available from the configured sources."
            ),
            PackPlanRejectionKind.PackNotDirectlyInstallable => (
                "plan.pack.not-directly-installable",
                "pack",
                "The pack can only be installed through another pack that requires it."
            ),
            // Its policy findings are the rejection.
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
}
