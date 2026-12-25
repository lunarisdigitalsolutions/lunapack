using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;
using TUnit.Assertions.Enums;

namespace Lunapack.Cli.UnitTests.Packs.Planning;

public sealed class PackPlanJsonMapperTests
{
    private static readonly PackReference _requested = PackReference
        .Parse("example")
        .RequireValue();
    private static readonly ManagedRootOwner _owner = new(ManagedRootKind.Pack, "example", "1.0.0");
    private static readonly byte[] _contents = [1];

    [Test]
    public async Task MapInstall_WhenPlanHasEveryAction_NamesActionsInTargetOrder()
    {
        var previous = new ManagedRootFile("x.txt", "x.txt", "x.txt", string.Empty);
        var plan = new PackUpdatePlan([
            new PreserveManagedFileUpdateAction(
                _owner,
                previous with
                {
                    TargetPath = "i.txt",
                },
                "/project/i.txt"
            ),
            new DeleteManagedFileUpdateAction(
                _owner,
                previous with
                {
                    TargetPath = "h.txt",
                },
                "/project/h.txt",
                string.Empty
            ),
            new SkipManagedFileUpdateAction(CreateFile("g.txt"), null, _contents),
            new MergeSectionManagedFileUpdateAction(CreateFile("f.txt"), null, _contents),
            new MergeLinesManagedFileUpdateAction(CreateFile("e.txt"), null, _contents),
            new MergeJsonManagedFileUpdateAction(CreateFile("d.txt"), null, _contents),
            new BackupAndCopyManagedFileUpdateAction(
                CreateFile("docs\\c.txt"),
                null,
                "/project/docs\\c.txt.bak"
            ),
            new CopyManagedFileUpdateAction(CreateFile("b.txt"), null)
            {
                PreviousTargetPath = "old\\b.txt",
            },
            new CreateManagedFileUpdateAction(CreateFile("a.txt")),
        ])
        {
            SkippedExistingTargets = ["Z.txt"],
            KeptLocalChanges = [new KeptManagedFile(_owner, "k.txt")],
        };

        var files = PackPlanJsonMapper
            .MapInstall(CreateTrace(), _requested, plan, null)
            .Result.Files;

        await Assert
            .That(files.Select(file => $"{file.TargetPath} {file.Action}"))
            .IsEquivalentTo(
                [
                    "Z.txt skip",
                    "a.txt create",
                    "b.txt overwrite",
                    "d.txt merge-json",
                    "docs/c.txt backup-and-overwrite",
                    "e.txt merge-lines",
                    "f.txt merge-section",
                    "g.txt skip",
                    "h.txt delete",
                    "i.txt preserve",
                    "k.txt keep",
                ],
                CollectionOrdering.Matching
            );
        await Assert.That(files[0].Owner).IsNull();
        await Assert.That(files[0].LocalModification).IsEqualTo("preserved");
        await Assert.That(files[2].PreviousTargetPath).IsEqualTo("old/b.txt");
        await Assert.That(files[4].BackupPath).IsEqualTo("docs/c.txt.bak");
        await Assert.That(files[10].LocalModification).IsEqualTo("preserved");
    }

    [Test]
    public async Task MapInstall_WhenActionBelongsToLinks_DoesNotInventAName()
    {
        var plan = new PackUpdatePlan([
            new WriteManagedRootFileUpdateAction(
                _owner,
                new ManagedRootFile("x.txt", "x.txt", "x.txt", string.Empty),
                "/project/x.txt",
                _contents
            ),
        ]);

        await Assert
            .That(() => PackPlanJsonMapper.MapInstall(CreateTrace(), _requested, plan, null))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task MapUninstall_WhenAnotherPackRequiresThePack_KeepsItAsDependency()
    {
        var trace = CreateTrace();
        trace.KeptDependency = trace.State.RequireNotNull().LockFile.Packs[0];

        var document = PackPlanJsonMapper.MapUninstall(trace, _requested, null, null);

        await Assert
            .That(document.Result.Packs)
            .IsEquivalentTo([
                new CliJsonPackPlanResult.PlannedPack(
                    "example",
                    null,
                    "keep-as-dependency",
                    "1.0.0",
                    "1.0.0",
                    true
                ),
            ]);
    }

    [Test]
    public async Task MapUninstall_WhenPlanHasEveryRemoval_NamesActions()
    {
        PlannedManagedFileRemoval[] files =
        [
            CreateRemoval("a.txt", ManagedFileRemovalKind.Delete),
            CreateRemoval("b.txt", ManagedFileRemovalKind.RemoveSection),
            CreateRemoval("c.txt", null) with
            {
                WasModified = true,
            },
            CreateRemoval("d.txt", ManagedFileRemovalKind.Delete) with
            {
                Exists = false,
            },
        ];

        var document = MapUninstall(files, ["zeta", "alpha"]);

        await Assert
            .That(document.Result.Files.Select(file => $"{file.Action} {file.LocalModification}"))
            .IsEquivalentTo(
                ["delete none", "remove-section none", "retain preserved", "forget none"],
                CollectionOrdering.Matching
            );
        await Assert
            .That(document.Result.Sources)
            .IsEquivalentTo(
                [
                    new CliJsonPackPlanResult.Source("alpha", "git", "unused", null, null, false),
                    new CliJsonPackPlanResult.Source("zeta", "git", "unused", null, null, false),
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments(nameof(LocalFileChange.None), "none")]
    [Arguments(nameof(LocalFileChange.Overwritten), "overwritten")]
    [Arguments(nameof(LocalFileChange.Deleted), "deleted")]
    [Arguments(nameof(LocalFileChange.Merged), "merged")]
    [Arguments(nameof(LocalFileChange.BackedUp), "backed-up")]
    [Arguments(nameof(LocalFileChange.Preserved), "preserved")]
    public async Task MapLocalChange_WhenValueIsKnown_ReturnsDocumentedName(
        string change,
        string expected
    )
    {
        await Assert
            .That(PackPlanFileJsonMapper.MapLocalChange(Enum.Parse<LocalFileChange>(change)))
            .IsEqualTo(expected);
        await Assert.That(Enum.GetValues<LocalFileChange>()).Count().IsEqualTo(6);
    }

    [Test]
    [Arguments(nameof(LifecycleHookDisposition.Blocked), "blocked")]
    [Arguments(nameof(LifecycleHookDisposition.Skipped), "skipped")]
    [Arguments(nameof(LifecycleHookDisposition.Allowed), "allowed")]
    [Arguments(nameof(LifecycleHookDisposition.ConfirmationRequired), "confirmation-required")]
    [Arguments(nameof(LifecycleHookDisposition.Shown), "shown")]
    [Arguments(nameof(LifecycleHookDisposition.Suppressed), "suppressed")]
    public async Task MapDisposition_WhenValueIsKnown_ReturnsDocumentedName(
        string disposition,
        string expected
    )
    {
        await Assert
            .That(
                PackPlanJsonMapper.MapDisposition(Enum.Parse<LifecycleHookDisposition>(disposition))
            )
            .IsEqualTo(expected);
        await Assert.That(Enum.GetValues<LifecycleHookDisposition>()).Count().IsEqualTo(6);
    }

    [Test]
    public async Task MapInstall_WhenTargetsAreRemapped_NamesOriginsAndIgnoredTargets()
    {
        var plan = new PackUpdatePlan([])
        {
            Remappings =
            [
                new("zeta", "a.txt", "b.txt", ManagedFileRemappingOrigin.Lock),
                new("alpha", "d.txt", "e.txt", ManagedFileRemappingOrigin.Composite),
                new("alpha", "c.txt", "@ignore", ManagedFileRemappingOrigin.Project),
                new("alpha", "b\\b.txt", "c\\c.txt", ManagedFileRemappingOrigin.Pack),
                new("alpha", "a.txt", "b.txt", ManagedFileRemappingOrigin.Command),
            ],
        };

        var document = PackPlanJsonMapper.MapInstall(CreateTrace(), _requested, plan, null);

        await Assert
            .That(document.Result.Remappings)
            .IsEquivalentTo(
                [
                    new CliJsonPackPlanResult.Remapping("alpha", "a.txt", "b.txt", "command"),
                    new CliJsonPackPlanResult.Remapping("alpha", "b/b.txt", "c/c.txt", "pack"),
                    new CliJsonPackPlanResult.Remapping("alpha", "c.txt", null, "project"),
                    new CliJsonPackPlanResult.Remapping("alpha", "d.txt", "e.txt", "composite"),
                    new CliJsonPackPlanResult.Remapping("zeta", "a.txt", "b.txt", "lock"),
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task MapUpdate_WhenInstalledPackIsRenamed_ListsBothIds()
    {
        var trace = CreateTrace(
            new PackRename(
                "old-example",
                "example",
                "1.0.0",
                "local",
                ConfiguredSourceIdentity.CreateLocal("source")
            )
        );

        var document = PackPlanJsonMapper.MapUpdate(
            trace,
            null,
            PackUpdateService.UpdateResult.Success([])
        );

        await Assert
            .That(document.Result.Packs)
            .IsEquivalentTo([
                new CliJsonPackPlanResult.PlannedPack(
                    "example",
                    "old-example",
                    "rename",
                    "1.0.0",
                    "1.0.0",
                    true
                ),
            ]);
    }

    [Test]
    [Arguments("source", "first")]
    [Arguments("no-longer-configured", "recorded")]
    public async Task MapUpdate_WhenSourceSwitches_NamesPackAndBothSources(
        string currentPath,
        string previousName
    )
    {
        var result = PackUpdateService.UpdateResult.Success(
            [],
            new PackUpdatePlan([]),
            new LockedSourceUpdateSelector.SourceSwitch(
                "example",
                ConfiguredSourceIdentity.CreateLocal(currentPath),
                ConfiguredSourceIdentity.CreateLocal("other")
            )
        );

        var document = PackPlanJsonMapper.MapUpdate(CreateTrace(), _requested, result);

        await Assert
            .That(document.Result.Sources)
            .IsEquivalentTo([
                new CliJsonPackPlanResult.Source(
                    "second",
                    "local",
                    "switch",
                    "example",
                    previousName,
                    true
                ),
            ]);
        await Assert.That(document.Result.Outcome).IsEqualTo("planned");
        var finding = document.Findings.Single();
        await Assert.That(finding.Code).IsEqualTo("plan.source.switch-confirmation-required");
        await Assert.That(finding.Disposition).IsEqualTo("report-only");
        await Assert
            .That(finding.Subject)
            .IsEqualTo(new CliJsonFinding.SubjectInfo("source", "second", "example"));
    }

    [Test]
    [Arguments(null, "planned", true)]
    [Arguments("scriptsSkipped()", "planned", true)]
    [Arguments("previousScriptState() == \"failed\"", "partial", false)]
    public async Task MapInstall_WhenHookHasCondition_IsCompleteOnlyIfItIsKnown(
        string? condition,
        string outcome,
        bool isComplete
    )
    {
        var hook = new LifecycleHookInvocation(
            CreatePack(),
            LifecycleHook.PostInstall,
            new PackManifest.PackHook { Type = "script" },
            null
        )
        {
            RuntimeCondition = condition is null
                ? null
                : ManagedFileConditionParser
                    .ParseLifecycle(
                        condition,
                        new Dictionary<string, PackParameterDefinition>(StringComparer.Ordinal)
                    )
                    .RequireValue(),
        };
        var plan = new PackUpdatePlan(
            [],
            new LifecycleDryRunPlan(ScriptExecutionMode.Run, [], [hook], [])
        );

        var document = PackPlanJsonMapper.MapInstall(CreateTrace(), _requested, plan, null);

        await Assert.That(document.Result.Outcome).IsEqualTo(outcome);
        await Assert.That(document.Result.Complete).IsEqualTo(isComplete);
        await Assert.That(document.Result.Hooks[0].Event).IsEqualTo("post-install");
        await Assert.That(document.IsRejected).IsFalse();
    }

    [Test]
    [Arguments("UnmanagedTarget", "plan.conflict.unmanaged-target", "file")]
    [Arguments("ModifiedTarget", "plan.conflict.modified-target", "file")]
    [Arguments("OwnedTarget", "plan.conflict.owned-target", "file")]
    [Arguments("ExistingTarget", "plan.conflict.target-exists", "file")]
    [Arguments("FailedMerge", "plan.conflict.merge-failed", "file")]
    [Arguments("SourceIdentifierConflict", "plan.source.identifier-conflict", "source")]
    [Arguments("SourceApprovalRequired", "plan.source.approval-required", "source")]
    [Arguments("SourceDrift", "plan.source.drift", "source")]
    [Arguments("PackAlreadyInstalled", "plan.pack.already-installed", "pack")]
    [Arguments("PackNotInstalled", "plan.pack.not-installed", "pack")]
    [Arguments("PackVersionConflict", "plan.pack.version-conflict", "pack")]
    [Arguments("PackUnavailable", "plan.pack.unavailable", "pack")]
    [Arguments("PackNotDirectlyInstallable", "plan.pack.not-directly-installable", "pack")]
    [Arguments("ParameterRequired", "plan.parameter.required", "parameter")]
    [Arguments("HiddenCharacters", "plan.content.hidden-characters", "file")]
    public async Task MapInstall_WhenPlanIsRejected_ReportsCodeSubjectAndOwner(
        string kind,
        string code,
        string subjectKind
    )
    {
        var rejection = new PackPlanRejection(
            Enum.Parse<PackPlanRejectionKind>(kind),
            "subject",
            _owner
        );

        var document = MapRejection(rejection, CreateTrace());

        var finding = document.Findings.Single();
        await Assert.That(document.IsRejected).IsTrue();
        await Assert.That(document.Result.Complete).IsFalse();
        await Assert.That(finding.Code).IsEqualTo(code);
        await Assert.That(finding.Severity).IsEqualTo("error");
        await Assert.That(finding.Disposition).IsEqualTo("blocking");
        await Assert.That(finding.Origin).IsEqualTo("pack example@1.0.0");
        await Assert
            .That(finding.Subject)
            .IsEqualTo(
                new CliJsonFinding.SubjectInfo(
                    subjectKind,
                    "subject",
                    Path: subjectKind is "file" ? "subject" : null
                )
            );
    }

    [Test]
    public async Task Describe_WhenKindIsAnyRejection_HasOneCodeForEach()
    {
        var kinds = Enum.GetValues<PackPlanRejectionKind>()
            .Where(kind => kind != PackPlanRejectionKind.PolicyDenied)
            .ToList();

        var codes = kinds
            .Select(kind => PackPlanFindingJsonMapper.Describe(kind).Code)
            .ToHashSet(StringComparer.Ordinal);

        await Assert.That(codes).Count().IsEqualTo(kinds.Count);
        await Assert.That(codes).DoesNotContain("plan.rejected");
    }

    [Test]
    public async Task MapInstall_WhenStateCannotBeSaved_ReportsTheWorkspace()
    {
        var document = MapRejection(
            new PackPlanRejection(PackPlanRejectionKind.InvalidState),
            CreateTrace()
        );

        var finding = document.Findings.Single();
        await Assert.That(finding.Code).IsEqualTo("plan.state.invalid");
        await Assert.That(finding.Subject.Kind).IsEqualTo("workspace");
    }

    [Test]
    [Arguments("source-denied", "policy-origin", "origin")]
    [Arguments("script-mode-not-allowed", "policy-subject", "local:C:/origin")]
    public async Task MapInstall_WhenPolicyMatches_UsesWaiverSubjectOnlyWithoutLocation(
        string rule,
        string kind,
        string id
    )
    {
        var trace = CreateTrace();
        trace.AddPolicy(
            new ProjectPolicyEvaluation(
                ProjectPolicy.EnforcementModes.Report,
                [CreatePolicyFinding(rule, "origin")]
            )
        );

        var document = PackPlanJsonMapper.MapInstall(trace, _requested, null, null);

        await Assert
            .That(document.Findings.Single().Subject)
            .IsEqualTo(new CliJsonFinding.SubjectInfo(kind, id));
    }

    [Test]
    public async Task MapUpdate_WhenFailureIsNotClassified_ReportsWorkspaceWithoutDetails()
    {
        var document = PackPlanJsonMapper.MapUpdate(
            CreateTrace(),
            null,
            PackUpdateService.UpdateResult.Failure("Unable to read 'C:\\secret\\pack.yml'.")
        );

        var finding = document.Findings.Single();
        await Assert.That(finding.Code).IsEqualTo("plan.rejected");
        await Assert.That(finding.Subject.Kind).IsEqualTo("workspace");
        await Assert.That(finding.Message).DoesNotContain("secret");
    }

    [Test]
    public async Task MapInstall_WhenPolicyHasFindings_ReportsDispositionsBeforeRejection()
    {
        var trace = CreateTrace();
        trace.AddPolicy(
            new ProjectPolicyEvaluation(
                ProjectPolicy.EnforcementModes.Report,
                [
                    CreatePolicyFinding("source-not-allowed", "source zeta"),
                    CreatePolicyFinding("source-denied", "source zeta"),
                    CreatePolicyFinding("source-denied", "source alpha") with
                    {
                        Waiver = new ProjectPolicy.Waiver
                        {
                            Reason = "Migration",
                            ExpiresOn = "2099-01-01",
                        },
                    },
                ]
            )
        );

        var document = MapRejection(
            new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, "example"),
            trace
        );

        await Assert
            .That(
                document.Findings.Select(finding =>
                    $"{finding.Code} {finding.Subject.Id} {finding.Disposition}"
                )
            )
            .IsEquivalentTo(
                [
                    "plan.policy.source-denied source alpha waived",
                    "plan.policy.source-denied source zeta report-only",
                    "plan.policy.source-not-allowed source zeta report-only",
                    "plan.pack.unavailable example blocking",
                ],
                CollectionOrdering.Matching
            );
        await Assert.That(document.Findings[0].Waiver?.Reason).IsEqualTo("Migration");
    }

    [Test]
    public async Task MapUninstall_WhenHooksAreUnavailable_IsPartialWithWarning()
    {
        var document = MapUninstall([], [], areHooksUnavailable: true);

        await Assert.That(document.Result.Outcome).IsEqualTo("partial");
        await Assert.That(document.Findings.Single().Code).IsEqualTo("plan.hooks.unavailable");
        await Assert.That(document.Findings.Single().Disposition).IsEqualTo("report-only");
    }

    private static PackPlanJsonDocument MapRejection(
        PackPlanRejection rejection,
        PackPlanTrace trace
    ) => PackPlanJsonMapper.MapInstall(trace, _requested, null, new PackPlanFailure(rejection));

    private static PackPlanJsonDocument MapUninstall(
        IReadOnlyList<PlannedManagedFileRemoval> files,
        IReadOnlyList<string> unusedSources,
        bool areHooksUnavailable = false
    )
    {
        var trace = CreateTrace();
        var state = trace.State.RequireNotNull();
        return PackPlanJsonMapper.MapUninstall(
            trace,
            _requested,
            new PackUninstallPlan(state.Configuration.Packs[0], state, [], files, unusedSources)
            {
                AreHooksUnavailable = areHooksUnavailable,
            },
            null
        );
    }

    private static PackPlanTrace CreateTrace(params PackRename[] renames) =>
        new()
        {
            State = new ProjectState
            {
                Configuration = new ProjectConfiguration
                {
                    Packs = [new() { Id = "example", Version = "1.0.0" }],
                    Sources =
                    [
                        new ProjectConfiguration.LocalSource { Name = "first", Path = "source" },
                        new ProjectConfiguration.LocalSource { Name = "second", Path = "other" },
                    ],
                },
                LockFile = new ProjectLockFile
                {
                    Packs =
                    [
                        new()
                        {
                            Id = "example",
                            Version = "1.0.0",
                            PackPath = "source/example",
                            SourceName = "recorded",
                        },
                    ],
                },
                Renames = renames,
            },
        };

    private static ProjectPolicyFinding CreatePolicyFinding(string rule, string origin) =>
        new(rule, "warning", $"local:C:/{origin}", origin, "The source matches a rule");

    private static PlannedManagedFileRemoval CreateRemoval(
        string targetPath,
        ManagedFileRemovalKind? kind
    ) =>
        new(
            _owner,
            new ProjectLockFile.ManagedFile { TargetPath = targetPath, Sha256 = string.Empty },
            kind,
            IsShared: false,
            Exists: true,
            WasModified: false
        );

    private static PlannedManagedFile CreateFile(string targetPath) =>
        new(
            CreatePack(),
            "source.txt",
            targetPath,
            _contents,
            $"/project/{targetPath}",
            targetPath,
            new PackManifest.PackManagedFileStrategy()
        );

    private static DiscoveredPack CreatePack() =>
        new(
            "source",
            "source/example",
            new PackManifest { Id = "example", Version = "1.0.0" },
            "local",
            ConfiguredSourceIdentity.CreateLocal("source")
        );
}
