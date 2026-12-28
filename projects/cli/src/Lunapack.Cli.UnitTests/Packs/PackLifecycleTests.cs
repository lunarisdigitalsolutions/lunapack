using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Lunapack.Cli.Application;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Packs;

public sealed class PackLifecycleTests
{
    [Test]
    public async Task Install_WhenPolicyDefaultsToReport_ReportsDenialAndPreservesLifecycle()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await SetPolicyAsync(
            workspace,
            new ProjectPolicy
            {
                Version = 1,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny = [new ProjectPolicy.SourceSelector { Type = "local" }],
                },
            }
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(ansiConsole.Output).Contains("Project policy reported [source-denied]");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
    }

    [Test]
    public async Task Install_WhenBlockingPolicyDenied_ScriptsRunCannotBypass()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo ran > policy-hook.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        await SetPolicyAsync(
            workspace,
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny = [new ProjectPolicy.SourceSelector { Type = "local" }],
                },
            }
        );
        var stateBefore = await workspace.StateStore.LoadAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1).Because(ansiConsole.Output);
        await Assert.That(ansiConsole.Output).Contains("Project policy blocked [source-denied]");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "policy-hook.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        var stateAfter = await workspace.StateStore.LoadAsync(workspace.Path);
        await Assert.That(stateAfter.RequireValue().Configuration.Packs).IsEmpty();
        await Assert
            .That(stateAfter.RequireValue().LockFile.Packs)
            .IsEquivalentTo(stateBefore.RequireValue().LockFile.Packs);
    }

    [Test]
    public async Task Install_WhenBlockingPolicyDenied_PersistedSourceAndPackTrustCannotBypass()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(
            ansiConsole: ansiConsole,
            trustConfirmer: new AcceptingTrustConfirmer()
        );
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo ran > trusted-hook.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var sourceTrust = await workspace.Application.RunAsync(
            ["trust", "source", "local", "--project"],
            workspace.Path
        );
        var packTrust = await workspace.Application.RunAsync(
            ["trust", "pack", "dotnet-gitignore", "--source", "local", "--project"],
            workspace.Path
        );
        await SetPolicyAsync(
            workspace,
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny = [new ProjectPolicy.SourceSelector { Type = "local" }],
                },
            }
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(sourceTrust).IsEqualTo(0);
        await Assert.That(packTrust).IsEqualTo(0);
        await Assert.That(exitCode).IsEqualTo(1).Because(ansiConsole.Output);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "trusted-hook.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task InstallDryRun_WhenScriptModeBlocked_FailsBeforePlanOrMutation()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await SetPolicyAsync(
            workspace,
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Scripts = new ProjectPolicy.ScriptRules { AllowedModes = ["prompt", "skip"] },
            }
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--dry-run", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1).Because(ansiConsole.Output);
        await Assert
            .That(ansiConsole.Output)
            .Contains("Project policy blocked [script-mode-not-allowed]");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenExactPolicyWaiverActive_ReportsWaiverAndContinues()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await SetPolicyAsync(
            workspace,
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny = [new ProjectPolicy.SourceSelector { Type = "local" }],
                },
                Waivers =
                [
                    new ProjectPolicy.Waiver
                    {
                        Rule = ProjectPolicy.RuleCodes.SourceDenied,
                        Subject = "local:source",
                        Reason = "Migration to a remote catalog",
                        ExpiresOn = "2099-01-01",
                    },
                ],
            }
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(ansiConsole.Output).Contains("Project policy waived [source-denied]");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
    }

    [Test]
    public async Task Update_WhenBlockingPolicyDeniesSource_PreservesInstalledState()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "first\n", "second\n");
        await ConfigureSourceAsync(workspace, sourcePath);
        var installed = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore@1.0.0"],
            workspace.Path
        );
        await Assert.That(installed).IsEqualTo(0);
        var before = File.ReadAllText(Path.Combine(workspace.Path, ".gitignore"));
        await SetPolicyAsync(
            workspace,
            new ProjectPolicy
            {
                Version = 1,
                Enforcement = ProjectPolicy.EnforcementModes.Block,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny = [new ProjectPolicy.SourceSelector { Type = "local" }],
                },
            }
        );

        var exitCode = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1).Because(ansiConsole.Output);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo(before);
        var lockFile = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile;
        await Assert.That(lockFile.Packs.Single().Version).IsEqualTo("1.0.0");
    }

    [Test]
    public async Task Install_WhenPackUnavailable_LeavesManifestUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var manifestPath = GetManifestPath(workspace.Path);
        var initialManifest = File.ReadAllText(manifestPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(initialManifest);
    }

    [Test]
    public async Task Install_WhenRenderedFileExceedsLimit_PreservesWorkspaceAndState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path, templateContents: "1234");
        await ConfigureSourceAsync(workspace, sourcePath);
        var configured = await workspace.Application.RunAsync(
            ["config", "set", "resource-limits.rendered-file-bytes", "3", "--project"],
            workspace.Path
        );
        var configurationPath = GetManifestPath(workspace.Path);
        var lockPath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var originalConfiguration = File.ReadAllText(configurationPath);
        var originalLock = File.ReadAllText(lockPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(configured).IsEqualTo(0);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(originalConfiguration);
        await Assert.That(File.ReadAllText(lockPath)).IsEqualTo(originalLock);
    }

    [Test]
    public async Task Install_WhenRenderedTotalExceedsLimit_PreservesWorkspaceAndState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/first.txt\n    target: first.txt\n  - source: templates/second.txt\n    target: second.txt\n",
            templateContents: "1234"
        );
        File.WriteAllText(
            Path.Combine(workspace.Path, sourcePath, "dotnet-gitignore", "templates", "first.txt"),
            "1234"
        );
        File.WriteAllText(
            Path.Combine(workspace.Path, sourcePath, "dotnet-gitignore", "templates", "second.txt"),
            "5678"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var configured = await workspace.Application.RunAsync(
            ["config", "set", "resource-limits.rendered-total-bytes", "7", "--project"],
            workspace.Path
        );
        var configurationPath = GetManifestPath(workspace.Path);
        var lockPath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var originalConfiguration = File.ReadAllText(configurationPath);
        var originalLock = File.ReadAllText(lockPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(configured).IsEqualTo(0);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "first.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "second.txt"))).IsFalse();
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(originalConfiguration);
        await Assert.That(File.ReadAllText(lockPath)).IsEqualTo(originalLock);
    }

    [Test]
    public async Task Install_WhenResultingLockExceedsLimit_AbortsBeforePreHookAndMutation()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo ran > pre-hook.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var lockPath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var lockLimit = new FileInfo(lockPath).Length;
        var configured = await workspace.Application.RunAsync(
            [
                "config",
                "set",
                "resource-limits.lock-file-bytes",
                lockLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--project",
            ],
            workspace.Path
        );
        var configurationPath = GetManifestPath(workspace.Path);
        var originalConfiguration = File.ReadAllText(configurationPath);
        var originalLock = File.ReadAllText(lockPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(configured).IsEqualTo(0);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "pre-hook.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(originalConfiguration);
        await Assert.That(File.ReadAllText(lockPath)).IsEqualTo(originalLock);
    }

    [Test]
    public async Task Install_WhenScriptsRun_ExecutesPreAndPostHooksAroundManagedFiles()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo pre > lifecycle.txt'\n  postInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo post >> lifecycle.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        var lifecycleOutput = string.Join(
            "|",
            File.ReadAllLines(Path.Combine(workspace.Path, "lifecycle.txt"))
                .Select(line => line.Trim())
        );
        await Assert.That(lifecycleOutput).IsEqualTo("pre|post");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
        var history = (
            await new LifecycleHookHistoryStore(
                workspace.FileSystem,
                workspace.UserSettingsStore.SettingsDirectory
            ).LoadAsync()
        ).RequireValue();
        await Assert
            .That(history.Select(entry => entry.Event))
            .IsEquivalentTo(["preInstall", "postInstall"]);
        await Assert
            .That(
                history.All(entry =>
                    string.Equals(
                        entry.AuthorizationSource,
                        "scripts-run",
                        StringComparison.Ordinal
                    )
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task Install_WhenScriptsSkip_DoesNotExecuteHooks()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo hook > lifecycle.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "skip"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "lifecycle.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
        await Assert
            .That(ansiConsole.Output)
            .DoesNotContain("inherits environment variables outside the allow-list");
        await Assert
            .That(
                (
                    await new LifecycleHookHistoryStore(
                        workspace.FileSystem,
                        workspace.UserSettingsStore.SettingsDirectory
                    ).LoadAsync()
                ).RequireValue()
            )
            .IsEmpty();
    }

    [Test]
    public async Task Install_WhenPackContainsFileLink_WarnsAndCopiesRegularManagedFile()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        var outsidePath = Path.Combine(workspace.Path, "outside.txt");
        File.WriteAllText(outsidePath, "private");
        CreateFileLinkOrSkip(
            Path.Combine(workspace.Path, sourcePath, "dotnet-gitignore", "linked.txt"),
            outsidePath
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(ansiConsole.Output).Contains("Skipping unsupported pack snapshot entry");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("bin/\nobj/\n");
    }

    [Test]
    public async Task Install_WhenScriptsDenied_WarnsBeforeHooksAndContinuesWithoutScripts()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo pre > lifecycle.txt'\n    - type: instruction\n      file: instructions/setup.md\n  postInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo post >> lifecycle.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        var instructionsDirectory = Path.Combine(
            workspace.Path,
            sourcePath,
            "dotnet-gitignore",
            "instructions"
        );
        Directory.CreateDirectory(instructionsDirectory);
        File.WriteAllText(
            Path.Combine(instructionsDirectory, "setup.md"),
            "## Setup\nretained-instruction"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(
            ["trust", "scripts", "deny", "--project"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );
        var output = ansiConsole.Output;
        var preWarning = output.IndexOf("event preInstall", StringComparison.Ordinal);
        var postWarning = output.IndexOf("event postInstall", StringComparison.Ordinal);
        var instruction = output.IndexOf("retained-instruction", StringComparison.Ordinal);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(preWarning >= 0 && postWarning > preWarning).IsTrue();
        await Assert.That(instruction > postWarning).IsTrue();
        await Assert.That(output).Contains("scopes: project");
        await Assert
            .That(output)
            .DoesNotContain("inherits environment variables outside the allow-list");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "lifecycle.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
    }

    [Test]
    public async Task Install_WhenInstructionsSkipped_DoesNotValidateThemAndStillRunsScripts()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: instruction\n      file: instructions/missing.md\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo ran > lifecycle.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run", "--skip-instructions"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "lifecycle.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
    }

    [Test]
    public async Task Install_WhenPreHooksMixed_DispatchesThemInDeclarationOrder()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: instruction\n      file: instructions/first.md\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo script-between'\n    - type: instruction\n      file: instructions/last.md\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        var instructionsDirectory = Path.Combine(
            workspace.Path,
            sourcePath,
            "dotnet-gitignore",
            "instructions"
        );
        Directory.CreateDirectory(instructionsDirectory);
        File.WriteAllText(Path.Combine(instructionsDirectory, "first.md"), "## First\nfirst-body");
        File.WriteAllText(Path.Combine(instructionsDirectory, "last.md"), "## Last\nlast-body");
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        var first = ansiConsole.Output.IndexOf("first-body", StringComparison.Ordinal);
        var script = ansiConsole.Output.IndexOf("script-between", StringComparison.Ordinal);
        var last = ansiConsole.Output.IndexOf("last-body", StringComparison.Ordinal);
        await Assert.That(first >= 0 && first < script && script < last).IsTrue();
    }

    [Test]
    public async Task Install_WhenPostInstructionCancelled_RollsBackManagedFilesAndState()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = true;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  postInstall:\n    - type: instruction\n      file: instructions/setup.md\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        var instructionsDirectory = Path.Combine(
            workspace.Path,
            sourcePath,
            "dotnet-gitignore",
            "instructions"
        );
        Directory.CreateDirectory(instructionsDirectory);
        File.WriteAllText(Path.Combine(instructionsDirectory, "setup.md"), "## Setup\nContinue");
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenPreHookFails_DoesNotApplyManagedFilesOrPersistState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - {FailureCommand}\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert
            .That(
                (
                    await new LifecycleHookHistoryStore(
                        workspace.FileSystem,
                        workspace.UserSettingsStore.SettingsDirectory
                    ).LoadAsync()
                )
                    .RequireValue()
                    .Single()
                    .Outcome
            )
            .IsEqualTo("failed");
    }

    [Test]
    public async Task Install_WhenPostHookFails_RestoresManagedFilesAndProjectState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  postInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - {FailureCommand}\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenPostHookAndRollbackFail_ReportsBothFailures()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  postInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - {FailureCommand}\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        var faultingFileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        faultingFileSystem.BeforeDelete = path =>
        {
            if (string.Equals(path, targetPath, StringComparison.Ordinal))
            {
                throw new IOException("Simulated post-hook rollback failure.");
            }
        };
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var outputStart = ansiConsole.Output.Length;

        var exitCode = await CreatePackLifecycleService(
                workspace,
                console: console,
                configuredFileSystem: faultingFileSystem
            )
            .InstallAsync(
                workspace.Path,
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", null),
                    null,
                    false
                )
                {
                    ScriptMode = ScriptExecutionMode.Run,
                }
            );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(targetPath)).IsTrue();
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Lifecycle hook 'postInstall' for pack 'dotnet-gitignore'");
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Rollback incomplete; the project may be partially changed.");
        await Assert.That(ansiConsole.Output[outputStart..]).Contains(".gitignore");
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Simulated post-hook rollback failure.");
    }

    [Test]
    public async Task Install_WhenPostHookDeletesManifest_RestoresManifestAndRollsBack()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  postInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - {DeleteManifestCommand}\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var manifestPath = GetManifestPath(workspace.Path);
        var initialManifest = File.ReadAllText(manifestPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(initialManifest);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_MultipleRootsWithSharedTransient_LocksTransientOnce()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSharedTransientPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "root-one", "root-two"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(state.RequireValue().Configuration.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["root-one", "root-two"]);
        await Assert
            .That(state.RequireValue().LockFile.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["root-one", "root-two", "shared"]);
        await Assert
            .That(
                state.RequireValue().LockFile.Packs.Select(pack => pack.SourceName.RequireNotNull())
            )
            .IsEquivalentTo(["local", "local", "local"]);
        await Assert
            .That(
                state
                    .RequireValue()
                    .LockFile.Packs.Select(pack =>
                        pack.SourceIdentity.RequireNotNull().Path.RequireNotNull()
                    )
            )
            .IsEquivalentTo(["source", "source", "source"]);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "shared.txt")))
            .IsEqualTo("shared");
    }

    [Test]
    public async Task Install_MultipleReferencesWithInstalledRoot_WarnsAndContinues()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateSharedTransientPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "root-one"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "root-one", "root-two"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(ansiConsole.Output)
            .Contains("warning: Pack 'root-one' is already installed.");
        await Assert
            .That(state.RequireValue().Configuration.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["root-one", "root-two"]);
    }

    [Test]
    public async Task Uninstall_MultipleRootsWithSharedTransient_RemovesCompleteGraph()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSharedTransientPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "root-one", "root-two"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "root-one", "root-two"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(state.RequireValue().Configuration.Packs).IsEmpty();
        await Assert.That(state.RequireValue().LockFile.Packs).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "shared.txt"))).IsFalse();
    }

    [Test]
    public async Task Scenario_InstallDryRun_PreservesManagedTargetAndProjectState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-D", "-d", "preview", "-nv"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(targetPath)).IsFalse();
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenHighConfidenceHiddenCharacterExists_BlocksBeforeSideEffects()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  renderedText:\n    type: string\n    required: true\nhooks:\n  preInstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo hook > lifecycle.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    template: true\n",
            "{{ renderedText }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            [
                "install",
                "dotnet-gitignore",
                "--scripts",
                "run",
                "--destination",
                "preview",
                "--parameter",
                "renderedText=safe\u202Ehidden",
            ],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "lifecycle.txt"))).IsFalse();
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "preview", ".gitignore")))
            .IsFalse();
        await Assert
            .That(ansiConsole.Output)
            .Contains("Hidden Unicode in 'preview/.gitignore' at line 1, column 5");
        await Assert.That(ansiConsole.Output).Contains("U+202E (high-confidence)");
        await Assert.That(ansiConsole.Output).Contains("--allow-hidden-characters");
    }

    [Test]
    public async Task InstallDryRun_WhenHighConfidenceHiddenCharacterExists_FailsWithoutMutation()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path, templateContents: "safe\u200Bhidden");
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--dry-run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(ansiConsole.Output).Contains("U+200B (high-confidence)");
    }

    [Test]
    [Arguments("nul-utf8")]
    [Arguments("invalid-utf8")]
    [Arguments("utf16")]
    public async Task Install_WhenOpaquePayloadHidesControl_BlocksBeforeMutation(string encoding)
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        var sourceFile = Path.Combine(
            workspace.Path,
            sourcePath,
            "dotnet-gitignore",
            "templates",
            "dotnet.gitignore"
        );
        File.WriteAllBytes(
            sourceFile,
            encoding switch
            {
                "nul-utf8" => [0x41, 0x00, 0xE2, 0x80, 0xAE],
                "invalid-utf8" => [0xC3, 0x28, 0xE2, 0x80, 0xAE],
                _ => [0xFF, 0xFE, 0x2E, 0x20],
            }
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenWarningCharacterExists_ReportsAndContinues()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path, templateContents: "safe\u00ADtext");
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
        await Assert.That(ansiConsole.Output).Contains("U+00AD (warning)");
    }

    [Test]
    public async Task Update_WhenMergedContentContainsHighConfidenceFinding_BlocksUntilOverride()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = Path.Combine(workspace.Path, "source");
        const string manifest =
            "id: dotnet-gitignore\nversion: {version}\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: lines\n";
        CreatePack(
            sourcePath,
            "dotnet-v1",
            manifest.Replace("{version}", "1.0.0", StringComparison.Ordinal),
            "base\n"
        );
        CreatePack(
            sourcePath,
            "dotnet-v2",
            manifest.Replace("{version}", "2.0.0", StringComparison.Ordinal),
            "added\u202Econtent\n"
        );
        await ConfigureSourceAsync(workspace, "source");
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var initialState = await ReadStateAsync(workspace.Path);

        var blockedExit = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore@2.0.0"],
            workspace.Path
        );

        await Assert.That(blockedExit).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("base\n");
        await Assert.That(ansiConsole.Output).Contains("U+202E (high-confidence)");

        var allowedExit = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore@2.0.0", "--allow-hidden-characters"],
            workspace.Path
        );

        await Assert.That(allowedExit).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("base\nadded\u202Econtent\n");
    }

    [Test]
    public async Task Audit_WhenInstalledManagedFileHasHiddenCharacter_ReportsWithoutMutation()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path, templateContents: "safe\u202Ehidden");
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--allow-hidden-characters"],
            workspace.Path
        );
        var initialState = await ReadStateAsync(workspace.Path);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        var initialTarget = File.ReadAllBytes(targetPath);
        var outputStart = ansiConsole.Output.Length;

        var exitCode = await workspace.Application.RunAsync(["audit"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.ReadAllBytes(targetPath)).IsEquivalentTo(initialTarget);
        await Assert.That(ansiConsole.Output[outputStart..]).Contains("U+202E (high-confidence)");
        await Assert.That(ansiConsole.Output[outputStart..]).Contains("'.gitignore'");
    }

    [Test]
    [Arguments("local-user")]
    [Arguments("project")]
    [Arguments("global-user")]
    public async Task InstallDryRun_WhenScriptsDenied_ReportsSelectedScopeWithoutExecutionWarning(
        string scopeName
    )
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: command-that-must-not-be-resolved\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var denyArguments = scopeName switch
        {
            "project" => new[] { "trust", "scripts", "deny", "--project" },
            "global-user" => ["trust", "scripts", "deny", "--global"],
            _ => ["trust", "scripts", "deny"],
        };
        await workspace.Application.RunAsync(denyArguments, workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-D", "--scripts", "run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains($"blocked (policy: {scopeName})");
        await Assert.That(ansiConsole.Output).DoesNotContain("Lifecycle script denied by policy");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    [Arguments("local-user")]
    [Arguments("project")]
    [Arguments("global-user")]
    public async Task Scenario_InstallDryRun_ScriptTrustedAtScope_ReportsTrustScope(
        string scopeName
    )
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(
            ansiConsole: ansiConsole,
            trustConfirmer: new AcceptingTrustConfirmer()
        );
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nhooks:\n  preInstall:\n    - type: script\n      command: command-that-must-not-be-resolved\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var trustArguments = scopeName switch
        {
            "project" => new[] { "trust", "source", "local", "--project" },
            "global-user" => ["trust", "source", "local", "--global"],
            _ => ["trust", "source", "local"],
        };
        var trustExitCode = await workspace.Application.RunAsync(trustArguments, workspace.Path);
        var outputStart = ansiConsole.Output.Length;

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--dry-run"],
            workspace.Path
        );
        var output = ansiConsole.Output[outputStart..];

        await Assert.That(trustExitCode).IsEqualTo(0);
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).Contains($"allowed (trust: {scopeName})");
        await Assert
            .That(output)
            .DoesNotContain("inherits environment variables outside the allow-list");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenRequiredParameterUsesShortOption_Succeeds()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  companyName:\n    type: string\n    required: true\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-p", "companyName=Lunaris"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
    }

    [Test]
    public async Task Install_WhenPackManifestContainsWindowsPaths_UsesCanonicalLockPaths()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: 'templates\\dotnet.gitignore'\n    target: 'docs\\adr\\template.md'\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );
        var lockFile = File.ReadAllText(
            Path.Combine(workspace.Path, ProjectStateStore.LockFileName)
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "docs", "adr", "template.md")))
            .IsEqualTo("bin/\nobj/\n");
        await Assert.That(lockFile).Contains("docs/adr/template.md");
        await Assert.That(lockFile).DoesNotContain("\\");
    }

    [Test]
    public async Task Install_WhenRequiredParameterMissing_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  companyName:\n    type: string\n    required: true\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenMultiSelectParameterContainsDuplicate_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  features:\n    type: enum\n    multiple: true\n    values: [api, docker]\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-p", "features=api", "-p", "features=api"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenTemplateRendered_WritesRenderedContentAndDigest()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            RequiredCompanyParameterManifest,
            "{{ companyName }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-p", "companyName=Lunaris Digital Solutions"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("Lunaris Digital Solutions");
        await Assert
            .That(state.RequireValue().LockFile.Packs.Single().ManagedFiles.Single().Sha256)
            .IsEqualTo(
                Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes("Lunaris Digital Solutions"))
                )
            );
    }

    [Test]
    public async Task Install_WhenManagedFileReferenceMissing_WarnsAndWritesFallback()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: docs/index.md\n    template: true\n",
            "{{ files.path 'docs/missing.md' }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "docs", "index.md")))
            .IsEqualTo("docs/missing.md");
        await Assert
            .That(ansiConsole.Output)
            .Contains(
                "warning: Managed file target 'docs/missing.md' could not be resolved while rendering 'docs/index.md'."
            );
    }

    [Test]
    public async Task Scenario_InstallSucceeds_ReportsManagedFileChanges()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var outputStart = ansiConsole.Output.Length;

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );
        var output = ansiConsole.Output[outputStart..];

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).Contains("File changes");
        await Assert.That(output).Contains("Create");
        await Assert.That(output).Contains(".gitignore");
    }

    [Test]
    public async Task Scenario_InstallSuppressesFileChanges_HidesManagedFileChanges()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var outputStart = ansiConsole.Output.Length;

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--no-file-change-output"],
            workspace.Path
        );
        var output = ansiConsole.Output[outputStart..];

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).DoesNotContain("File changes");
    }

    [Test]
    public async Task InstallDryRun_WhenManagedFileReferenceMissing_WarnsWithoutMutation()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: docs/index.md\n    template: true\n",
            "{{ files.relative_path 'docs/missing.md' }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--dry-run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "docs", "index.md"))).IsFalse();
        await Assert
            .That(ansiConsole.Output)
            .Contains(
                "warning: Managed file target 'docs/missing.md' could not be resolved while rendering 'docs/index.md'."
            );
    }

    [Test]
    public async Task ManagedFilePathResolution_InstallUpdateAndDryRun_UsesSameEffectiveTargets()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedManagedPathTemplateSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(
            ["remap", "set", "file", "docs/index.md", ".github/agents/index.md"],
            workspace.Path
        );
        await workspace.Application.RunAsync(
            ["remap", "set", "file", "docs/ref.md", "handbook/ref.md"],
            workspace.Path
        );
        var service = CreatePackLifecycleService(workspace);

        var installPreview = await service.DryRunInstallAsync(
            workspace.Path,
            new PackInstallationRequest(new PackReference("dotnet-gitignore", "1.0.0"), null, false)
        );
        var installPreviewContents = GetPlannedContents(
            installPreview.RequireValue().UpdatePlan,
            ".github/agents/index.md"
        );
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var installedContents = File.ReadAllText(
            Path.Combine(workspace.Path, ".github", "agents", "index.md")
        );

        var updatePreview = await service.DryRunUpdateAsync(
            workspace.Path,
            [new ProjectConfiguration.RequestedPack { Id = "dotnet-gitignore", Version = "2.0.0" }],
            new PackInstallationRequest(new PackReference("dotnet-gitignore", "2.0.0"), null, false)
        );
        var updatePreviewContents = GetPlannedContents(
            updatePreview.RequireValue(),
            ".github/agents/index.md"
        );
        await workspace.Application.RunAsync(["update", "dotnet-gitignore@2.0.0"], workspace.Path);

        await Assert
            .That(installPreviewContents)
            .IsEqualTo("v1:handbook/ref.md|../../handbook/ref.md");
        await Assert.That(installedContents).IsEqualTo(installPreviewContents);
        await Assert
            .That(updatePreviewContents)
            .IsEqualTo("v2:handbook/ref.md|../../handbook/ref.md");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".github", "agents", "index.md")))
            .IsEqualTo(updatePreviewContents);
    }

    [Test]
    public async Task Install_WhenExistingTargetMatchesRenderedContent_AdoptsTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            RequiredCompanyParameterManifest,
            "{{ companyName }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, "Lunaris Digital Solutions");

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-a", "-p", "companyName=Lunaris Digital Solutions"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("Lunaris Digital Solutions");
    }

    [Test]
    public async Task Install_WhenConditionFalse_OmitsTargetAndLockOwnership()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  includeCi:\n    type: bool\n    default: false\nhooks:\n  preInstall:\n    - type: script\n      condition: includeCi\n      command: {ShellExecutable}\n      arguments:\n        - {ShellArgument}\n        - 'echo hook > lifecycle.txt'\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    condition: includeCi\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "lifecycle.txt"))).IsFalse();
        await Assert
            .That(ansiConsole.Output)
            .DoesNotContain("inherits environment variables outside the allow-list");
        await Assert.That(state.RequireValue().LockFile.Packs.Single().ManagedFiles).IsEmpty();
    }

    [Test]
    public async Task Install_WhenTemplateInvalid_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    template: true\n",
            templateContents: "{{ unknownVariable }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenConditionInvalid_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    condition: undeclared\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenMultiSelectUsesScalarCondition_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  features:\n    type: enum\n    multiple: true\n    values: [api, docker]\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    condition: 'features == \"docker\"'\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "-p", "features=docker"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenRenderedManifestWriteFails_RollsBackTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            RequiredCompanyParameterManifest,
            "{{ companyName }}"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await CreatePackLifecycleService(
                workspace,
                new FailingProjectStateStore(workspace.StateStore)
            )
            .InstallAsync(
                workspace.Path,
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", null),
                    null,
                    false
                )
                {
                    Parameters = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["companyName"] = "Lunaris Digital Solutions",
                    },
                }
            );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenPackManifestInvalid_LeavesProjectUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: invalid\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var manifestPath = GetManifestPath(workspace.Path);
        var initialManifest = File.ReadAllText(manifestPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(initialManifest);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenTargetUnowned_LeavesTargetAndManifestUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, "# user owned\n");
        var manifestPath = GetManifestPath(workspace.Path);
        var initialManifest = File.ReadAllText(manifestPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("# user owned\n");
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(initialManifest);
    }

    [Test]
    public async Task Install_WhenExistingTargetMatchesPackContent_AdoptsTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, "bin/\nobj/\n");

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--adopt-existing"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("bin/\nobj/\n");
        await Assert
            .That(state.RequireValue().LockFile.Packs.Single().ManagedFiles)
            .Count()
            .IsEqualTo(1);
    }

    [Test]
    public async Task Install_WhenExistingTargetDiffersFromPackContent_PreservesProjectState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        const string userContent = "# user owned\n";
        File.WriteAllText(targetPath, userContent);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--adopt-existing"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo(userContent);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    private const string UserOwnedContent = "# user owned\r\n\tkeep me\n";

    private const string SkipIfExistsManifest =
        "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    strategy:\n      type: copy\n      method: skip-if-exists\n  - source: templates/dotnet.gitignore\n    target: created.txt\n";

    [Test]
    public async Task Install_WhenSkipIfExistsTargetIsUnmanaged_KeepsFileAndNeverOwnsIt()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path, SkipIfExistsManifest);
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        var createdPath = Path.Combine(workspace.Path, "created.txt");
        File.WriteAllText(targetPath, UserOwnedContent);
        var userBytes = File.ReadAllBytes(targetPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );
        var lockedFiles = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile.Packs.Single()
            .ManagedFiles;

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.ReadAllBytes(targetPath)).IsEquivalentTo(userBytes);
        await Assert.That(File.ReadAllText(createdPath)).IsEqualTo("bin/\nobj/\n");
        await Assert
            .That(lockedFiles.Select(file => file.TargetPath))
            .IsEquivalentTo(["created.txt"]);
        await Assert
            .That(ansiConsole.Output.ReplaceLineEndings(" "))
            .Contains("Skip    .gitignore (already exists and is not managed by LunaPack;");

        var secondInstallExitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );
        var auditExitCode = await workspace.Application.RunAsync(["audit"], workspace.Path);
        var outdatedExitCode = await workspace.Application.RunAsync(
            ["outdated", "--offline"],
            workspace.Path
        );
        var updateExitCode = await workspace.Application.RunAsync(["update"], workspace.Path);

        await Assert.That(secondInstallExitCode).IsEqualTo(1);
        await Assert
            .That(ansiConsole.Output)
            .Contains("Pack 'dotnet-gitignore' is already installed.");
        await Assert.That(auditExitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(outdatedExitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(updateExitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.ReadAllBytes(targetPath)).IsEquivalentTo(userBytes);

        var uninstallExitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(uninstallExitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.ReadAllBytes(targetPath)).IsEquivalentTo(userBytes);
        await Assert.That(File.Exists(createdPath)).IsFalse();
    }

    [Test]
    public async Task Update_WhenSkippedTargetWasDeletedByUser_CreatesAndManagesTargetOnNewVersion()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        const string manifest =
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n    strategy:\n      type: copy\n      method: skip-if-exists\n";
        var sourcePath = Path.Combine(workspace.Path, "source");
        CreatePack(sourcePath, "dotnet-gitignore-v1", manifest, "first\n");
        CreatePack(
            sourcePath,
            "dotnet-gitignore-v2",
            manifest.Replace("1.0.0", "2.0.0", StringComparison.Ordinal),
            "second\n"
        );
        await ConfigureSourceAsync(workspace, "source");
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, UserOwnedContent);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        File.Delete(targetPath);

        var exitCode = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore@2.0.0"],
            workspace.Path
        );
        var lockedTargets = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile.Packs.Single()
            .ManagedFiles.Select(file => file.TargetPath);

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("second\n");
        await Assert.That(lockedTargets).IsEquivalentTo([".gitignore"]);
    }

    [Test]
    public async Task InstallDryRun_WhenSkipIfExistsTargetIsUnmanaged_ReportsSkipWithoutChanges()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path, SkipIfExistsManifest);
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, UserOwnedContent);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--dry-run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert
            .That(ansiConsole.Output.ReplaceLineEndings(" "))
            .Contains("Skip    .gitignore (already exists and is not managed by LunaPack;");
        await Assert.That(ansiConsole.Output).Contains("Create  created.txt");
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo(UserOwnedContent);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "created.txt"))).IsFalse();
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Update_WhenNewSkipIfExistsTargetIsUnmanaged_KeepsFileAndNeverOwnsIt()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        const string firstManifest =
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n";
        var sourcePath = Path.Combine(workspace.Path, "source");
        CreatePack(sourcePath, "dotnet-gitignore-v1", firstManifest, "first\n");
        CreatePack(
            sourcePath,
            "dotnet-gitignore-v2",
            firstManifest.Replace("1.0.0", "2.0.0", StringComparison.Ordinal)
                + "  - source: templates/content.txt\n    target: notes.txt\n    strategy:\n      type: copy\n      method: skip-if-exists\n",
            "second\n"
        );
        await ConfigureSourceAsync(workspace, "source");
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var notesPath = Path.Combine(workspace.Path, "notes.txt");
        File.WriteAllText(notesPath, UserOwnedContent);
        var userBytes = File.ReadAllBytes(notesPath);

        var updateExitCode = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore@2.0.0"],
            workspace.Path
        );
        var lockedPack = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile.Packs.Single();

        await Assert.That(updateExitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(lockedPack.Version).IsEqualTo("2.0.0");
        await Assert
            .That(lockedPack.ManagedFiles.Select(file => file.TargetPath))
            .IsEquivalentTo([".gitignore"]);
        await Assert.That(File.ReadAllBytes(notesPath)).IsEquivalentTo(userBytes);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("second\n");
        await Assert
            .That(ansiConsole.Output.ReplaceLineEndings(" "))
            .Contains("Skip    notes.txt (already exists and is not managed by LunaPack;");

        var uninstallExitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(uninstallExitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.ReadAllBytes(notesPath)).IsEquivalentTo(userBytes);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    [Arguments("overwrite")]
    [Arguments("fail-if-exists")]
    [Arguments("backup-and-overwrite")]
    public async Task Install_WhenOtherCopyMethodTargetIsUnmanaged_FailsAndPreservesProjectState(
        string method
    )
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            $"id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    strategy:\n      type: copy\n      method: {method}\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, UserOwnedContent);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(ansiConsole.Output.ReplaceLineEndings(" "))
            .Contains("already exists and is not managed by LunaPack.");
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo(UserOwnedContent);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    [Arguments("bin/\nobj/\n", true)]
    [Arguments(UserOwnedContent, false)]
    public async Task Install_WhenSkipIfExistsTargetIsAdopted_OwnsOnlyIdenticalContent(
        string existingContent,
        bool expectOwned
    )
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path, SkipIfExistsManifest);
        await ConfigureSourceAsync(workspace, sourcePath);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, existingContent);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--adopt-existing"],
            workspace.Path
        );
        var lockedTargets = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile.Packs.Single()
            .ManagedFiles.Select(file => file.TargetPath)
            .ToList();

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo(existingContent);
        await Assert.That(lockedTargets.Contains(".gitignore")).IsEqualTo(expectOwned);
    }

    [Test]
    public async Task Install_WhenSkipIfExistsTargetIsManagedByAnotherPack_FailsAsBefore()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = Path.Combine(workspace.Path, "source");
        CreatePack(
            sourcePath,
            "owner",
            "id: owner\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: shared.txt\n",
            "owner\n"
        );
        CreatePack(
            sourcePath,
            "other",
            "id: other\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: shared.txt\n    strategy:\n      type: copy\n      method: skip-if-exists\n",
            "other\n"
        );
        await ConfigureSourceAsync(workspace, "source");
        await workspace.Application.RunAsync(["install", "owner"], workspace.Path);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(["install", "other"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(ansiConsole.Output.ReplaceLineEndings(" "))
            .Contains("is already managed by 'owner'.");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "shared.txt")))
            .IsEqualTo("owner\n");
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenPackAlreadyInstalled_LeavesManifestUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var manifestPath = GetManifestPath(workspace.Path);
        var installedManifest = File.ReadAllText(manifestPath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(installedManifest);
    }

    [Test]
    public async Task Install_WhenRequestedVersionUnavailable_SuggestsLatestVersion()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore@3.0.0"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(ansiConsole.Output)
            .Contains("Pack 'dotnet-gitignore' is unavailable at requested version '3.0.0'.");
        await Assert.That(ansiConsole.Output).Contains("Did");
        await Assert.That(ansiConsole.Output).Contains("you mean latest version '2.0.0'?");
    }

    [Test]
    public async Task Install_WhenDestinationAndAdoptionOptionsProvided_AcceptsOptions()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", "docs/guidance", "--adopt-existing"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
    }

    [Test]
    public async Task Install_WhenDestinationProvided_RelocatesAndPersistsDirectPackState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", "docs/guidance"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "guidance", ".gitignore")))
            .IsTrue();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        var projectState = state.RequireValue();
        await Assert
            .That(projectState.Configuration.Packs.Single().Destination)
            .IsEqualTo("docs/guidance");
        var resolvedPack = projectState.LockFile.Packs.Single();
        await Assert.That(resolvedPack.Destination).IsEqualTo("docs/guidance");
        await Assert
            .That(resolvedPack.ManagedFiles.Single().TargetPath)
            .IsEqualTo("docs/guidance/.gitignore");
    }

    [Test]
    public async Task Install_WhenDestinationUsesWindowsSeparators_PersistsCanonicalPaths()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", "docs\\guidance"],
            workspace.Path
        );
        var configuration = File.ReadAllText(
            Path.Combine(workspace.Path, ProjectStateStore.ConfigurationFileName)
        );
        var lockFile = File.ReadAllText(
            Path.Combine(workspace.Path, ProjectStateStore.LockFileName)
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "guidance", ".gitignore")))
            .IsTrue();
        await Assert.That(configuration).DoesNotContain("\\");
        await Assert.That(lockFile).DoesNotContain("\\");
    }

    [Test]
    public async Task Install_WhenCompositePackHasDestination_PreservesDependencyTargets()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateCompositePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "foundation", "--destination", "docs/guidance"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "guidance", "foundation.txt")))
            .IsTrue();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "shared.txt"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "foundation.txt"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenCompositeSetsTransientParameter_RendersFixedValue()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = Path.Combine(workspace.Path, "source");
        CreatePack(
            sourcePath,
            "shared",
            "id: shared\nversion: 1.0.0\nparameters:\n  companyName:\n    type: string\n    required: true\nmanagedFiles:\n  - source: templates/content.txt\n    target: shared.txt\n    template: true\n",
            "{{ companyName }}"
        );
        CreatePack(
            sourcePath,
            "foundation",
            "id: foundation\nversion: 1.0.0\npacks:\n  - id: shared\n    version: 1.0.0\n    parameters:\n      companyName: Lunaris\n",
            "unused"
        );
        await ConfigureSourceAsync(workspace, "source");

        var exitCode = await workspace.Application.RunAsync(
            ["install", "foundation"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "shared.txt")))
            .IsEqualTo("Lunaris");
    }

    [Test]
    public async Task Install_WhenAnyAdoptionTargetDiffers_PreservesEveryTargetAndState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateMultiTargetPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var firstTargetPath = Path.Combine(workspace.Path, "first.txt");
        var secondTargetPath = Path.Combine(workspace.Path, "second.txt");
        File.WriteAllText(firstTargetPath, "first");
        File.WriteAllText(secondTargetPath, "user content");
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "multi-target", "--adopt-existing"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(firstTargetPath)).IsEqualTo("first");
        await Assert.That(File.ReadAllText(secondTargetPath)).IsEqualTo("user content");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "third.txt"))).IsFalse();
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenDestinationIsAbsolute_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", workspace.Path],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenDestinationEscapesProject_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", "../outside"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenDestinationEmpty_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var initialState = await ReadStateAsync(workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", string.Empty],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
    }

    [Test]
    public async Task Install_WhenManifestWriteFails_RollsBackTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await CreatePackLifecycleService(
                workspace,
                new FailingProjectStateStore(workspace.StateStore)
            )
            .InstallAsync(
                workspace.Path,
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", null),
                    null,
                    false
                )
            );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
    }

    [Test]
    public async Task Install_WhenRollbackCannotRemoveTarget_ReportsStateFailureAndPartialProject()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateMultiTargetPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var firstTargetPath = Path.Combine(workspace.Path, "first.txt");
        var secondTargetPath = Path.Combine(workspace.Path, "second.txt");
        var thirdTargetPath = Path.Combine(workspace.Path, "third.txt");
        var faultingFileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        var rollbackFailureInjected = false;
        faultingFileSystem.BeforeDelete = path =>
        {
            if (string.Equals(path, thirdTargetPath, StringComparison.Ordinal))
            {
                rollbackFailureInjected = true;
                throw new IOException("Simulated install rollback failure.");
            }
        };
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var configurationPath = GetManifestPath(workspace.Path);
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialConfiguration = Convert.ToBase64String(File.ReadAllBytes(configurationPath));
        var initialLockFile = Convert.ToBase64String(File.ReadAllBytes(lockFilePath));
        var service = CreatePackLifecycleService(
            workspace,
            new FailingProjectStateStore(workspace.StateStore),
            console,
            faultingFileSystem
        );
        var request = new PackInstallationRequest(
            new PackReference("multi-target", null),
            null,
            false
        );
        var outputStart = ansiConsole.Output.Length;

        var preview = await service.DryRunInstallAsync(workspace.Path, request);
        await Assert.That(preview.IsSuccess).IsTrue();
        await Assert
            .That(GetPlannedContents(preview.RequireValue().UpdatePlan, "third.txt"))
            .IsEqualTo("third");
        await Assert.That(rollbackFailureInjected).IsFalse();
        await Assert
            .That(new[] { firstTargetPath, secondTargetPath, thirdTargetPath }.Any(File.Exists))
            .IsFalse();
        await AssertStateBytesAsync(
            configurationPath,
            lockFilePath,
            initialConfiguration,
            initialLockFile
        );
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .DoesNotContain("Simulated state write failure.");

        var exitCode = await service.InstallAsync(workspace.Path, request);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(rollbackFailureInjected).IsTrue();
        await Assert.That(new[] { firstTargetPath, secondTargetPath }.Any(File.Exists)).IsFalse();
        await Assert.That(File.Exists(thirdTargetPath)).IsTrue();
        await Assert.That(File.ReadAllText(thirdTargetPath)).IsEqualTo("third");
        await AssertStateBytesAsync(
            configurationPath,
            lockFilePath,
            initialConfiguration,
            initialLockFile
        );
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Simulated state write failure.");
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Rollback incomplete; the project may be partially changed.");
        await Assert.That(ansiConsole.Output[outputStart..]).Contains("third.txt");
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Simulated install rollback failure.");
    }

    [Test]
    public async Task Uninstall_WhenTargetMissing_RemovesPackState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        File.Delete(Path.Combine(workspace.Path, ".gitignore"));
        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(state.RequireValue().Configuration.Packs).IsEmpty();
        await Assert.That(state.RequireValue().LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task Uninstall_WhenTargetUnmodified_RemovesRootAndResolvedState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        var projectState = state.RequireValue();
        await Assert.That(projectState.Configuration.Packs).IsEmpty();
        await Assert.That(projectState.LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task Uninstall_WhenSnapshotExceedsLimit_AbortsWithoutDeletingOwnedState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var configured = await workspace.Application.RunAsync(
            ["config", "set", "resource-limits.pack-snapshot-bytes", "1", "--project"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(configured).IsEqualTo(0);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
        await Assert
            .That(state.RequireValue().Configuration.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["dotnet-gitignore"]);
        await Assert
            .That(state.RequireValue().LockFile.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["dotnet-gitignore"]);
    }

    [Test]
    public async Task Uninstall_WhenSharedSectionMergeTarget_RemovesOnlyUninstalledSection()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedSectionMergePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        await workspace.Application.RunAsync(
            ["install", "gitignore-baseline@1.0.0"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var targetContents = File.ReadAllText(Path.Combine(workspace.Path, ".gitignore"));
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(targetContents).DoesNotContain("# dotnet:start");
        await Assert.That(targetContents).Contains("# general:start\n*.temporary\n# general:end");
        await Assert
            .That(state.RequireValue().Configuration.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["gitignore-baseline"]);
    }

    [Test]
    public async Task Uninstall_WhenLinesOrJsonMergeTarget_RetainsTarget()
    {
        foreach (var method in new[] { "lines", "json" })
        {
            using var workspace = new TestWorkspace();
            var sourcePath = CreatePackSource(
                workspace.Path,
                $"id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    strategy:\n      type: merge\n      method: {method}\n"
            );
            await ConfigureSourceAsync(workspace, sourcePath);
            await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);

            var exitCode = await workspace.Application.RunAsync(
                ["uninstall", "dotnet-gitignore"],
                workspace.Path
            );
            var state = await workspace.StateStore.LoadAsync(workspace.Path);

            await Assert.That(exitCode).IsEqualTo(0);
            await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
            await Assert.That(state.RequireValue().Configuration.Packs).IsEmpty();
        }
    }

    [Test]
    public async Task Uninstall_WhenLockUsesUnregisteredMergeMethod_RetainsTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    strategy:\n      type: merge\n      method: lines\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        state.LockFile.Packs.Single().ManagedFiles.Single().Strategy =
            new ProjectLockFile.ManagedFileStrategy { Type = "merge", Method = "future" };
        var saved = await workspace.StateStore.SaveAsync(workspace.Path, state);

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
        await Assert.That(updatedState.Configuration.Packs).IsEmpty();
        await Assert.That(updatedState.LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task Uninstall_WhenPackInstalledAtDestination_RemovesEffectiveTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var destinationPath = Path.Combine(workspace.Path, "docs", "guidance", ".gitignore");
        await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--destination", "docs/guidance"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(destinationPath)).IsFalse();
        await Assert.That(state.RequireValue().Configuration.Packs).IsEmpty();
        await Assert.That(state.RequireValue().LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task Install_WhenDirectoryRemappingSpecified_WritesRemappedTargetAndLockIdentity()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: docs/adr/template.md\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            [
                "install",
                "dotnet-gitignore",
                "--remap-directory",
                "docs/adr=docs/internal/decisions",
            ],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        var managedFile = state.LockFile.Packs.Single().ManagedFiles.Single();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(
                File.Exists(
                    Path.Combine(workspace.Path, "docs", "internal", "decisions", "template.md")
                )
            )
            .IsTrue();
        await Assert.That(managedFile.DeclaredTargetPath).IsEqualTo("docs/adr/template.md");
        await Assert.That(managedFile.TargetPath).IsEqualTo("docs/internal/decisions/template.md");
        await Assert
            .That(ansiConsole.Output)
            .Contains(
                "remap: dotnet-gitignore docs/adr/template.md -> docs/internal/decisions/template.md source: command line"
            );
    }

    [Test]
    public async Task Install_WhenSaveRemapSpecified_PersistsMappingsOnRequestedPack()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(
            workspace.Path,
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: docs/development/template.md\n"
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        initialState.Configuration.Remap = new ProjectConfiguration.Remapping
        {
            Directories = { ["docs"] = "repository-docs" },
        };
        await workspace.StateStore.SaveAsync(workspace.Path, initialState);

        var exitCode = await workspace.Application.RunAsync(
            [
                "install",
                "dotnet-gitignore",
                "--remap-directory",
                "docs/development=docs/04-development",
                "--remap-file",
                "docs/development/template.md=docs/special/template.md",
                "--save-remap",
            ],
            workspace.Path
        );
        var configuration = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .Configuration;
        var remapping = configuration.Packs.Single().Remap.RequireNotNull();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(remapping.Directories["docs/development"])
            .IsEqualTo("docs/04-development");
        await Assert
            .That(remapping.Files["docs/development/template.md"])
            .IsEqualTo("docs/special/template.md");
        await Assert
            .That(configuration.Remap.RequireNotNull().Directories)
            .IsEquivalentTo(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["docs"] = "repository-docs",
                }
            );
    }

    [Test]
    public async Task Install_WhenIgnoredFileRemapSaved_OmitsFileAndLockAndPersistsRemap()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--remap-file", ".gitignore=@ignore", "--save-remap"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(state.LockFile.Packs.Single().ManagedFiles).IsEmpty();
        await Assert
            .That(state.Configuration.Packs.Single().Remap.RequireNotNull().Files[".gitignore"])
            .IsEqualTo(ManagedFileTargetRemapping.IgnoreTarget);
    }

    [Test]
    public async Task Uninstall_WhenTargetInstalledWithFileRemapping_RemovesRecordedEffectiveTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        var remappedTarget = Path.Combine(workspace.Path, "docs", "managed", ".gitignore");

        await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore", "--remap-file", ".gitignore=docs/managed/.gitignore"],
            workspace.Path
        );
        var installedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert
            .That(installedState.LockFile.Packs.Single().ManagedFiles.Single().TargetPath)
            .IsEqualTo("docs/managed/.gitignore");
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(remappedTarget)).IsFalse();
        await Assert.That(state.RequireValue().Configuration.Packs).IsEmpty();
        await Assert.That(state.RequireValue().LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task MoveManagedFile_WhenSourceExists_RelocatesFileAndUpdatesLockTarget()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["mv", ".gitignore", "docs/managed/.gitignore"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "docs", "managed", ".gitignore")))
            .IsEqualTo("bin/\nobj/\n");
        await Assert
            .That(state.LockFile.Packs.Single().ManagedFiles.Single().TargetPath)
            .IsEqualTo("docs/managed/.gitignore");
    }

    [Test]
    public async Task MoveManagedFile_WhenSourceOwnedByLink_UpdatesLinkLockTarget()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        state.Configuration.Sources =
        [
            new ProjectConfiguration.LocalSource { Name = "local", Path = "source" },
        ];
        state.Configuration.Links["agents"] = new ProjectConfiguration.Link
        {
            Includes = ["expert.agent.md"],
            Source = "local",
        };
        state.LockFile.Links["agents"] = new ProjectLockFile.ResolvedLink
        {
            DefinitionSha256 = new string('A', 64),
            Files =
            [
                new ProjectLockFile.LinkFile
                {
                    DeclaredTargetPath = ".github/agents/expert.agent.md",
                    Sha256 = new string('B', 64),
                    SourcePath = "expert.agent.md",
                    TargetPath = ".github/agents/expert.agent.md",
                },
            ],
            SourceIdentity = ConfiguredSourceIdentity.CreateLocal("source"),
            SourceName = "local",
        };
        await workspace.StateStore.SaveAsync(workspace.Path, state);
        var sourceFile = Path.Combine(workspace.Path, ".github", "agents", "expert.agent.md");
        Directory.CreateDirectory(Path.GetDirectoryName(sourceFile).RequireNotNull());
        File.WriteAllText(sourceFile, "expert");

        var exitCode = await CreatePackLifecycleService(workspace)
            .MoveManagedFileAsync(
                workspace.Path,
                ".github/agents/expert.agent.md",
                "docs/agents/expert.agent.md"
            );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(sourceFile)).IsFalse();
        await Assert
            .That(updatedState.LockFile.Links["agents"].Files.Single().TargetPath)
            .IsEqualTo("docs/agents/expert.agent.md");
    }

    [Test]
    public async Task MoveManagedFile_WhenPathsUseCurrentDirectoryAndWindowsSeparators_RelocatesFile()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["mv", ".\\.gitignore", ".\\docs\\managed\\.gitignore"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert
            .That(state.LockFile.Packs.Single().ManagedFiles.Single().TargetPath)
            .IsEqualTo("docs/managed/.gitignore");
    }

    [Test]
    public async Task MoveManagedFile_WhenSourceIsDirectory_RelocatesAllOwnedDescendants()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "selectors"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["mv", "directory-output", "docs/04-development"],
            workspace.Path
        );
        var targets = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile.Packs.Single()
            .ManagedFiles.Where(file =>
                file.DeclaredTargetPath is { } declaredTarget
                && declaredTarget.StartsWith("directory-output/", StringComparison.Ordinal)
            )
            .Select(file => file.TargetPath)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(targets)
            .IsEquivalentTo([
                "docs/04-development/nested/child.txt",
                "docs/04-development/root.txt",
            ]);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "directory-output", "root.txt")))
            .IsFalse();
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "04-development", "root.txt")))
            .IsTrue();
    }

    [Test]
    public async Task MoveManagedFile_WhenSaveRemapSpecified_PersistsDirectoryMapping()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "selectors"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["mv", "directory-output", "docs/04-development", "--save-remap"],
            workspace.Path
        );
        var remapping = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .Configuration.Remap.RequireNotNull();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(remapping.Directories["directory-output"])
            .IsEqualTo("docs/04-development");
    }

    [Test]
    public async Task MoveManagedFile_WhenFileSaveRemapSpecified_PersistsDeclaredFileMapping()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["mv", ".gitignore", "docs/managed/.gitignore", "--save-remap"],
            workspace.Path
        );
        var remapping = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .Configuration.Remap.RequireNotNull();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(remapping.Files[".gitignore"]).IsEqualTo("docs/managed/.gitignore");
    }

    [Test]
    public async Task MoveManagedFile_WhenSourceAlreadyMoved_RebindsLockTarget()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var originalFile = Path.Combine(workspace.Path, ".gitignore");
        var relocatedFile = Path.Combine(workspace.Path, "docs", "managed", ".gitignore");
        Directory.CreateDirectory(Path.GetDirectoryName(relocatedFile).RequireNotNull());
        File.Move(originalFile, relocatedFile);

        var exitCode = await workspace.Application.RunAsync(
            ["mv", ".gitignore", "docs/managed/.gitignore"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.ReadAllText(relocatedFile)).IsEqualTo("bin/\nobj/\n");
        await Assert
            .That(state.LockFile.Packs.Single().ManagedFiles.Single().TargetPath)
            .IsEqualTo("docs/managed/.gitignore");
    }

    [Test]
    public async Task MoveManagedFile_WhenBothFilesExist_RefusesToChangeOwnership()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var relocatedFile = Path.Combine(workspace.Path, "docs", "managed", ".gitignore");
        Directory.CreateDirectory(Path.GetDirectoryName(relocatedFile).RequireNotNull());
        File.WriteAllText(relocatedFile, "existing target");

        var exitCode = await workspace.Application.RunAsync(
            ["mv", ".gitignore", "docs/managed/.gitignore"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("bin/\nobj/\n");
        await Assert.That(File.ReadAllText(relocatedFile)).IsEqualTo("existing target");
        await Assert
            .That(state.LockFile.Packs.Single().ManagedFiles.Single().TargetPath)
            .IsEqualTo(".gitignore");
    }

    [Test]
    public async Task MoveManagedFile_WhenStateSaveFails_RestoresSourceAndLockState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialLockFile = File.ReadAllText(lockFilePath);

        var exitCode = await CreatePackLifecycleService(
                workspace,
                new FailingProjectStateStore(workspace.StateStore)
            )
            .MoveManagedFileAsync(workspace.Path, ".gitignore", "docs/managed/.gitignore");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("bin/\nobj/\n");
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "managed", ".gitignore")))
            .IsFalse();
        await Assert.That(File.ReadAllText(lockFilePath)).IsEqualTo(initialLockFile);
    }

    [Test]
    public async Task MoveManagedFile_WhenDirectoryStateSaveFails_RestoresEverySourceFile()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "selectors"], workspace.Path);
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialLockFile = File.ReadAllText(lockFilePath);

        var exitCode = await CreatePackLifecycleService(
                workspace,
                new FailingProjectStateStore(workspace.StateStore)
            )
            .MoveManagedFileAsync(
                workspace.Path,
                "directory-output",
                "docs/04-development",
                saveRemapping: true
            );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "directory-output", "root.txt")))
            .IsTrue()
            .Because(
                string.Join(
                    ", ",
                    Directory.EnumerateFiles(workspace.Path, "*", SearchOption.AllDirectories)
                )
            );
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "04-development", "root.txt")))
            .IsFalse();
        await Assert.That(File.ReadAllText(lockFilePath)).IsEqualTo(initialLockFile);
    }

    [Test]
    public async Task MoveManagedFile_WhenDirectoryBatchMixesMoveAndRebind_RefusesAllChanges()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "selectors"], workspace.Path);
        var sourceRoot = Path.Combine(workspace.Path, "directory-output");
        var targetRoot = Path.Combine(workspace.Path, "docs", "04-development");
        var manuallyMovedSource = Path.Combine(sourceRoot, "root.txt");
        var manuallyMovedTarget = Path.Combine(targetRoot, "root.txt");
        Directory.CreateDirectory(targetRoot);
        File.Move(manuallyMovedSource, manuallyMovedTarget);

        var exitCode = await CreatePackLifecycleService(workspace)
            .MoveManagedFileAsync(workspace.Path, "directory-output", "docs/04-development");
        var targets = (await workspace.StateStore.LoadAsync(workspace.Path))
            .RequireValue()
            .LockFile.Packs.Single()
            .ManagedFiles.Select(file => file.TargetPath)
            .ToList();

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.Exists(manuallyMovedTarget)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(sourceRoot, "nested", "child.txt"))).IsTrue();
        await Assert.That(targets).Contains("directory-output/root.txt");
        await Assert.That(targets).Contains("directory-output/nested/child.txt");
    }

    [Test]
    public async Task Uninstall_WhenTargetChangesImmediatelyBeforeDelete_DeletesChangedTarget()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureSourceAsync(workspace, CreatePackSource(workspace.Path));
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var target = Path.Combine(workspace.Path, ".gitignore");
        var injected = false;
        var fileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        fileSystem.BeforeDelete = path =>
        {
            if (string.Equals(path, target, StringComparison.Ordinal))
            {
                injected = true;
                File.WriteAllText(target, "in-flight change");
            }
        };
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var service = CreatePackLifecycleService(
            workspace,
            console: console,
            configuredFileSystem: fileSystem
        );
        var request = new PackInstallationRequest(
            new PackReference("dotnet-gitignore", null),
            null,
            false
        );

        var exitCode = await service.UninstallAsync(workspace.Path, request);

        await Assert.That(injected).IsTrue();
        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(File.Exists(target)).IsFalse();
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        await Assert.That(state.LockFile.Packs.Count).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).DoesNotContain("has changed");
    }

    [Test]
    public async Task Uninstall_WhenFileCompensationFails_PropagatesFailureAndLeavesPartialState()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureSourceAsync(workspace, CreatePackSource(workspace.Path));
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var target = Path.Combine(workspace.Path, ".gitignore");
        var manifest = GetManifestPath(workspace.Path);
        var lockPath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialManifest = File.ReadAllBytes(manifest);
        var initialLock = File.ReadAllBytes(lockPath);
        var fileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        fileSystem.BeforeMove = (_, destination, _) =>
        {
            if (string.Equals(destination, target, StringComparison.Ordinal))
            {
                throw new IOException("Simulated uninstall compensation failure.");
            }
        };
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var service = CreatePackLifecycleService(
            workspace,
            new FailingProjectStateStore(workspace.StateStore),
            console,
            fileSystem
        );
        var request = new PackInstallationRequest(
            new PackReference("dotnet-gitignore", null),
            null,
            false
        );
        IOException? failure = null;
        try
        {
            await service.UninstallAsync(workspace.Path, request);
        }
        catch (IOException exception)
        {
            failure = exception;
        }

        await Assert.That(failure?.Message).IsEqualTo("Simulated uninstall compensation failure.");
        await Assert.That(ansiConsole.Output).Contains("Simulated state write failure.");
        await Assert.That(File.Exists(target)).IsFalse();
        await Assert.That(File.ReadAllBytes(manifest).SequenceEqual(initialManifest)).IsTrue();
        await Assert.That(File.ReadAllBytes(lockPath).SequenceEqual(initialLock)).IsTrue();
    }

    [Test]
    public async Task Uninstall_WhenTargetModified_PreservesProjectState()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore"], workspace.Path);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        const string modifiedContent = "# user change\n";
        File.WriteAllText(targetPath, modifiedContent);
        var configurationPath = GetManifestPath(workspace.Path);
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialConfiguration = File.ReadAllText(configurationPath);
        var initialLockFile = File.ReadAllText(lockFilePath);

        var exitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo(modifiedContent);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
        await Assert.That(File.ReadAllText(lockFilePath)).IsEqualTo(initialLockFile);
    }

    [Test]
    public async Task Install_WhenSuccessful_RecordsSha256Digest()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreatePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(state.RequireValue().LockFile.Packs[0].ManagedFiles[0].Sha256)
            .Matches("^[A-F0-9]{64}$");
        await Assert.That(state.RequireValue().LockFile.SchemaVersion).IsEqualTo(1);
        await Assert
            .That(state.RequireValue().LockFile.Packs[0].ManagedFiles[0].DeclaredTargetPath)
            .IsEqualTo(".gitignore");
    }

    [Test]
    public async Task Scenario_InstallAndUpdateSharedMergeTargets_PreservesBothSectionsAndOwners()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedSectionMergePackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var firstInstallExitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore@1.0.0"],
            workspace.Path
        );
        await Assert.That(firstInstallExitCode).IsEqualTo(0);
        var secondInstallDryRun = await CreatePackLifecycleService(workspace)
            .DryRunInstallAsync(
                workspace.Path,
                new PackInstallationRequest(
                    new PackReference("gitignore-baseline", "1.0.0"),
                    null,
                    false
                )
            );
        await Assert.That(secondInstallDryRun.Error).IsNull();
        var secondInstallExitCode = await workspace.Application.RunAsync(
            ["install", "gitignore-baseline@1.0.0"],
            workspace.Path
        );
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        var installedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(secondInstallExitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(targetPath))
            .Contains("# dotnet:start\nbin/\n# dotnet:end");
        await Assert
            .That(File.ReadAllText(targetPath))
            .Contains("# general:start\n*.temporary\n# general:end");
        await Assert.That(installedState.Configuration.Packs).Count().IsEqualTo(2);
        await Assert.That(installedState.LockFile.Packs).Count().IsEqualTo(2);

        var updateExitCode = await CreatePackLifecycleService(workspace)
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "gitignore-baseline",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        var finalContents = File.ReadAllText(targetPath);
        var finalDigest = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(finalContents))
        );

        await Assert.That(updateExitCode).IsEqualTo(0);
        await Assert.That(finalContents).Contains("# dotnet:start\nbin-v2/\n# dotnet:end");
        await Assert.That(finalContents).Contains("# general:start\n*.temporary-v2\n# general:end");
        await Assert.That(updatedState.Configuration.Packs).Count().IsEqualTo(2);
        await Assert.That(updatedState.LockFile.Packs).Count().IsEqualTo(2);
        await Assert
            .That(
                updatedState
                    .LockFile.Packs.SelectMany(pack => pack.ManagedFiles)
                    .Select(managedFile => managedFile.Sha256)
            )
            .IsEquivalentTo([finalDigest, finalDigest]);
    }

    [Test]
    public async Task Update_WhenTargetOwnedByPriorVersion_RefreshesRootsAndCompleteLockGraph()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);

        var exitCode = await CreatePackLifecycleService(workspace)
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("version two");
        var projectState = state.RequireValue();
        await Assert.That(projectState.Configuration.Packs.Single().Version).IsEqualTo("2.0.0");
        await Assert.That(projectState.LockFile.Packs).Count().IsEqualTo(1);
        var resolvedPack = projectState.LockFile.Packs.Single();
        await Assert.That(resolvedPack.Version).IsEqualTo("2.0.0");
        await Assert
            .That(resolvedPack.ManagedFiles.Single().Sha256)
            .IsEqualTo(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("version two"))));
    }

    [Test]
    public async Task Update_WhenNextPackContainsFileLink_WarnsAndCopiesRegularManagedFile()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var outsidePath = Path.Combine(workspace.Path, "outside.txt");
        File.WriteAllText(outsidePath, "private");
        CreateFileLinkOrSkip(
            Path.Combine(workspace.Path, sourcePath, "dotnet-gitignore-v2", "linked.txt"),
            outsidePath
        );

        var exitCode = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert.That(ansiConsole.Output).Contains("Skipping unsupported pack snapshot entry");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("version two");
    }

    [Test]
    public async Task UpdateAndUninstall_WhenScriptsDenied_WarnAndCompleteWithoutScripts()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourceDirectory = Path.Combine(workspace.Path, "source");
        CreatePack(
            sourceDirectory,
            "dotnet-gitignore-v1",
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n",
            "version one"
        );
        CreatePack(
            sourceDirectory,
            "dotnet-gitignore-v2",
            $"id: dotnet-gitignore\nversion: 2.0.0\nhooks:\n  preUpdate:\n    - type: script\n      command: {ShellExecutable}\n      arguments: [{ShellArgument}, 'echo pre-update > lifecycle.txt']\n  postUpdate:\n    - type: script\n      command: {ShellExecutable}\n      arguments: [{ShellArgument}, 'echo post-update >> lifecycle.txt']\n  preUninstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments: [{ShellArgument}, 'echo pre-uninstall >> lifecycle.txt']\n  postUninstall:\n    - type: script\n      command: {ShellExecutable}\n      arguments: [{ShellArgument}, 'echo post-uninstall >> lifecycle.txt']\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n",
            "version two"
        );
        await ConfigureSourceAsync(workspace, "source");
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        await workspace.Application.RunAsync(
            ["trust", "scripts", "deny", "--project"],
            workspace.Path
        );

        var updateExitCode = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );
        var uninstallExitCode = await workspace.Application.RunAsync(
            ["uninstall", "dotnet-gitignore", "--scripts", "run"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(updateExitCode).IsEqualTo(0);
        await Assert.That(uninstallExitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("event preUpdate");
        await Assert.That(ansiConsole.Output).Contains("event postUpdate");
        await Assert.That(ansiConsole.Output).Contains("event preUninstall");
        await Assert.That(ansiConsole.Output).Contains("event postUninstall");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "lifecycle.txt"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        await Assert.That(state.RequireValue().Configuration.Packs).IsEmpty();
        await Assert.That(state.RequireValue().LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task Update_WhenPackAndGlobalRemappingConflict_RetainsLockedEffectiveTarget()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(
            [
                "install",
                "dotnet-gitignore@1.0.0",
                "--remap-file",
                ".gitignore=docs/locked/.gitignore",
            ],
            workspace.Path
        );

        var installedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        installedState.Configuration.Packs.Single().Remap = new ProjectConfiguration.Remapping
        {
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [".gitignore"] = "docs/pack/.gitignore",
            },
        };
        installedState.Configuration.Remap = new ProjectConfiguration.Remapping
        {
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [".gitignore"] = "docs/global/.gitignore",
            },
        };
        await workspace.StateStore.SaveAsync(workspace.Path, installedState);

        var exitCode = await workspace.Application.RunAsync(
            ["update", "dotnet-gitignore"],
            workspace.Path
        );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        var managedFile = updatedState.LockFile.Packs.Single().ManagedFiles.Single();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "docs", "locked", ".gitignore")))
            .IsEqualTo("version two");
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "pack", ".gitignore")))
            .IsFalse();
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "global", ".gitignore")))
            .IsFalse();
        await Assert.That(managedFile.DeclaredTargetPath).IsEqualTo(".gitignore");
        await Assert.That(managedFile.TargetPath).IsEqualTo("docs/locked/.gitignore");
        await Assert
            .That(ansiConsole.Output)
            .Contains(
                "remap: dotnet-gitignore .gitignore -> docs/locked/.gitignore source: lunapack-lock.yml"
            );
    }

    [Test]
    public async Task Update_WhenManagedTargetBecomesIgnored_PreservesFileAndDropsLockOwnership()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        var installExitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore@1.0.0"],
            workspace.Path
        );
        await Assert.That(installExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsTrue();
        var installedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        installedState.Configuration.Remap = new ProjectConfiguration.Remapping
        {
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [".gitignore"] = ManagedFileTargetRemapping.IgnoreTarget,
            },
        };
        await workspace.StateStore.SaveAsync(workspace.Path, installedState);

        var exitCode = await CreatePackLifecycleService(workspace)
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("version one");
        await Assert.That(updatedState.LockFile.Packs.Single().ManagedFiles).IsEmpty();
    }

    [Test]
    public async Task Update_WhenObsoleteManagedTargetModified_PreservesFileAndDropsOwnership()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        File.WriteAllText(
            Path.Combine(workspace.Path, sourcePath, "dotnet-gitignore-v2", "pack.yml"),
            AddRequiredMetadata("id: dotnet-gitignore\nversion: 2.0.0\nmanagedFiles: []\n")
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, "local change");

        var exitCode = await CreatePackLifecycleService(workspace)
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("local change");
        await Assert.That(updatedState.LockFile.Packs.Single().ManagedFiles).IsEmpty();
    }

    [Test]
    public async Task Update_WhenStateSaveFails_DoesNotWarnThatModifiedTargetIsUnmanaged()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        File.WriteAllText(
            Path.Combine(workspace.Path, sourcePath, "dotnet-gitignore-v2", "pack.yml"),
            AddRequiredMetadata("id: dotnet-gitignore\nversion: 2.0.0\nmanagedFiles: []\n")
        );
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var initialState = await ReadStateAsync(workspace.Path);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        File.WriteAllText(targetPath, "local change");
        var outputStart = ansiConsole.Output.Length;
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);

        var exitCode = await CreatePackLifecycleService(
                workspace,
                new FailingProjectStateStore(workspace.StateStore),
                console
            )
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("local change");
        await Assert.That(await ReadStateAsync(workspace.Path)).IsEqualTo(initialState);
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .DoesNotContain("Preserved locally modified target");
    }

    [Test]
    public async Task Update_WhenIgnoredManagedTargetBecomesActive_InstallsAndLocksLatestFile()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        var initialState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        initialState.Configuration.Remap = new ProjectConfiguration.Remapping
        {
            Files = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [".gitignore"] = ManagedFileTargetRemapping.IgnoreTarget,
            },
        };
        await workspace.StateStore.SaveAsync(workspace.Path, initialState);
        var installExitCode = await workspace.Application.RunAsync(
            ["install", "dotnet-gitignore@1.0.0"],
            workspace.Path
        );
        await Assert.That(installExitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, ".gitignore"))).IsFalse();
        var ignoredState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        ignoredState.Configuration.Remap = null;
        await workspace.StateStore.SaveAsync(workspace.Path, ignoredState);

        var exitCode = await CreatePackLifecycleService(workspace)
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );
        var updatedState = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, ".gitignore")))
            .IsEqualTo("version two");
        await Assert.That(updatedState.LockFile.Packs.Single().ManagedFiles).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Update_WhenStateSaveFails_RestoresTargetsAndProjectState()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(
            [
                "install",
                "dotnet-gitignore@1.0.0",
                "--remap-file",
                ".gitignore=docs/managed/.gitignore",
            ],
            workspace.Path
        );
        var configurationPath = GetManifestPath(workspace.Path);
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialConfiguration = File.ReadAllText(configurationPath);
        var initialLockFile = File.ReadAllText(lockFilePath);
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var outputStart = ansiConsole.Output.Length;

        var exitCode = await CreatePackLifecycleService(
                workspace,
                new FailingProjectStateStore(workspace.StateStore),
                console
            )
            .UpdateAsync(
                workspace.Path,
                [
                    new ProjectConfiguration.RequestedPack
                    {
                        Id = "dotnet-gitignore",
                        Version = "2.0.0",
                    },
                ],
                new PackInstallationRequest(
                    new PackReference("dotnet-gitignore", "2.0.0"),
                    null,
                    false
                )
            );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "docs", "managed", ".gitignore")))
            .IsEqualTo("version one");
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
        await Assert.That(File.ReadAllText(lockFilePath)).IsEqualTo(initialLockFile);
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .DoesNotContain("the project may be partially changed");
    }

    [Test]
    public async Task Update_WhenRollbackCannotRestoreTarget_ReportsStateFailureAndPartialProject()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Width = 500;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourcePath = CreateVersionedPackSource(workspace.Path, "version one", "version two");
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(["install", "dotnet-gitignore@1.0.0"], workspace.Path);
        var targetPath = Path.Combine(workspace.Path, ".gitignore");
        var faultingFileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        var targetMoves = 0;
        faultingFileSystem.BeforeMove = (_, destination, _) =>
        {
            if (
                string.Equals(destination, targetPath, StringComparison.Ordinal)
                && ++targetMoves == 2
            )
            {
                throw new IOException("Simulated update rollback failure.");
            }
        };
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var configurationPath = GetManifestPath(workspace.Path);
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialConfiguration = Convert.ToBase64String(File.ReadAllBytes(configurationPath));
        var initialLockFile = Convert.ToBase64String(File.ReadAllBytes(lockFilePath));
        var service = CreatePackLifecycleService(
            workspace,
            new FailingProjectStateStore(workspace.StateStore),
            console,
            faultingFileSystem
        );
        ProjectConfiguration.RequestedPack[] requestedPacks =
        [
            new() { Id = "dotnet-gitignore", Version = "2.0.0" },
        ];
        var request = new PackInstallationRequest(
            new PackReference("dotnet-gitignore", "2.0.0"),
            null,
            false
        );
        var outputStart = ansiConsole.Output.Length;

        var preview = await service.DryRunUpdateAsync(workspace.Path, requestedPacks, request);
        await Assert.That(preview.IsSuccess).IsTrue();
        await Assert
            .That(GetPlannedContents(preview.RequireValue(), ".gitignore"))
            .IsEqualTo("version two");
        await Assert.That(targetMoves).IsEqualTo(0);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("version one");
        await Assert
            .That(Convert.ToBase64String(File.ReadAllBytes(configurationPath)))
            .IsEqualTo(initialConfiguration);
        await Assert
            .That(Convert.ToBase64String(File.ReadAllBytes(lockFilePath)))
            .IsEqualTo(initialLockFile);
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .DoesNotContain("Simulated state write failure.");

        var exitCode = await service.UpdateAsync(workspace.Path, requestedPacks, request);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(targetMoves).IsEqualTo(2);
        await Assert.That(File.ReadAllText(targetPath)).IsEqualTo("version two");
        await Assert
            .That(Convert.ToBase64String(File.ReadAllBytes(configurationPath)))
            .IsEqualTo(initialConfiguration);
        await Assert
            .That(Convert.ToBase64String(File.ReadAllBytes(lockFilePath)))
            .IsEqualTo(initialLockFile);
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Simulated state write failure.");
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Rollback incomplete; the project may be partially changed.");
        await Assert.That(ansiConsole.Output[outputStart..]).Contains(".gitignore");
        await Assert
            .That(ansiConsole.Output[outputStart..])
            .Contains("Simulated update rollback failure.");
    }

    [Test]
    public async Task Install_WhenDirectoryAndGlobSelectorsDeclared_CopiesMatchingFilesRecursively()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "selectors"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "directory-output", "root.txt")))
            .IsEqualTo("directory root");
        await Assert
            .That(
                File.ReadAllText(
                    Path.Combine(workspace.Path, "directory-output", "nested", "child.txt")
                )
            )
            .IsEqualTo("directory child");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "glob-output", "root.json")))
            .IsEqualTo("glob root");
        await Assert
            .That(
                File.ReadAllText(
                    Path.Combine(workspace.Path, "glob-output", "nested", "child.json")
                )
            )
            .IsEqualTo("glob child");
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "glob-output", "nested", "ignored.txt")))
            .IsFalse();
    }

    [Test]
    public async Task Install_WhenDirectorySelectorRemappedByInvocation_WritesRemappedFiles()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "selectors", "--remap-directory", "directory-output=docs/04-development"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        var directoryTargets = state
            .LockFile.Packs.Single()
            .ManagedFiles.Where(file =>
                file.DeclaredTargetPath is { } declaredTargetPath
                && declaredTargetPath.StartsWith("directory-output/", StringComparison.Ordinal)
            )
            .Select(file => file.TargetPath)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "04-development", "root.txt")))
            .IsTrue();
        await Assert
            .That(directoryTargets)
            .IsEquivalentTo([
                "docs/04-development/nested/child.txt",
                "docs/04-development/root.txt",
            ]);
    }

    [Test]
    public async Task Install_WhenDirectoryManagedFileHasConfiguredFileRemapping_WritesRemappedFile()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = CreateSelectorPackSource(workspace.Path);
        await ConfigureSourceAsync(workspace, sourcePath);
        await workspace.Application.RunAsync(
            ["remap", "set", "file", "directory-output/root.txt", "docs/04-development/root.txt"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "selectors"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        var rootFile = state
            .LockFile.Packs.Single()
            .ManagedFiles.Single(file =>
                string.Equals(
                    file.DeclaredTargetPath,
                    "directory-output/root.txt",
                    StringComparison.Ordinal
                )
            );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, "docs", "04-development", "root.txt")))
            .IsTrue();
        await Assert.That(rootFile.TargetPath).IsEqualTo("docs/04-development/root.txt");
    }

    private static async Task ConfigureSourceAsync(TestWorkspace workspace, string sourcePath)
    {
        var initialized = await workspace.StateStore.InitializeAsync(workspace.Path);
        await Assert.That(initialized.IsSuccess).IsTrue();
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", sourcePath],
            workspace.Path
        );
    }

    private static async Task SetPolicyAsync(TestWorkspace workspace, ProjectPolicy policy)
    {
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        var saved = await workspace.StateStore.SaveAsync(
            workspace.Path,
            state with
            {
                Configuration = state.Configuration with { Policy = policy },
            }
        );
        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
    }

    private sealed class AcceptingTrustConfirmer : ITrustConfirmer
    {
        public bool Confirm(string warning) => true;
    }

    private const string RequiredCompanyParameterManifest =
        "id: dotnet-gitignore\nversion: 1.0.0\nparameters:\n  companyName:\n    type: string\n    required: true\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n    template: true\n";

    private static string CreatePackSource(
        string projectDirectory,
        string? manifest = null,
        string templateContents = "bin/\nobj/\n"
    )
    {
        var packDirectory = Path.Combine(projectDirectory, "source", "dotnet-gitignore");
        var templateDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templateDirectory);
        File.WriteAllText(
            Path.Combine(packDirectory, "pack.yml"),
            AddRequiredMetadata(
                manifest
                    ?? "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/dotnet.gitignore\n    target: .gitignore\n"
            )
        );
        File.WriteAllText(Path.Combine(templateDirectory, "dotnet.gitignore"), templateContents);

        return "source";
    }

    private static string CreateVersionedPackSource(
        string projectDirectory,
        string firstContents,
        string secondContents
    )
    {
        var sourcePath = Path.Combine(projectDirectory, "source");
        CreatePack(
            sourcePath,
            "dotnet-gitignore-v1",
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n",
            firstContents
        );
        CreatePack(
            sourcePath,
            "dotnet-gitignore-v2",
            "id: dotnet-gitignore\nversion: 2.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n",
            secondContents
        );

        return "source";
    }

    private static string CreateVersionedManagedPathTemplateSource(string projectDirectory)
    {
        var sourcePath = Path.Combine(projectDirectory, "source");
        CreateManagedPathTemplatePack(sourcePath, "v1", "1.0.0");
        CreateManagedPathTemplatePack(sourcePath, "v2", "2.0.0");
        return "source";
    }

    private static void CreateManagedPathTemplatePack(
        string sourcePath,
        string directoryName,
        string version
    )
    {
        var packDirectory = Path.Combine(sourcePath, $"dotnet-gitignore-{directoryName}");
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);
        File.WriteAllText(
            Path.Combine(packDirectory, "pack.yml"),
            AddRequiredMetadata(
                $"id: dotnet-gitignore\nversion: {version}\nmanagedFiles:\n  - source: templates/index.md\n    target: docs/index.md\n    template: true\n  - source: templates/ref.md\n    target: docs/ref.md\n"
            )
        );
        File.WriteAllText(
            Path.Combine(templatesDirectory, "index.md"),
            $"{directoryName}:{{{{ files.path 'docs/ref.md' }}}}|{{{{ files.relative_path 'docs/ref.md' }}}}"
        );
        File.WriteAllText(Path.Combine(templatesDirectory, "ref.md"), "reference");
    }

    private static string GetPlannedContents(PackUpdatePlan plan, string targetPath)
    {
        var contents = plan
            .Actions.Single(action =>
                string.Equals(
                    action.TargetPathRelativeToProject,
                    targetPath,
                    StringComparison.Ordinal
                )
            )
            .ResultingContents;
        return contents is null
            ? throw new InvalidOperationException($"Target '{targetPath}' has no planned content.")
            : Encoding.UTF8.GetString(contents);
    }

    private static async Task AssertStateBytesAsync(
        string configurationPath,
        string lockFilePath,
        string initialConfiguration,
        string initialLockFile
    )
    {
        await Assert
            .That(Convert.ToBase64String(File.ReadAllBytes(configurationPath)))
            .IsEqualTo(initialConfiguration);
        await Assert
            .That(Convert.ToBase64String(File.ReadAllBytes(lockFilePath)))
            .IsEqualTo(initialLockFile);
    }

    private static string CreateVersionedSectionMergePackSource(string projectDirectory)
    {
        var sourcePath = Path.Combine(projectDirectory, "source");
        CreatePack(
            sourcePath,
            "dotnet-gitignore-v1",
            "id: dotnet-gitignore\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: section\n",
            "# dotnet:start\nbin/\n# dotnet:end\n"
        );
        CreatePack(
            sourcePath,
            "dotnet-gitignore-v2",
            "id: dotnet-gitignore\nversion: 2.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: section\n",
            "# dotnet:start\nbin-v2/\n# dotnet:end\n"
        );
        CreatePack(
            sourcePath,
            "gitignore-baseline-v1",
            "id: gitignore-baseline\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: section\n",
            "# general:start\n*.temporary\n# general:end\n"
        );
        CreatePack(
            sourcePath,
            "gitignore-baseline-v2",
            "id: gitignore-baseline\nversion: 2.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: .gitignore\n    strategy:\n      type: merge\n      method: section\n",
            "# general:start\n*.temporary-v2\n# general:end\n"
        );

        return "source";
    }

    private static PackLifecycleService CreatePackLifecycleService(
        TestWorkspace workspace,
        IProjectStateStore? projectStateStore = null,
        CliConsole? console = null,
        IFileSystem? configuredFileSystem = null
    )
    {
        var fileSystem = configuredFileSystem ?? workspace.FileSystem;
        var packCatalog = new PackCatalog(fileSystem, TestConsole.Create());
        console ??= TestConsole.Create();
        return new PackLifecycleService(
            fileSystem,
            new CompositePackGraphResolver(packCatalog),
            new PackInstallationPlanner(fileSystem, new PackTemplateRenderer(fileSystem)),
            new PackUpdatePlanner(fileSystem),
            new PackUpdateTransaction(fileSystem, console),
            projectStateStore ?? workspace.StateStore,
            console,
            TestGitTransportPolicy.Create(fileSystem, workspace.UserSettingsStore),
            new LifecycleHookPolicyStore(fileSystem, workspace.UserSettingsStore.SettingsDirectory)
        );
    }

    private static string CreateCompositePackSource(string projectDirectory)
    {
        var sourcePath = Path.Combine(projectDirectory, "source");
        CreatePack(
            sourcePath,
            "shared",
            "id: shared\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: shared.txt\n",
            "shared"
        );
        CreatePack(
            sourcePath,
            "foundation",
            "id: foundation\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: foundation.txt\npacks:\n  - id: shared\n    version: 1.0.0\n",
            "foundation"
        );

        return "source";
    }

    private static string CreateSharedTransientPackSource(string projectDirectory)
    {
        var sourcePath = Path.Combine(projectDirectory, "source");
        CreatePack(
            sourcePath,
            "shared",
            "id: shared\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: shared.txt\n",
            "shared"
        );
        CreatePack(
            sourcePath,
            "root-one",
            "id: root-one\nversion: 1.0.0\npacks:\n  - id: shared\n    version: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: root-one.txt\n",
            "root one"
        );
        CreatePack(
            sourcePath,
            "root-two",
            "id: root-two\nversion: 1.0.0\npacks:\n  - id: shared\n    version: 1.0.0\nmanagedFiles:\n  - source: templates/content.txt\n    target: root-two.txt\n",
            "root two"
        );

        return "source";
    }

    private static string CreateMultiTargetPackSource(string projectDirectory)
    {
        var packDirectory = Path.Combine(projectDirectory, "source", "multi-target");
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);
        File.WriteAllText(
            Path.Combine(packDirectory, "pack.yml"),
            AddRequiredMetadata(
                "id: multi-target\nversion: 1.0.0\nmanagedFiles:\n  - source: templates/first.txt\n    target: first.txt\n  - source: templates/second.txt\n    target: second.txt\n  - source: templates/third.txt\n    target: third.txt\n"
            )
        );
        File.WriteAllText(Path.Combine(templatesDirectory, "first.txt"), "first");
        File.WriteAllText(Path.Combine(templatesDirectory, "second.txt"), "second");
        File.WriteAllText(Path.Combine(templatesDirectory, "third.txt"), "third");

        return "source";
    }

    private static void CreatePack(
        string sourcePath,
        string packId,
        string manifest,
        string templateContents
    )
    {
        var packDirectory = Path.Combine(sourcePath, packId);
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);
        File.WriteAllText(Path.Combine(packDirectory, "pack.yml"), AddRequiredMetadata(manifest));
        File.WriteAllText(Path.Combine(templatesDirectory, "content.txt"), templateContents);
    }

    private static string CreateSelectorPackSource(string projectDirectory)
    {
        var packDirectory = Path.Combine(projectDirectory, "source", "selectors");
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(Path.Combine(templatesDirectory, "directory", "nested"));
        Directory.CreateDirectory(Path.Combine(templatesDirectory, "glob", "nested"));
        File.WriteAllText(
            Path.Combine(packDirectory, "pack.yml"),
            "id: selectors\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - directory: templates/directory\n    target: directory-output\n  - glob: templates/glob/**/*.json\n    target: glob-output\n"
        );
        File.WriteAllText(
            Path.Combine(templatesDirectory, "directory", "root.txt"),
            "directory root"
        );
        File.WriteAllText(
            Path.Combine(templatesDirectory, "directory", "nested", "child.txt"),
            "directory child"
        );
        File.WriteAllText(Path.Combine(templatesDirectory, "glob", "root.json"), "glob root");
        File.WriteAllText(
            Path.Combine(templatesDirectory, "glob", "nested", "child.json"),
            "glob child"
        );
        File.WriteAllText(
            Path.Combine(templatesDirectory, "glob", "nested", "ignored.txt"),
            "ignored"
        );

        return "source";
    }

    private static string GetManifestPath(string projectDirectory) =>
        Path.Combine(projectDirectory, ProjectManifestStore.FileName);

    private static void CreateFileLinkOrSkip(string link, string target)
    {
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Skip.Test($"File symbolic links are unavailable: {exception.Message}");
        }
    }

    private static string ShellExecutable => OperatingSystem.IsWindows() ? "cmd" : "/bin/sh";

    private static string ShellArgument => OperatingSystem.IsWindows() ? "/c" : "-c";

    private static string FailureCommand => OperatingSystem.IsWindows() ? "exit /b 7" : "exit 7";

    private static string DeleteManifestCommand =>
        OperatingSystem.IsWindows() ? "del lunapack.yml" : "rm lunapack.yml";

    private static string AddRequiredMetadata(string manifest)
    {
        if (manifest.Contains("\nlicense:", StringComparison.Ordinal))
        {
            return manifest;
        }

        var versionLineEnd = manifest.IndexOf(
            '\n',
            manifest.IndexOf("version:", StringComparison.Ordinal)
        );
        return manifest.Insert(
            versionLineEnd + 1,
            "license: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\n"
        );
    }

    private static async Task<string> ReadStateAsync(string projectDirectory) =>
        string.Concat(
            await File.ReadAllTextAsync(GetManifestPath(projectDirectory)),
            await File.ReadAllTextAsync(
                Path.Combine(projectDirectory, ProjectStateStore.LockFileName)
            )
        );
}
