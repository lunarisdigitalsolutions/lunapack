using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Policy;

namespace Lunapack.Cli.Audit;

internal static class StrictAuditJsonMapper
{
    public static CliJsonStrictAuditResult MapResult(
        StrictAuditEvaluation evaluation,
        IReadOnlyList<CliJsonFinding> findings
    ) =>
        new(
            "strict",
            evaluation.ViolationCount == 0 ? "clean" : "violations",
            // Policy is always evaluated completely; only the file scan can stop early.
            new CliJsonPolicy(evaluation.PolicyEnforcement, Complete: true),
            new CliJsonStrictAuditResult.IntegrityInfo(
                evaluation.FailFast,
                evaluation.Integrity.IsComplete,
                evaluation.Integrity.TargetsRecorded,
                evaluation.Integrity.Targets.Count,
                [.. evaluation.Integrity.Targets.Select(MapTarget)]
            ),
            new CliJsonStrictAuditResult.DispositionCounts(
                CountDisposition(findings, CliJsonDisposition.Blocking),
                CountDisposition(findings, CliJsonDisposition.ReportOnly),
                CountDisposition(findings, CliJsonDisposition.Waived)
            )
        );

    public static IReadOnlyList<CliJsonFinding> MapFindings(StrictAuditEvaluation evaluation) =>
        [
            .. evaluation.Policy.Findings.Select(finding =>
                ProjectPolicyJsonMapper.MapFinding(
                    finding,
                    "audit",
                    ProjectPolicyJsonMapper.CreateSubject(finding)
                )
            ),
            .. evaluation
                .Integrity.Targets.Where(target => target.IsViolation)
                .Select(MapIntegrityFinding),
        ];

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
            Disposition: CliJsonDisposition.Blocking,
            Origin: CliJsonOwner.Create(target.Owner).FormatOrigin()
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
            CliJsonOwner.Create(target.Owner),
            target.TargetPath,
            target.Status switch
            {
                ManagedFileIntegrityStatus.Current => "current",
                ManagedFileIntegrityStatus.Missing => "missing",
                ManagedFileIntegrityStatus.Modified => "modified",
                _ => throw new ArgumentOutOfRangeException(nameof(target)),
            }
        );

    private static int CountDisposition(
        IReadOnlyList<CliJsonFinding> findings,
        string disposition
    ) =>
        findings.Count(finding =>
            string.Equals(finding.Disposition, disposition, StringComparison.Ordinal)
        );
}
