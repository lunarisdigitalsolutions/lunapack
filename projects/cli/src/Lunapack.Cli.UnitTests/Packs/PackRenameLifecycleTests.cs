using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Packs;

public sealed class PackRenameLifecycleTests
{
    [Test]
    public async Task Update_WhenOnlyIdChanged_MigratesManifestAndLock()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("update");

        var state = await fixture.LoadStateAsync();
        var root = state.Configuration.Packs.Single();
        var locked = state.LockFile.Packs.Single();
        await Assert.That(root.Id).IsEqualTo("new");
        await Assert.That(root.Version).IsNull();
        await Assert.That(locked.Id).IsEqualTo("new");
        await Assert.That(locked.Version).IsEqualTo("1.0.0");
        await Assert.That(locked.PackPath).IsEqualTo("new-1.0.0");
        await Assert.That(fixture.ReadFile("old.txt")).IsEqualTo("old 1.0.0");
        await Assert.That(fixture.Output).Contains("Updated 'old' to 'new'");
    }

    [Test]
    public async Task Update_WhenRunAgainAfterMigration_ChangesNothing()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        await fixture.RunAsync("update");
        var migrated = fixture.ReadStateFiles();

        await fixture.RunAsync("update");

        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(migrated);
        await Assert.That(fixture.Output).Contains("No updates are available.");
    }

    [Test]
    [Arguments("old")]
    [Arguments("new")]
    public async Task Update_WhenNamedByEitherId_MigratesAndInstallsLaterVersion(string packId)
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.WritePack("new", "2.0.0", target: "old.txt");

        await fixture.RunAsync("update", packId);

        var locked = (await fixture.LoadStateAsync()).LockFile.Packs.Single();
        await Assert.That(locked.Id).IsEqualTo("new");
        await Assert.That(locked.Version).IsEqualTo("2.0.0");
        await Assert.That(fixture.ReadFile("old.txt")).IsEqualTo("new 2.0.0");
    }

    [Test]
    public async Task Update_WhenPinnedPackWasRenamed_KeepsPin()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old@1.0.0");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("update", "old");

        var root = (await fixture.LoadStateAsync()).Configuration.Packs.Single();
        await Assert.That(root.Id).IsEqualTo("new");
        await Assert.That(root.Version).IsEqualTo("1.0.0");
    }

    [Test]
    public async Task Update_WhenInstalledVersionHasNoCounterpart_FailsWithoutChanges()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.DeletePack("old", "1.0.0");
        fixture.WritePack("new", "2.0.0", replaces: ["old"]);
        var before = fixture.ReadStateFiles();

        var exitCode = await fixture.TryRunAsync("update");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
        await Assert.That(fixture.Output).Contains("same version only");
    }

    [Test]
    [Arguments("update")]
    [Arguments("update old")]
    [Arguments("outdated")]
    public async Task Update_WhenOnlyLaterVersionWasRenamed_FailsWithoutChanges(string command)
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("other", "1.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("install", "other");
        fixture.WritePack("new", "1.1.0", replaces: ["old"]);
        fixture.WritePack("other", "2.0.0");
        var before = fixture.ReadStateFiles();

        var exitCode = await fixture.TryRunAsync(command.Split(' '));

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("version '1.0.0' has no renamed release");
        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
        await Assert.That(fixture.FileExists("old.txt")).IsTrue();
    }

    [Test]
    public async Task Update_WhenOtherRootIsNamedAndLaterVersionWasRenamed_FailsWithoutChanges()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("other", "1.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("install", "other");
        fixture.WritePack("new", "1.1.0", replaces: ["old"]);
        fixture.WritePack("other", "2.0.0");
        var before = fixture.ReadStateFiles();

        var exitCode = await fixture.TryRunAsync("update", "other");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("cannot move to version '1.1.0'");
        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
    }

    [Test]
    [Arguments("1.0.0", null)]
    [Arguments("9.0.0", null)]
    [Arguments("9.0.0", "old")]
    public async Task Update_WhenEarlierSourceHasUnrelatedPack_KeepsLockedSource(
        string foreignVersion,
        string? foreignReplaces
    )
    {
        using var fixture = await RenameFixture.CreateAsync(foreignSource: true);
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.WritePack(
            "new",
            foreignVersion,
            replaces: foreignReplaces is null ? null : [foreignReplaces],
            target: "old.txt",
            content: "foreign",
            source: "foreign"
        );

        await fixture.RunAsync("update");

        var locked = (await fixture.LoadStateAsync()).LockFile.Packs.Single();
        await Assert.That(locked.Id).IsEqualTo("new");
        await Assert.That(locked.Version).IsEqualTo("1.0.0");
        await Assert.That(locked.SourceName).IsEqualTo("local");
        await Assert.That(fixture.ReadFile("old.txt")).IsEqualTo("old 1.0.0");
    }

    [Test]
    public async Task Update_WhenReplacementIsDraft_KeepsOldId()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.WritePack("new", "1.0.0", replaces: ["old"], draft: true);
        var before = fixture.ReadStateFiles();

        await fixture.RunAsync("update");
        await fixture.RunAsync("discover", "--format", "json");

        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
        await Assert.That(fixture.StandardOutput).Contains("\"id\":\"old\"");
        await Assert.That(fixture.StandardOutput).DoesNotContain("\"id\":\"new\"");
    }

    [Test]
    public async Task Update_WhenOtherPackWasRenamed_ReportsNamedPackAsCurrent()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("other", "1.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("install", "other");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("update", "other");

        await Assert.That(fixture.Output).Contains("other 1.0.0 is current.");
        await Assert.That(fixture.Output).DoesNotContain("Updated 'other'");
        await Assert.That(fixture.ReadStateFiles()).Contains("id: new");
    }

    [Test]
    public async Task Install_WhenOldIdRequested_WritesNewId()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new", "1.0.0", replaces: ["old"]);

        await fixture.RunAsync("install", "old");

        var state = await fixture.LoadStateAsync();
        await Assert.That(state.Configuration.Packs.Single().Id).IsEqualTo("new");
        await Assert.That(state.LockFile.Packs.Single().Id).IsEqualTo("new");
        await Assert.That(fixture.Output).Contains("Installed 'new'");
    }

    [Test]
    public async Task Install_WhenOldVersionHasNoCounterpart_Fails()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new", "2.0.0", replaces: ["old"]);

        var exitCode = await fixture.TryRunAsync("install", "old@1.0.0");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("same version only");
        await Assert.That((await fixture.LoadStateAsync()).Configuration.Packs).IsEmpty();
    }

    [Test]
    public async Task Install_WhenRenamedPackIsAlreadyInstalled_ReportsNewId()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new", "1.0.0", replaces: ["old"]);
        await fixture.RunAsync("install", "new");

        var exitCode = await fixture.TryRunAsync("install", "old");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("Pack 'new' is already installed.");
    }

    [Test]
    public async Task Install_WhenOtherInstalledPackWasRenamed_MigratesItToo()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("other", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("install", "other");

        var state = await fixture.LoadStateAsync();
        await Assert
            .That(state.Configuration.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["new", "other"]);
        await Assert
            .That(state.LockFile.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["new", "other"]);
    }

    [Test]
    public async Task Update_WhenDependencyWasRenamed_RewritesLockedReference()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("composite", "1.0.0", dependency: "old");
        await fixture.RunAsync("install", "composite");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("update");

        var state = await fixture.LoadStateAsync();
        var composite = state.LockFile.Packs.Single(pack => pack.Id is "composite");
        await Assert.That(state.Configuration.Packs.Single().Id).IsEqualTo("composite");
        await Assert.That(composite.Packs.Single().Id).IsEqualTo("new");
        await Assert
            .That(state.LockFile.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["composite", "new"]);
    }

    [Test]
    public async Task Install_WhenDependencyIdWasRenamed_LocksNewId()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new", "1.0.0", replaces: ["old"]);
        fixture.WritePack("composite", "1.0.0", dependency: "old");

        await fixture.RunAsync("install", "composite");

        var state = await fixture.LoadStateAsync();
        await Assert
            .That(state.LockFile.Packs.Select(pack => pack.Id))
            .IsEquivalentTo(["composite", "new"]);
        await Assert
            .That(state.LockFile.Packs.Single(pack => pack.Id is "composite").Packs.Single().Id)
            .IsEqualTo("new");
    }

    [Test]
    public async Task Update_WhenPackWasRenamedTwice_UsesLastId()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("first", "1.0.0");
        await fixture.RunAsync("install", "first");
        fixture.DeletePack("first", "1.0.0");
        fixture.WritePack("second", "1.0.0", replaces: ["first"], target: "first.txt");
        fixture.WritePack("third", "1.0.0", replaces: ["second"], target: "first.txt");

        await fixture.RunAsync("update");

        await Assert
            .That((await fixture.LoadStateAsync()).LockFile.Packs.Single().Id)
            .IsEqualTo("third");
    }

    [Test]
    public async Task Update_WhenRenamesFormCycle_FailsWithoutChanges()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.WritePack("old", "1.0.0", replaces: ["new"]);
        fixture.WritePack("new", "1.0.0", replaces: ["old"], target: "old.txt");
        var before = fixture.ReadStateFiles();

        var exitCode = await fixture.TryRunAsync("update");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("cycle");
        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
    }

    [Test]
    public async Task Install_WhenSeveralPacksReplaceRelease_Fails()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new-a", "1.0.0", replaces: ["old"]);
        fixture.WritePack("new-b", "1.0.0", replaces: ["old"]);

        var exitCode = await fixture.TryRunAsync("install", "old");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("Several packs replace 'old@1.0.0'");
    }

    [Test]
    public async Task FindLinkCollision_WhenLinkUsesNewId_ReportsConflict()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        var state = await fixture.LoadStateAsync();
        var renames = new[]
        {
            new Cli.Catalog.PackRename(
                "old",
                "new",
                "1.0.0",
                "local",
                state.LockFile.Packs.Single().SourceIdentity.RequireNotNull()
            ),
        };
        var linked = state with
        {
            LockFile = state.LockFile with
            {
                Links = new(StringComparer.Ordinal)
                {
                    ["new"] = new()
                    {
                        DefinitionSha256 = "hash",
                        SourceIdentity = renames[0].SourceIdentity,
                        SourceName = "local",
                    },
                },
            },
        };

        var collision = Cli.Packs.Planning.PackRenameMigrator.FindLinkCollision(linked, renames);

        await Assert.That(collision).IsNotNull();
        await Assert.That(collision!).Contains("a link already uses that name");
        await Assert
            .That(Cli.Packs.Planning.PackRenameMigrator.FindLinkCollision(state, renames))
            .IsNull();
    }

    [Test]
    public async Task Commands_WhenReadOnly_ReportRenameAndLeaveStateUnchanged()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        var before = fixture.ReadStateFiles();

        await fixture.RunAsync("outdated");
        await Assert.That(fixture.Output).Contains("old -> new");
        await fixture.RunAsync("update", "--dry-run");
        await Assert.That(fixture.Output).Contains("old@1.0.0 -> new@1.0.0");
        await fixture.RunAsync("inspect", "old");
        await Assert.That(fixture.Output).Contains("renamed to 'new");

        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
    }

    [Test]
    [Arguments("discover")]
    [Arguments("search")]
    public async Task Browse_WhenOldReleaseStillExists_ShowsOnlyNewPack(string command)
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("legacy-pack", "1.0.0");
        fixture.WritePack("modern-pack", "1.0.0", replaces: ["legacy-pack"]);
        string[] arguments = command is "search"
            ? ["search", "legacy-pack", "--format", "json"]
            : ["discover", "--show-all", "--format", "json"];

        await fixture.RunAsync(arguments);

        await Assert.That(fixture.StandardOutput).Contains("\"id\":\"modern-pack\"");
        await Assert.That(fixture.StandardOutput).Contains("\"replaces\":[\"legacy-pack\"]");
        await Assert.That(fixture.StandardOutput).DoesNotContain("\"id\":\"legacy-pack\"");
    }

    [Test]
    public async Task Update_WhenBothIdsAreInstalled_MergesThem()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("new", "1.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("install", "new");
        fixture.DeletePack("old", "1.0.0");
        fixture.WritePack("new", "1.0.0", replaces: ["old"]);

        await fixture.RunAsync("update");

        var state = await fixture.LoadStateAsync();
        await Assert.That(state.Configuration.Packs.Single().Id).IsEqualTo("new");
        await Assert.That(state.LockFile.Packs.Single().Id).IsEqualTo("new");
        await Assert.That(fixture.FileExists("old.txt")).IsFalse();
        await Assert.That(fixture.FileExists("new.txt")).IsTrue();
    }

    [Test]
    public async Task Update_WhenBothIdsDiffer_FailsAndNamesBoth()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("new", "2.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("install", "new");
        fixture.RenamePack("old", "new", "1.0.0");
        var before = fixture.ReadStateFiles();

        var exitCode = await fixture.TryRunAsync("update");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("Packs 'old' and 'new' are the same pack");
        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
    }

    [Test]
    public async Task Update_WhenRenamed_KeepsRemapDestinationAndTrust()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old", "--remap-file", "old.txt=custom.txt");
        await fixture.RunAsync("trust", "pack", "old", "--source", "local", "--project");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("update");

        var state = await fixture.LoadStateAsync();
        await Assert.That(fixture.FileExists("custom.txt")).IsTrue();
        await Assert.That(fixture.FileExists("old.txt")).IsFalse();
        await Assert.That(state.Configuration.Trust.Packs.Single().Id).IsEqualTo("new");
    }

    [Test]
    public async Task Update_WhenRenameHasSameVersion_RunsNoHooks()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.DeletePack("old", "1.0.0");
        fixture.WritePack(
            "new",
            "1.0.0",
            replaces: ["old"],
            target: "old.txt",
            hooks: ["preInstall", "preUpdate", "postUpdate", "postInstall"]
        );

        await fixture.RunAsync("update", "--scripts", "run");

        await Assert.That(fixture.FileExists("hooks.log")).IsFalse();
    }

    [Test]
    public async Task Update_WhenRenameHasLaterVersion_RunsOnlyUpdateHooks()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.WritePack(
            "new",
            "2.0.0",
            target: "old.txt",
            hooks: ["preInstall", "preUpdate", "postUpdate", "postInstall", "preUninstall"]
        );

        await fixture.RunAsync("update", "--scripts", "run");

        var hooks = fixture
            .ReadFile("hooks.log")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        await Assert.That(hooks).IsEquivalentTo(["preUpdate", "postUpdate"]);
    }

    [Test]
    public async Task Update_WhenUserTrustsOldId_CarriesApprovalAndRunsHooks()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("other", "1.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("install", "other");
        await fixture.RunAsync("trust", "pack", "old", "--source", "local");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.RenamePack("other", "another", "1.0.0");
        fixture.WritePack("new", "2.0.0", target: "old.txt", hooks: ["preUpdate"]);

        await fixture.RunAsync("update", "--dry-run");
        var idsAfterDryRun = await fixture.LoadUserTrustedIdsAsync();
        await fixture.RunAsync("update");

        await Assert.That(idsAfterDryRun).IsEquivalentTo(["old"]);
        await Assert.That(await fixture.LoadUserTrustedIdsAsync()).IsEquivalentTo(["old", "new"]);
        await Assert.That(fixture.FileExists("hooks.log")).IsTrue();
    }

    [Test]
    public async Task Complete_WhenOldReleaseStillExists_SuggestsOnlyNewId()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("sample-old", "1.0.0");
        fixture.WritePack("sample-new", "1.0.0", replaces: ["sample-old"]);
        const string CommandLine = "luna install sample";

        await fixture.RunAsync("complete", "--position", $"{CommandLine.Length}", CommandLine);

        await Assert.That(fixture.StandardOutput).Contains("sample-new");
        await Assert.That(fixture.StandardOutput).DoesNotContain("sample-old");
    }

    [Test]
    public async Task Update_WhenUserDeniesScripts_KeepsDenial()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        await fixture.RunAsync("trust", "pack", "old", "--source", "local");
        await fixture.RunAsync("trust", "scripts", "deny");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.WritePack("new", "2.0.0", target: "old.txt", hooks: ["preUpdate"]);

        await fixture.TryRunAsync("update");

        var settings = await fixture.LoadUserSettingsAsync();
        await Assert.That(settings.Projects.Values.Single().Deny?.Scripts).IsTrue();
        await Assert.That(fixture.FileExists("hooks.log")).IsFalse();
    }

    [Test]
    [Arguments("preUpdate")]
    [Arguments("postUpdate")]
    public async Task Update_WhenHookFails_RestoresOldId(string hook)
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.WritePack("new", "2.0.0", target: "old.txt", hooks: [hook], failHooks: true);
        await fixture.RunAsync("trust", "pack", "old", "--source", "local");
        var before = fixture.ReadStateFiles();

        var exitCode = await fixture.TryRunAsync("update", "--scripts", "run");

        await Assert.That(exitCode).IsNotEqualTo(0);
        await Assert.That(fixture.ReadStateFiles()).IsEqualTo(before);
        await Assert.That(fixture.ReadFile("old.txt")).IsEqualTo("old 1.0.0");
        await Assert.That(await fixture.LoadUserTrustedIdsAsync()).IsEquivalentTo(["old"]);
    }

    [Test]
    [Arguments("old")]
    [Arguments("new")]
    public async Task Uninstall_WhenPackWasRenamed_AcceptsEitherId(string packId)
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");

        await fixture.RunAsync("uninstall", packId);

        var state = await fixture.LoadStateAsync();
        await Assert.That(state.Configuration.Packs).IsEmpty();
        await Assert.That(state.LockFile.Packs).IsEmpty();
        await Assert.That(fixture.FileExists("old.txt")).IsFalse();
    }

    [Test]
    public async Task Update_WhenManagedFileWasModified_KeepsUserContent()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        await fixture.RunAsync("install", "old");
        fixture.RenamePack("old", "new", "1.0.0");
        fixture.WriteFile("old.txt", "user content");

        await fixture.TryRunAsync("update");

        await Assert.That(fixture.ReadFile("old.txt")).IsEqualTo("user content");
    }

    [Test]
    public async Task Validate_WhenOldIdRequested_ReportsRenameAndValidatesTarget()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new", "1.0.0", replaces: ["old"]);

        await fixture.RunAsync("validate", "old");

        await Assert.That(fixture.Output).Contains("renamed to 'new");
        await Assert.That(fixture.Output).Contains("new@1.0.0 is valid.");
        await Assert.That(fixture.Output).Contains("Unable to verify that 'old@1.0.0' existed");
        await fixture.RunAsync("validate", "old", "--format", "json");
        await Assert.That(fixture.StandardOutput).Contains("\"newId\":\"new\"");
    }

    [Test]
    public async Task Validate_WhenSourceStillContainsOldRelease_Fails()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("old", "1.0.0");
        fixture.WritePack("old", "1.1.0");
        fixture.WritePack("new", "1.0.0", replaces: ["old"]);

        var exitCode = await fixture.TryRunAsync("validate", "new");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("still contains 'old@1.0.0'");
        await Assert.That(fixture.Output).Contains("versions of 'old' are not renamed: 1.1.0");
    }

    [Test]
    public async Task Validate_WhenSeveralPacksReplaceRelease_Fails()
    {
        using var fixture = await RenameFixture.CreateAsync();
        fixture.WritePack("new-a", "1.0.0", replaces: ["old"]);
        fixture.WritePack("new-b", "1.0.0", replaces: ["old"]);

        var exitCode = await fixture.TryRunAsync("validate", "new-a");

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Output).Contains("Several packs replace");
    }

    private sealed class RenameFixture : IDisposable
    {
        private readonly SpectreTestConsole _console = new();
        private readonly TestWorkspace _workspace;
        private int _outputStart;

        private RenameFixture()
        {
            _console.Profile.Width = 400;
            _workspace = new TestWorkspace(
                ansiConsole: _console,
                trustConfirmer: new AcceptingTrustConfirmer()
            );
        }

        public string Output => _console.Output[_outputStart..];

        public string StandardOutput { get; private set; } = string.Empty;

        public static async Task<RenameFixture> CreateAsync(bool foreignSource = false)
        {
            var fixture = new RenameFixture();
            Directory.CreateDirectory(Path.Combine(fixture._workspace.Path, "source"));
            await fixture.RunAsync("init");
            if (foreignSource)
            {
                Directory.CreateDirectory(Path.Combine(fixture._workspace.Path, "foreign"));
                await fixture.RunAsync("sources", "add", "local", "foreign", "foreign");
            }

            await fixture.RunAsync("sources", "add", "local", "local", "source");
            return fixture;
        }

        public void WritePack(
            string id,
            string version,
            string[]? replaces = null,
            string? target = null,
            string? dependency = null,
            string[]? hooks = null,
            bool failHooks = false,
            string? content = null,
            string source = "source",
            bool draft = false
        )
        {
            var directory = GetPackDirectory(id, version, source);
            Directory.CreateDirectory(directory);
            var manifest =
                $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: Test Author\n"
                + (draft ? "draft: true\n" : string.Empty)
                + (
                    replaces is null
                        ? string.Empty
                        : $"replaces:\n{string.Concat(replaces.Select(item => $"  - {item}\n"))}"
                )
                + (
                    dependency is null
                        ? string.Empty
                        : $"packs:\n  - id: {dependency}\n    version: 1.0.0\n"
                )
                + (
                    hooks is null
                        ? string.Empty
                        : $"hooks:\n{string.Concat(hooks.Select(hook => FormatHook(hook, failHooks)))}"
                )
                + $"managedFiles:\n  - source: content.txt\n    target: {target ?? $"{id}.txt"}\n";
            File.WriteAllText(Path.Combine(directory, "pack.yml"), manifest);
            File.WriteAllText(Path.Combine(directory, "content.txt"), content ?? $"{id} {version}");
        }

        /// <summary>Removes the old folder, as an author does when renaming a pack.</summary>
        public void RenamePack(string oldId, string newId, string version)
        {
            DeletePack(oldId, version);
            WritePack(
                newId,
                version,
                replaces: [oldId],
                target: $"{oldId}.txt",
                content: $"{oldId} {version}"
            );
        }

        public void DeletePack(string id, string version) =>
            Directory.Delete(GetPackDirectory(id, version), recursive: true);

        public async Task RunAsync(params string[] arguments)
        {
            var exitCode = await TryRunAsync(arguments);
            await Assert.That(exitCode).IsEqualTo(0).Because(Output);
        }

        public async Task<int> TryRunAsync(params string[] arguments)
        {
            _outputStart = _console.Output.Length;
            using var output = new StringWriter();
            var exitCode = await _workspace.Application.RunAsync(
                arguments,
                _workspace.Path,
                output
            );
            StandardOutput = output.ToString();
            return exitCode;
        }

        public async Task<ProjectState> LoadStateAsync() =>
            (await _workspace.StateStore.LoadAsync(_workspace.Path)).RequireValue();

        public async Task<UserSettings> LoadUserSettingsAsync() =>
            (await _workspace.UserSettingsStore.LoadAsync()).RequireValue();

        public async Task<IReadOnlyList<string>> LoadUserTrustedIdsAsync() =>
            [
                .. (await LoadUserSettingsAsync())
                    .Projects.Values.Single()
                    .Packs.Select(pack => pack.Id),
            ];

        public string ReadStateFiles() =>
            ReadFile(ProjectManifestStore.FileName) + ReadFile(ProjectStateStore.LockFileName);

        public string ReadFile(string path) =>
            File.ReadAllText(Path.Combine(_workspace.Path, path));

        public void WriteFile(string path, string content) =>
            File.WriteAllText(Path.Combine(_workspace.Path, path), content);

        public bool FileExists(string path) => File.Exists(Path.Combine(_workspace.Path, path));

        public void Dispose()
        {
            _workspace.Dispose();
            _console.Dispose();
        }

        private string GetPackDirectory(string id, string version, string source = "source") =>
            Path.Combine(_workspace.Path, source, $"{id}-{version}");

        private static string FormatHook(string name, bool fail)
        {
            var (shell, argument) = OperatingSystem.IsWindows() ? ("cmd", "/c") : ("/bin/sh", "-c");
            var command =
                !fail ? $"echo {name}>> hooks.log"
                : OperatingSystem.IsWindows() ? "exit /b 7"
                : "exit 7";
            return $"  {name}:\n    - type: script\n      command: {shell}\n      arguments:\n        - {argument}\n        - '{command}'\n";
        }

        private sealed class AcceptingTrustConfirmer : ITrustConfirmer
        {
            public bool Confirm(string warning) => true;
        }
    }
}
