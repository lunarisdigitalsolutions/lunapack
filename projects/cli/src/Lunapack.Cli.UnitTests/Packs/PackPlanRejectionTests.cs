using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Packs;

/// <summary>
/// Previews that fail, checked on the result of the lifecycle services, so that each reason also
/// has to pass through every planning step.
/// </summary>
public sealed class PackPlanRejectionTests
{
    private static readonly ManagedRootOwner _owner = new(ManagedRootKind.Pack, "owner", "1.0.0");

    [Test]
    [Arguments(false, "Target 'shared.txt' already exists and is not managed by LunaPack.")]
    [Arguments(true, "Target 'shared.txt' differs from the pack content and cannot be adopted.")]
    public async Task Install_WhenTargetIsUnmanaged_NamesTheTarget(bool adopt, string error)
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "example", "shared.txt");
        File.WriteAllText(Path.Combine(workspace.Path, "shared.txt"), "own content");

        var result = await PreviewInstallAsync(workspace, "example", adoptExisting: adopt);

        await AssertRejectedAsync(
            result,
            error,
            new PackPlanRejection(PackPlanRejectionKind.UnmanagedTarget, "shared.txt")
        );
    }

    [Test]
    public async Task Install_WhenTargetHasAnotherOwner_NamesTheOwner()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        WritePack(workspace, "example", "shared.txt");
        await RunAsync(workspace, "install", "owner");

        var result = await PreviewInstallAsync(workspace, "example");

        await AssertRejectedAsync(
            result,
            "Target 'shared.txt' is already managed by 'owner'.",
            new PackPlanRejection(PackPlanRejectionKind.OwnedTarget, "shared.txt", _owner)
        );
    }

    [Test]
    public async Task Install_WhenTwoPlannedPacksClaimTarget_NamesTheFirstOwner()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        WritePack(
            workspace,
            "example",
            "shared.txt",
            "packs:\n  - id: owner\n    version: 1.0.0\n"
        );

        var result = await PreviewInstallAsync(workspace, "example");

        await Assert.That(result.Error).Contains("is claimed by both");
        await Assert.That(result.Rejection?.Kind).IsEqualTo(PackPlanRejectionKind.OwnedTarget);
        await Assert.That(result.Rejection?.Subject).IsEqualTo("shared.txt");
        await Assert.That(result.Rejection?.Owner).IsNotNull();
    }

    [Test]
    public async Task Install_WhenPackIsInstalled_NamesThePack()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");

        var result = await PreviewInstallAsync(workspace, "owner");

        await AssertRejectedAsync(
            result,
            "Pack 'owner' is already installed.",
            new PackPlanRejection(PackPlanRejectionKind.PackAlreadyInstalled, "owner")
        );
    }

    [Test]
    public async Task Install_WhenDependencyHasAnotherVersion_NamesTheDependency()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");
        WritePack(workspace, "owner", "shared.txt", version: "2.0.0");
        WritePack(
            workspace,
            "example",
            "example.txt",
            "packs:\n  - id: owner\n    version: 2.0.0\n"
        );

        var result = await PreviewInstallAsync(workspace, "example");

        await AssertRejectedAsync(
            result,
            "Pack 'owner' is already installed as version '1.0.0', which conflicts with version '2.0.0'.",
            new PackPlanRejection(PackPlanRejectionKind.PackVersionConflict, "owner")
        );
    }

    [Test]
    public async Task Install_WhenPackIsUnavailable_NamesTheRequestedPack()
    {
        using var workspace = await CreateWorkspaceAsync();

        var result = await PreviewInstallAsync(workspace, "missing");

        await Assert
            .That(result.Rejection)
            .IsEqualTo(new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, "missing"));
    }

    [Test]
    public async Task Install_WhenPackIsNotDirectlyInstallable_NamesThePack()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "example", "example.txt", "directInstallable: false\n");

        var result = await PreviewInstallAsync(workspace, "example");

        await AssertRejectedAsync(
            result,
            "Pack 'example' is not directly installable (directInstallable is false).",
            new PackPlanRejection(PackPlanRejectionKind.PackNotDirectlyInstallable, "example")
        );
    }

    [Test]
    [Arguments("owner@2.0.0")]
    [Arguments("owner")]
    public async Task Update_WhenOnlyIndirectReleasesRemain_NamesThePack(string reference)
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");
        Directory.Delete(Path.Combine(workspace.Path, "source", "owner"), recursive: true);
        WritePack(workspace, "owner", "shared.txt", "directInstallable: false\n", version: "2.0.0");

        var result = await CreateUpdateService(workspace)
            .UpdateAsync(
                workspace.Path,
                PackReference.Parse(reference).RequireValue(),
                dryRun: true
            );

        await Assert
            .That(result.Rejection)
            .IsEqualTo(
                new PackPlanRejection(PackPlanRejectionKind.PackNotDirectlyInstallable, "owner")
            );
    }

    [Test]
    public async Task Preview_WhenResultingStateIsTooLarge_FailsLikeTheCommand()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");
        WritePack(
            workspace,
            "owner",
            $"{new string('a', 100)}.txt",
            "hooks:\n  preUpdate:\n    - type: script\n      command: echo\n",
            version: "2.0.0"
        );
        WritePack(
            workspace,
            "example",
            "example.txt",
            "hooks:\n  preInstall:\n    - type: script\n      command: echo\n"
        );
        var limit = new FileInfo(Path.Combine(workspace.Path, "lunapack-lock.yml")).Length + 50;
        await RunAsync(workspace, "config", "set", "resource-limits.lock-file-bytes", $"{limit}");
        var error = $"lunapack-lock.yml serialized content exceeds its {limit} byte limit";
        var expected = new PackPlanRejection(PackPlanRejectionKind.InvalidState);
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        var installTrace = new PackPlanTrace();
        var updateTrace = new PackPlanTrace();
        var install = await CreateLifecycleService(workspace)
            .DryRunInstallAsync(
                workspace.Path,
                CreateRequest("example") with
                {
                    Trace = installTrace,
                }
            );
        var update = await CreateUpdateService(workspace)
            .UpdateAsync(
                workspace.Path,
                null,
                dryRun: true,
                options: new PackUpdateOptions { Trace = updateTrace }
            );
        var unsaved = await CreateLifecycleService(workspace)
            .DryRunUpdateAsync(
                workspace.Path,
                state.Configuration.Packs,
                CreateRequest("owner"),
                savesState: _ => false
            );

        await Assert.That(install.Error).Contains(error);
        await Assert.That(install.Rejection).IsEqualTo(expected);
        await Assert.That(installTrace.UpdatePlan?.Lifecycle?.PreMutation.Count).IsEqualTo(1);
        await Assert.That(update.Error).Contains(error);
        await Assert.That(update.Rejection).IsEqualTo(expected);
        await Assert.That(updateTrace.UpdatePlan?.Lifecycle?.PreMutation.Count).IsEqualTo(1);
        await Assert.That(unsaved.IsSuccess).IsTrue();
        await Assert
            .That(await workspace.Application.RunAsync(["install", "example"], workspace.Path))
            .IsEqualTo(1);
    }

    [Test]
    public async Task Install_WhenParameterIsMissing_NamesTheParameter()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(
            workspace,
            "example",
            "example.txt",
            "parameters:\n  company:\n    type: string\n    required: true\n"
        );
        var expected = new PackPlanRejection(PackPlanRejectionKind.ParameterRequired, "company");

        var preview = await PreviewInstallAsync(workspace, "example");
        var prompted = await CreateLifecycleService(workspace)
            .PromptInstallParametersAsync(
                workspace.Path,
                CreateRequest("example"),
                includeOptional: false,
                _ => throw new InvalidOperationException("A test console cannot prompt.")
            );

        await AssertRejectedAsync(
            preview,
            "Required parameter 'company' has no resolved value.",
            expected
        );
        await Assert.That(prompted.Rejection).IsEqualTo(expected);
    }

    [Test]
    public async Task Install_WhenContentHasHiddenCharacters_NamesTheTarget()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "example", "example.txt", content: "visible\u202Ehidden\n");

        var result = await PreviewInstallAsync(workspace, "example");

        await Assert
            .That(result.Rejection)
            .IsEqualTo(
                new PackPlanRejection(PackPlanRejectionKind.HiddenCharacters, "example.txt")
            );
    }

    [Test]
    public async Task Preview_WhenPolicyBlocks_CarriesTheFindings()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        await workspace.StateStore.SaveAsync(
            workspace.Path,
            state with
            {
                Configuration = state.Configuration with
                {
                    Policy = new ProjectPolicy
                    {
                        Version = 1,
                        Enforcement = ProjectPolicy.EnforcementModes.Block,
                        Sources = new ProjectPolicy.SourceRules
                        {
                            Deny = [new ProjectPolicy.SourceSelector { Type = "local" }],
                        },
                    },
                },
            }
        );
        WritePack(workspace, "example", "example.txt");

        var install = await PreviewInstallAsync(workspace, "example");
        var update = await CreateUpdateService(workspace)
            .UpdateAsync(workspace.Path, null, dryRun: true);
        var uninstall = await PreviewUninstallAsync(workspace, "owner");

        foreach (
            var rejection in new[] { install.Rejection, update.Rejection, uninstall.Rejection }
        )
        {
            await Assert.That(rejection?.Kind).IsEqualTo(PackPlanRejectionKind.PolicyDenied);
            await Assert.That(rejection?.Policy?.HasBlockingFindings).IsTrue();
        }
    }

    [Test]
    [Arguments("missing", nameof(PackPlanRejectionKind.PackNotInstalled))]
    [Arguments("owner@9.0.0", nameof(PackPlanRejectionKind.PackUnavailable))]
    public async Task Update_WhenPackCannotBeSelected_NamesThePack(
        string reference,
        string expected
    )
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");
        var packReference = PackReference.Parse(reference).RequireValue();

        var result = await CreateUpdateService(workspace)
            .UpdateAsync(workspace.Path, packReference, dryRun: true);

        await Assert.That(result.Rejection?.Kind.ToString()).IsEqualTo(expected);
        await Assert.That(result.Rejection?.Subject).IsEqualTo(packReference.Id);
    }

    [Test]
    public async Task Update_WhenMergeFails_NamesTargetAndOwner()
    {
        using var workspace = await CreateWorkspaceAsync();
        const string Strategy = "    strategy:\n      type: merge\n      method: json\n";
        WritePack(workspace, "owner", "settings.json", Strategy, content: "{\"first\": 1}\n");
        await RunAsync(workspace, "install", "owner");
        File.WriteAllText(Path.Combine(workspace.Path, "settings.json"), "not JSON");
        WritePack(
            workspace,
            "owner",
            "settings.json",
            Strategy,
            content: "{\"second\": 2}\n",
            version: "2.0.0"
        );

        var result = await CreateUpdateService(workspace)
            .UpdateAsync(workspace.Path, null, dryRun: true);

        await Assert
            .That(result.Rejection)
            .IsEqualTo(
                new PackPlanRejection(PackPlanRejectionKind.FailedMerge, "settings.json", _owner)
            );
    }

    [Test]
    [Arguments("missing", nameof(PackPlanRejectionKind.PackNotInstalled))]
    [Arguments("owner@9.0.0", nameof(PackPlanRejectionKind.PackVersionConflict))]
    public async Task Uninstall_WhenPackCannotBeSelected_NamesThePack(
        string reference,
        string expected
    )
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");

        var result = await PreviewUninstallAsync(workspace, reference);

        await Assert.That(result.Rejection?.Kind.ToString()).IsEqualTo(expected);
        await Assert.That(result.Rejection?.Subject).IsEqualTo(reference.Split('@')[0]);
    }

    [Test]
    public async Task Uninstall_WhenTargetIsModified_NamesTargetAndOwner()
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace, "owner", "shared.txt");
        await RunAsync(workspace, "install", "owner");
        File.WriteAllText(Path.Combine(workspace.Path, "shared.txt"), "local edit");

        var result = await PreviewUninstallAsync(workspace, "owner");

        await AssertRejectedAsync(
            result,
            "Managed target 'shared.txt' has changed.",
            new PackPlanRejection(PackPlanRejectionKind.ModifiedTarget, "shared.txt", _owner)
        );
    }

    [Test]
    public async Task Validate_WhenLockedExternalSourceIsMissing_NamesTheSource()
    {
        var pack = new ProjectLockFile.ResolvedPack
        {
            Id = "owner",
            Version = "1.0.0",
            PackPath = "owner",
        };
        pack.ExternalSources["standards"] = new ProjectLockFile.ExternalSourceLock
        {
            Fingerprint = "fingerprint",
            Ref = "refs/heads/main",
            ResolvedCommit = new string('a', 40),
            SourceName = "upstream",
        };

        var result = ExternalSourceDriftValidator.Validate(
            new ProjectState
            {
                Configuration = new ProjectConfiguration { SchemaVersion = 1 },
                LockFile = new ProjectLockFile { SchemaVersion = 1, Packs = [pack] },
            }
        );

        await Assert
            .That(result.Rejection)
            .IsEqualTo(new PackPlanRejection(PackPlanRejectionKind.SourceDrift, "upstream"));
    }

    [Test]
    public async Task FailureFrom_WhenStepFailed_KeepsMessageAndRejectionOnly()
    {
        var cause = ManifestOperationResult<int>.Failure(
            "message",
            ManifestOperationErrorKind.PackNotFound
        ) with
        {
            Rejection = new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, "example"),
        };

        var result = ManifestOperationResult<string>.FailureFrom(cause, "fallback");

        await Assert.That(result.Error).IsEqualTo("message");
        await Assert.That(result.Rejection).IsEqualTo(cause.Rejection);
        await Assert.That(result.ErrorKind).IsEqualTo(ManifestOperationErrorKind.General);
    }

    private static async Task AssertRejectedAsync<T>(
        ManifestOperationResult<T> result,
        string error,
        PackPlanRejection rejection
    )
    {
        await Assert.That(result.Error).IsEqualTo(error);
        await Assert.That(result.Rejection).IsEqualTo(rejection);
    }

    private static async Task<TestWorkspace> CreateWorkspaceAsync()
    {
        var workspace = new TestWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.Path, "source"));
        await RunAsync(workspace, "init");
        await RunAsync(workspace, "sources", "add", "local", "local", "source");
        return workspace;
    }

    private static async Task RunAsync(TestWorkspace workspace, params string[] arguments) =>
        await Assert
            .That(await workspace.Application.RunAsync(arguments, workspace.Path))
            .IsEqualTo(0);

    private static void WritePack(
        TestWorkspace workspace,
        string id,
        string target,
        string rest = "",
        string content = "content\n",
        string version = "1.0.0"
    )
    {
        var directory = Path.Combine(workspace.Path, "source", id, version);
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "pack.yml"),
            $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: content.txt\n    target: {target}\n{rest}"
        );
        File.WriteAllText(Path.Combine(directory, "content.txt"), content);
    }

    private static PackInstallationRequest CreateRequest(
        string reference,
        bool adoptExisting = false
    ) => new(PackReference.Parse(reference).RequireValue(), null, adoptExisting);

    private static Task<ManifestOperationResult<PackInstallDryRunResult>> PreviewInstallAsync(
        TestWorkspace workspace,
        string reference,
        bool adoptExisting = false
    ) =>
        CreateLifecycleService(workspace)
            .DryRunInstallAsync(workspace.Path, CreateRequest(reference, adoptExisting));

    private static Task<ManifestOperationResult<PackUninstallPlan>> PreviewUninstallAsync(
        TestWorkspace workspace,
        string reference
    ) =>
        CreateLifecycleService(workspace)
            .DryRunUninstallAsync(workspace.Path, CreateRequest(reference));

    private static PackUpdateService CreateUpdateService(TestWorkspace workspace) =>
        new(
            workspace.FileSystem,
            new PackCatalog(workspace.FileSystem, TestConsole.Create()),
            CreateLifecycleService(workspace),
            workspace.StateStore,
            TestConsole.Create()
        );

    private static PackLifecycleService CreateLifecycleService(TestWorkspace workspace)
    {
        var fileSystem = workspace.FileSystem;
        var console = TestConsole.Create();
        return new PackLifecycleService(
            fileSystem,
            new CompositePackGraphResolver(new PackCatalog(fileSystem, console)),
            new PackInstallationPlanner(fileSystem, new PackTemplateRenderer(fileSystem)),
            new PackUpdatePlanner(fileSystem),
            new PackUpdateTransaction(fileSystem, console),
            workspace.StateStore,
            console,
            TestGitTransportPolicy.Create(fileSystem, workspace.UserSettingsStore),
            new LifecycleHookPolicyStore(fileSystem, workspace.UserSettingsStore.SettingsDirectory)
        );
    }
}
