using System.Text.Json;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Audit;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Policy;

namespace Lunapack.Cli.UnitTests.Audit;

public sealed class StrictAuditJsonMapperTests
{
    private static readonly ManagedRootOwner _pack = new(ManagedRootKind.Pack, "example", "1.0.0");
    private static readonly ManagedRootOwner _link = new(ManagedRootKind.Link, "linked");

    [Test]
    public async Task MapFindings_WhenEveryDispositionOccurs_KeepsEvaluationOrder()
    {
        var evaluation = CreateEvaluation(
            [
                CreatePolicyFinding("source-denied", "warning"),
                CreatePolicyFinding(
                    "git-commit-pin-required",
                    "info",
                    new ProjectPolicy.Waiver { Reason = "Migration", ExpiresOn = "2099-01-01" }
                ),
                CreatePolicyFinding("source-not-allowed", "error"),
            ],
            [
                new(_pack, "current.txt", ManagedFileIntegrityStatus.Current),
                new(_pack, "z.txt", ManagedFileIntegrityStatus.Modified),
                new(_link, "a.txt", ManagedFileIntegrityStatus.Missing),
            ]
        );

        var findings = StrictAuditJsonMapper.MapFindings(evaluation);

        await Assert
            .That(
                string.Join(
                    '\n',
                    findings.Select(finding =>
                        $"{finding.Code} {finding.Severity} {finding.Disposition} {finding.Origin}"
                    )
                )
            )
            .IsEqualTo(
                string.Join(
                    '\n',
                    "audit.policy.source-denied warning report-only source catalog",
                    "audit.policy.git-commit-pin-required info waived source catalog",
                    "audit.policy.source-not-allowed error blocking source catalog",
                    "audit.strict.target-modified error blocking pack example@1.0.0",
                    "audit.strict.target-missing error blocking link linked"
                )
            );
        await Assert.That(findings[0].Waiver).IsNull();
        await Assert
            .That(findings[1].Waiver)
            .IsEqualTo(new CliJsonFinding.WaiverInfo("Migration", "2099-01-01"));
        await Assert.That(findings[1].Message).DoesNotContain("Migration");
        await Assert
            .That(findings[3].Subject)
            .IsEqualTo(new CliJsonFinding.SubjectInfo("managed-file", "z.txt", "example", "z.txt"));
        await Assert
            .That(findings[4].Subject)
            .IsEqualTo(new CliJsonFinding.SubjectInfo("link-file", "linked", null, "a.txt"));
    }

    [Test]
    public async Task MapFindings_WhenOwnersShareTarget_ReportsDistinctSubjects()
    {
        var evaluation = CreateEvaluation(
            [],
            [
                new(_pack, "shared.txt", ManagedFileIntegrityStatus.Modified),
                new(
                    new ManagedRootOwner(ManagedRootKind.Pack, "other", "1.0.0"),
                    "shared.txt",
                    ManagedFileIntegrityStatus.Modified
                ),
                new(_link, "shared.txt", ManagedFileIntegrityStatus.Modified),
                new(
                    new ManagedRootOwner(ManagedRootKind.Link, "second"),
                    "shared.txt",
                    ManagedFileIntegrityStatus.Modified
                ),
            ]
        );

        var findings = StrictAuditJsonMapper.MapFindings(evaluation);

        await Assert
            .That(
                findings.All(finding =>
                    string.Equals(
                        finding.Code,
                        "audit.strict.target-modified",
                        StringComparison.Ordinal
                    )
                )
            )
            .IsTrue();
        await Assert
            .That(findings.Select(finding => finding.Subject))
            .IsEquivalentTo([
                new CliJsonFinding.SubjectInfo(
                    "managed-file",
                    "shared.txt",
                    "example",
                    "shared.txt"
                ),
                new CliJsonFinding.SubjectInfo("managed-file", "shared.txt", "other", "shared.txt"),
                new CliJsonFinding.SubjectInfo("link-file", "linked", null, "shared.txt"),
                new CliJsonFinding.SubjectInfo("link-file", "second", null, "shared.txt"),
            ]);
    }

    [Test]
    public async Task MapResult_WhenFindingsAreMixed_CountsMatchFindings()
    {
        var evaluation = CreateEvaluation(
            [
                CreatePolicyFinding("source-denied", "warning"),
                CreatePolicyFinding("source-not-allowed", "error"),
            ],
            [new(_pack, "pack.txt", ManagedFileIntegrityStatus.Missing)],
            recorded: 3
        );
        var findings = StrictAuditJsonMapper.MapFindings(evaluation);

        var result = StrictAuditJsonMapper.MapResult(evaluation, findings);

        await Assert.That(result.Outcome).IsEqualTo("violations");
        await Assert
            .That(result.Counts)
            .IsEqualTo(new CliJsonStrictAuditResult.DispositionCounts(2, 1, 0));
        await Assert.That(result.Counts.Blocking).IsEqualTo(evaluation.ViolationCount);
        await Assert.That(result.Integrity.Complete).IsFalse();
        await Assert.That(result.Integrity.TargetsRecorded).IsEqualTo(3);
        await Assert.That(result.Integrity.TargetsInspected).IsEqualTo(1);
        await Assert.That(result.Policy.Complete).IsTrue();
        await Assert
            .That(CliJsonSummary.FromFindings(findings))
            .IsEqualTo(new CliJsonSummary(3, new CliJsonSummary.SeverityCounts(0, 1, 2)));
    }

    [Test]
    public async Task MapResult_WhenNothingBlocks_IsClean()
    {
        var evaluation = CreateEvaluation(
            [CreatePolicyFinding("source-denied", "warning")],
            [new(_pack, "pack.txt", ManagedFileIntegrityStatus.Current)]
        );

        var result = StrictAuditJsonMapper.MapResult(
            evaluation,
            StrictAuditJsonMapper.MapFindings(evaluation)
        );

        await Assert.That(result.Outcome).IsEqualTo("clean");
        await Assert.That(result.Integrity.Complete).IsTrue();
        await Assert.That(result.Integrity.Targets[0].Status).IsEqualTo("current");
    }

    [Test]
    public async Task WriteAudit_WhenStrictFieldsAreUnset_OmitsThem()
    {
        using var output = new StringWriter();
        CliJsonFinding[] findings =
        [
            new(
                "audit.link-file.missing-target",
                "warning",
                new CliJsonFinding.SubjectInfo("link-file", "linked", Path: "a.txt"),
                "Missing."
            ),
        ];

        CliJsonWriter.WriteAudit(
            output,
            new CliJsonAuditResult([], [], [], []),
            findings,
            CliJsonSummary.FromFindings(findings)
        );

        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(
                document
                    .RootElement.GetProperty("findings")[0]
                    .EnumerateObject()
                    .Select(property => property.Name)
            )
            .IsEquivalentTo(["code", "severity", "subject", "message"]);
    }

    private static StrictAuditEvaluation CreateEvaluation(
        IReadOnlyList<ProjectPolicyFinding> findings,
        IReadOnlyList<ManagedFileIntegrityResult> targets,
        int? recorded = null
    ) =>
        new(
            ProjectPolicy.EnforcementModes.Block,
            new ProjectPolicyEvaluation(ProjectPolicy.EnforcementModes.Block, findings),
            new ManagedFileScanResult(targets, recorded ?? targets.Count),
            FailFast: recorded is not null
        );

    private static ProjectPolicyFinding CreatePolicyFinding(
        string rule,
        string severity,
        ProjectPolicy.Waiver? waiver = null
    ) => new(rule, severity, "local:catalog", "source catalog", "The source is reported", waiver);
}
