using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.UnitTests.Policy;

public sealed class ProjectPolicyEvaluatorTests
{
    [Test]
    public async Task Scenario_NoncanonicalWaiverSubject_IsInvalid()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Policy = new ProjectPolicy
            {
                Version = 1,
                Waivers =
                [
                    new ProjectPolicy.Waiver
                    {
                        Rule = ProjectPolicy.RuleCodes.SourceDenied,
                        Subject = "upstream",
                        Reason = "Migration",
                        ExpiresOn = "2027-01-31",
                    },
                    new ProjectPolicy.Waiver
                    {
                        Rule = ProjectPolicy.RuleCodes.GitCommitPinRequired,
                        Subject = "git:github.com/example/packs@main",
                        Reason = "Missing path delimiter",
                        ExpiresOn = "2027-01-31",
                    },
                    new ProjectPolicy.Waiver
                    {
                        Rule = ProjectPolicy.RuleCodes.SourceDenied,
                        Subject = "git:https://github.com/example/packs#/",
                        Reason = "URL spelling is not canonical",
                        ExpiresOn = "2027-01-31",
                    },
                ],
            },
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert
            .That(issues)
            .Contains(item => item.Contains("waivers", StringComparison.Ordinal));
    }

    [Test]
    public async Task Scenario_NoPolicy_PreservesExistingBehavior()
    {
        var configuration = CreateConfiguration(
            policy: null,
            source: new ProjectConfiguration.GitSource
            {
                Name = "upstream",
                Url = "https://github.com/example/packs.git",
                Ref = "refs/heads/main",
            }
        );

        var evaluation = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration, ScriptExecutionMode.Run)
            .RequireValue();

        await Assert.That(evaluation.Findings).IsEmpty();
        await Assert.That(evaluation.HasBlockingFindings).IsFalse();
    }

    [Test]
    public async Task Scenario_LocalSelectorPath_MatchesCanonicalLocation()
    {
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny =
                    [
                        new ProjectPolicy.SourceSelector { Type = "local", Path = @"packs\shared" },
                    ],
                },
            },
            new ProjectConfiguration.LocalSource { Name = "renamed", Path = "packs/shared" }
        );

        var finding = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration)
            .RequireValue()
            .Findings.Single();

        await Assert.That(finding.Rule).IsEqualTo(ProjectPolicy.RuleCodes.SourceDenied);
        await Assert.That(finding.Subject).IsEqualTo("local:packs/shared");
    }

    [Test]
    public async Task Scenario_LocalSourceDotSegments_CollapseBeforeMatching()
    {
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny =
                    [
                        new ProjectPolicy.SourceSelector { Type = "local", Path = "packs/shared" },
                    ],
                },
            },
            new ProjectConfiguration.LocalSource { Name = "local", Path = "packs/./shared" }
        );

        var finding = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration)
            .RequireValue()
            .Findings.Single();

        await Assert.That(finding.Subject).IsEqualTo("local:packs/shared");
    }

    [Test]
    public async Task Scenario_EquivalentGitIdentityAndPath_MatchesDenySelector()
    {
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Sources = new ProjectPolicy.SourceRules
                {
                    Allow =
                    [
                        new ProjectPolicy.SourceSelector
                        {
                            Type = "git",
                            Url = "https://github.com/example/packs.git",
                            Path = "standards/shared",
                        },
                    ],
                    Deny =
                    [
                        new ProjectPolicy.SourceSelector
                        {
                            Type = "git",
                            Url = "git@github.com:example/packs.git",
                            Path = "standards\\shared",
                        },
                    ],
                },
            },
            new ProjectConfiguration.GitSource
            {
                Name = "renamed-source",
                Url = "https://GITHUB.com/Example/Packs.git/",
                Ref = "refs/heads/main",
                Path = "standards/shared",
            }
        );

        var evaluation = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration)
            .RequireValue();

        await Assert.That(evaluation.Findings).HasSingleItem();
        await Assert
            .That(evaluation.Findings.Single().Rule)
            .IsEqualTo(ProjectPolicy.RuleCodes.SourceDenied);
        await Assert.That(evaluation.HasBlockingFindings).IsTrue();
    }

    [Test]
    public async Task Scenario_EquivalentOciRegistryIdentity_MatchesSelector()
    {
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny =
                    [
                        new ProjectPolicy.SourceSelector
                        {
                            Type = "oci",
                            Url = "https://registry.example.test/engineering/packs",
                        },
                    ],
                },
            },
            new ProjectConfiguration.OciSource
            {
                Name = "renamed-registry",
                Url = "HTTPS://Registry.Example.TEST:443",
                Path = "engineering/packs",
            }
        );

        var finding = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration)
            .RequireValue()
            .Findings.Single();

        await Assert.That(finding.Rule).IsEqualTo(ProjectPolicy.RuleCodes.SourceDenied);
        await Assert
            .That(finding.Subject)
            .IsEqualTo("oci:https://registry.example.test#engineering/packs");
    }

    [Test]
    public async Task Scenario_EmptyAllowList_RejectsEverySource()
    {
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Sources = new ProjectPolicy.SourceRules { Allow = [] },
            },
            new ProjectConfiguration.LocalSource { Name = "local", Path = "packs" }
        );

        var evaluation = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration)
            .RequireValue();

        await Assert.That(evaluation.Findings).HasSingleItem();
        await Assert
            .That(evaluation.Findings.Single().Rule)
            .IsEqualTo(ProjectPolicy.RuleCodes.SourceNotAllowed);
    }

    [Test]
    [Arguments("0123456789abcdef0123456789abcdef01234567", true)]
    [Arguments("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [Arguments("refs/heads/main", false)]
    [Arguments(null, false)]
    public async Task Scenario_GitPinPolicy_RequiresConfiguredCommit(
        string? reference,
        bool isAllowed
    )
    {
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Git = new ProjectPolicy.GitRules { RequireCommitPin = true },
            },
            new ProjectConfiguration.GitSource
            {
                Name = "upstream",
                Url = "https://github.com/example/packs.git",
                Ref = reference,
            }
        );

        var findings = new ProjectPolicyEvaluator()
            .EvaluateConfiguration(configuration)
            .RequireValue()
            .Findings;

        await Assert
            .That(
                findings.Any(finding =>
                    string.Equals(
                        finding.Rule,
                        ProjectPolicy.RuleCodes.GitCommitPinRequired,
                        StringComparison.Ordinal
                    )
                )
            )
            .IsEqualTo(!isAllowed);
    }

    [Test]
    public async Task Scenario_ReportAndBlockModes_PreserveFindingIdentity()
    {
        var source = new ProjectConfiguration.GitSource
        {
            Name = "upstream",
            Url = "https://github.com/example/packs.git",
            Ref = "refs/heads/main",
        };
        var reportConfiguration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Scripts = new ProjectPolicy.ScriptRules { AllowedModes = ["prompt"] },
            },
            source
        );
        var blockConfiguration = reportConfiguration with
        {
            Policy = reportConfiguration.Policy.RequireNotNull() with
            {
                Enforcement = ProjectPolicy.EnforcementModes.Block,
            },
        };
        var evaluator = new ProjectPolicyEvaluator();

        var report = evaluator
            .EvaluateConfiguration(reportConfiguration, ScriptExecutionMode.Run)
            .RequireValue()
            .Findings.Single();
        var block = evaluator
            .EvaluateConfiguration(blockConfiguration, ScriptExecutionMode.Run)
            .RequireValue()
            .Findings.Single();

        await Assert.That(report.Rule).IsEqualTo(block.Rule);
        await Assert.That(report.Subject).IsEqualTo(block.Subject);
        await Assert.That(report.Severity).IsEqualTo("warning");
        await Assert.That(block.Severity).IsEqualTo("error");
    }

    [Test]
    public async Task Scenario_ExactWaiver_ActiveThroughExpirationDate()
    {
        const string subject = "git:github.com/example/packs#/";
        var policy = new ProjectPolicy
        {
            Version = 1,
            Enforcement = ProjectPolicy.EnforcementModes.Block,
            Sources = new ProjectPolicy.SourceRules
            {
                Deny = [new ProjectPolicy.SourceSelector { Type = "git" }],
            },
            Waivers =
            [
                new ProjectPolicy.Waiver
                {
                    Rule = ProjectPolicy.RuleCodes.SourceDenied,
                    Subject = subject,
                    Reason = "Temporary migration",
                    ExpiresOn = "2026-11-30",
                },
            ],
        };
        var configuration = CreateConfiguration(
            policy,
            new ProjectConfiguration.GitSource
            {
                Name = "upstream",
                Url = "https://github.com/example/packs.git",
            }
        );
        var evaluator = new ProjectPolicyEvaluator(
            new FixedTimeProvider(new DateTimeOffset(2026, 11, 30, 23, 59, 0, TimeSpan.Zero))
        );

        var finding = evaluator
            .EvaluateConfiguration(configuration)
            .RequireValue()
            .Findings.Single();

        await Assert.That(finding.IsWaived).IsTrue();
        await Assert.That(finding.IsBlocking).IsFalse();
        await Assert.That(finding.Severity).IsEqualTo("info");
        await Assert.That(finding.Waiver?.Reason).IsEqualTo("Temporary migration");
    }

    [Test]
    public async Task Scenario_ExpiredWaiver_DoesNotSuppressFinding()
    {
        const string subject = "git:github.com/example/packs#/";
        var configuration = CreateConfiguration(
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny = [new ProjectPolicy.SourceSelector { Type = "git" }],
                },
                Waivers =
                [
                    new ProjectPolicy.Waiver
                    {
                        Rule = ProjectPolicy.RuleCodes.SourceDenied,
                        Subject = subject,
                        Reason = "Expired",
                        ExpiresOn = "2026-11-29",
                    },
                ],
            },
            new ProjectConfiguration.GitSource
            {
                Name = "upstream",
                Url = "https://github.com/example/packs.git",
            }
        );
        var evaluator = new ProjectPolicyEvaluator(
            new FixedTimeProvider(new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero))
        );

        var evaluation = evaluator.EvaluateConfiguration(configuration).RequireValue();

        await Assert.That(evaluation.HasBlockingFindings).IsTrue();
        await Assert.That(evaluation.Findings.Single().IsWaived).IsFalse();
    }

    [Test]
    public async Task Scenario_RepeatedSourceSubject_ProducesOneFinding()
    {
        var policy = new ProjectPolicy
        {
            Version = 1,
            Sources = new ProjectPolicy.SourceRules
            {
                Deny = [new ProjectPolicy.SourceSelector { Type = "git" }],
            },
        };
        var first = ProjectPolicySource
            .Create(
                new ProjectConfiguration.GitSource
                {
                    Name = "first",
                    Url = "https://github.com/example/packs.git",
                },
                "first origin"
            )
            .RequireValue();
        var second = ProjectPolicySource
            .Create(
                new ProjectConfiguration.GitSource
                {
                    Name = "second",
                    Url = "git@github.com:example/packs.git",
                },
                "second origin"
            )
            .RequireValue();

        var findings = new ProjectPolicyEvaluator()
            .Evaluate(policy, [second, first])
            .RequireValue()
            .Findings;

        await Assert.That(findings).HasSingleItem();
        await Assert.That(findings.Single().Origin).IsEqualTo("first origin");
    }

    [Test]
    public async Task Scenario_ExternalFingerprint_PreservesNormalizedLocationAndRef()
    {
        var source = ProjectPolicySource
            .CreateFromExternalFingerprint(
                "git:github.com/example/packs@refs/heads/main#/assets",
                "refs/heads/main",
                "external alias"
            )
            .RequireValue();

        var evaluation = new ProjectPolicyEvaluator()
            .Evaluate(
                new ProjectPolicy
                {
                    Version = 1,
                    Git = new ProjectPolicy.GitRules { RequireCommitPin = true },
                },
                [source]
            )
            .RequireValue();

        await Assert.That(source.LocationSubject).IsEqualTo("git:github.com/example/packs#/assets");
        await Assert.That(evaluation.Findings.Single().Subject).IsEqualTo(source.LocationSubject);
    }

    [Test]
    public async Task Scenario_GitPinWaiver_RemainsStableAfterRefCanonicalization()
    {
        var policy = new ProjectPolicy
        {
            Version = 1,
            Enforcement = ProjectPolicy.EnforcementModes.Block,
            Git = new ProjectPolicy.GitRules { RequireCommitPin = true },
            Waivers =
            [
                new ProjectPolicy.Waiver
                {
                    Rule = ProjectPolicy.RuleCodes.GitCommitPinRequired,
                    Subject = "git:github.com/example/packs#/",
                    Reason = "Temporary branch migration",
                    ExpiresOn = "2099-01-01",
                },
            ],
        };
        var declared = ProjectPolicySource
            .Create(
                new ProjectConfiguration.GitSource
                {
                    Name = "declared",
                    Url = "https://github.com/example/packs.git",
                    Ref = "main",
                },
                "declared external source"
            )
            .RequireValue();
        var canonical = ProjectPolicySource
            .Create(
                new ProjectConfiguration.GitSource
                {
                    Name = "canonical",
                    Url = "git@github.com:example/packs.git",
                    Ref = "refs/heads/main",
                },
                "canonical external source"
            )
            .RequireValue();

        var declaredFinding = new ProjectPolicyEvaluator()
            .Evaluate(policy, [declared])
            .RequireValue()
            .Findings.Single();
        var canonicalFinding = new ProjectPolicyEvaluator()
            .Evaluate(policy, [canonical])
            .RequireValue()
            .Findings.Single();

        await Assert.That(declaredFinding.Subject).IsEqualTo(canonicalFinding.Subject);
        await Assert.That(declaredFinding.IsWaived).IsTrue();
        await Assert.That(canonicalFinding.IsWaived).IsTrue();
    }

    private static ProjectConfiguration CreateConfiguration(
        ProjectPolicy? policy,
        ProjectConfiguration.Source source
    ) =>
        new()
        {
            SchemaVersion = 1,
            Policy = policy,
            Sources = [source],
        };

    private sealed class FixedTimeProvider(DateTimeOffset current) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => current;
    }
}
