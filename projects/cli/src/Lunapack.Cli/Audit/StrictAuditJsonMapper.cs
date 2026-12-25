using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Policy;

namespace Lunapack.Cli.Audit;

internal static class StrictAuditJsonMapper
{
    private const string Blocking = "blocking";
    private const string ReportOnly = "report-only";
    private const string Waived = "waived";

    public static CliJsonStrictAuditResult MapResult(
        StrictAuditEvaluation evaluation,
        IReadOnlyList<CliJsonFinding> findings
    ) =>
        new(
            "strict",
            evaluation.ViolationCount == 0 ? "clean" : "violations",
            // Policy is always evaluated completely; only the file scan can stop early.
            new CliJsonStrictAuditResult.PolicyInfo(evaluation.PolicyEnforcement, Complete: true),
            new CliJsonStrictAuditResult.IntegrityInfo(
                evaluation.FailFast,
                evaluation.Integrity.IsComplete,
                evaluation.Integrity.TargetsRecorded,
                evaluation.Integrity.Targets.Count,
                [.. evaluation.Integrity.Targets.Select(MapTarget)]
            ),
            new CliJsonStrictAuditResult.DispositionCounts(
                CountDisposition(findings, Blocking),
                CountDisposition(findings, ReportOnly),
                CountDisposition(findings, Waived)
            )
        );

    public static IReadOnlyList<CliJsonFinding> MapFindings(StrictAuditEvaluation evaluation) =>
        [
            .. evaluation.Policy.Findings.Select(MapPolicyFinding),
            .. evaluation
                .Integrity.Targets.Where(target => target.IsViolation)
                .Select(MapIntegrityFinding),
        ];

    private static CliJsonFinding MapPolicyFinding(ProjectPolicyFinding finding) =>
        new(
            $"audit.policy.{finding.Rule}",
            finding.Severity,
            new CliJsonFinding.SubjectInfo("policy-subject", finding.Subject),
            $"{finding.Message}.",
            Disposition: finding.IsWaived ? Waived
                : finding.IsBlocking ? Blocking
                : ReportOnly,
            Origin: finding.Origin,
            Waiver: finding.Waiver is { } waiver
                ? new CliJsonFinding.WaiverInfo(waiver.Reason, waiver.ExpiresOn)
                : null
        );

    private static CliJsonFinding MapIntegrityFinding(ManagedFileIntegrityResult target)
    {
        var (code, description) = target.Status switch
        {
            ManagedFileIntegrityStatus.Missing => ("audit.strict.target-missing", "is missing"),
            ManagedFileIntegrityStatus.Modified => (
                "audit.strict.target-modified",
                "differs from its locked digest"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        return new CliJsonFinding(
            code,
            "error",
            MapSubject(target),
            $"Managed target '{target.TargetPath}' of {AuditOutputFormatter.Format(target.Owner)} {description}.",
            Disposition: Blocking,
            Origin: FormatOrigin(target.Owner)
        );
    }

    // Several owners can record the same target, so the subject must name the owner.
    // A lock file holds one version per pack ID, so the ID is sufficient for packs.
    private static CliJsonFinding.SubjectInfo MapSubject(ManagedFileIntegrityResult target) =>
        target.Owner.Kind switch
        {
            ManagedRootKind.Pack => new(
                "managed-file",
                target.TargetPath,
                target.Owner.Name,
                target.TargetPath
            ),
            ManagedRootKind.Link => new("link-file", target.Owner.Name, Path: target.TargetPath),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };

    private static CliJsonStrictAuditResult.Target MapTarget(ManagedFileIntegrityResult target) =>
        new(
            new CliJsonStrictAuditResult.TargetOwner(
                MapOwnerKind(target.Owner.Kind),
                target.Owner.Name,
                target.Owner.Version
            ),
            target.TargetPath,
            target.Status switch
            {
                ManagedFileIntegrityStatus.Current => "current",
                ManagedFileIntegrityStatus.Missing => "missing",
                ManagedFileIntegrityStatus.Modified => "modified",
                _ => throw new ArgumentOutOfRangeException(nameof(target)),
            }
        );

    // Uses the form that policy findings use for locked packs and links.
    private static string FormatOrigin(ManagedRootOwner owner) =>
        owner.Version is null
            ? $"{MapOwnerKind(owner.Kind)} {owner.Name}"
            : $"{MapOwnerKind(owner.Kind)} {owner.Name}@{owner.Version}";

    private static string MapOwnerKind(ManagedRootKind kind) =>
        kind switch
        {
            ManagedRootKind.Pack => "pack",
            ManagedRootKind.Link => "link",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private static int CountDisposition(
        IReadOnlyList<CliJsonFinding> findings,
        string disposition
    ) =>
        findings.Count(finding =>
            string.Equals(finding.Disposition, disposition, StringComparison.Ordinal)
        );
}
