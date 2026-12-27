using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

[Property("FileSystem", "Real")]
public sealed class DependencyPromotionProcessTests
{
    [Test]
    public async Task Install_WhenPreviewingPromotionAsJson_ReportsOnlyTheRequestedRootChange()
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path, withHooksAndRemap: true);
        var target = Path.Combine(workspace.Path, "remapped.txt");
        await File.WriteAllTextAsync(target, "Local edit");
        var history = Path.Combine(
            workspace.Path,
            CliProcess.ProfileDirectoryName,
            ".lunapack",
            "lifecycle-hook-history.jsonl"
        );
        var before = WorkspaceSnapshot.ReadProject(workspace.Path);
        var hookHistory = await File.ReadAllBytesAsync(history);

        var preview = await RunAsync(
            workspace.Path,
            "install",
            "base",
            "--dry-run",
            "--format",
            "json",
            "--scripts",
            "run"
        );

        using var document = JsonDocument.Parse(preview.StandardOutput);
        var plan = document.RootElement.GetProperty("result");
        await Assert.That(plan.GetProperty("outcome").GetString()).IsEqualTo("planned");
        await Assert.That(plan.GetProperty("complete").GetBoolean()).IsTrue();
        var packs = plan.GetProperty("packs");
        await Assert.That(packs.GetArrayLength()).IsEqualTo(1);
        var pack = packs[0];
        await Assert.That(pack.GetProperty("id").GetString()).IsEqualTo("base");
        await Assert.That(pack.GetProperty("change").GetString()).IsEqualTo("promote");
        await Assert.That(pack.GetProperty("direct").GetBoolean()).IsTrue();
        await Assert.That(pack.GetProperty("fromVersion").GetString()).IsEqualTo("1.0.0");
        await Assert.That(pack.GetProperty("toVersion").GetString()).IsEqualTo("1.0.0");
        foreach (var property in new[] { "files", "remappings", "sources", "hooks" })
        {
            await Assert.That(plan.GetProperty(property).GetArrayLength()).IsEqualTo(0);
        }
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(workspace.Path)))
            .IsEqualTo(WorkspaceSnapshot.Format(before));
        await Assert.That(await File.ReadAllBytesAsync(history)).IsEquivalentTo(hookHistory);

        await RunAsync(workspace.Path, "install", "base", "--scripts", "run");

        var promoted = WorkspaceSnapshot.ReadProject(workspace.Path);
        await Assert.That(ReadState(workspace.Path).Configuration).Contains("id: base");
        before.Remove("lunapack.yml");
        promoted.Remove("lunapack.yml");
        await Assert
            .That(WorkspaceSnapshot.Format(promoted))
            .IsEqualTo(WorkspaceSnapshot.Format(before));
        await Assert.That(await File.ReadAllBytesAsync(history)).IsEquivalentTo(hookHistory);
    }

    [Test]
    public async Task Install_WhenDependencyIsLocked_PromotesWithoutRenderingOrRunningHooks()
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path, withHooksAndRemap: true);
        var target = Path.Combine(workspace.Path, "remapped.txt");
        var history = Path.Combine(
            workspace.Path,
            ".lunapack-test-profile",
            ".lunapack",
            "lifecycle-hook-history.jsonl"
        );
        await Assert.That(await File.ReadAllTextAsync(target)).IsEqualTo("Original");
        await File.WriteAllTextAsync(target, "Local edit");
        var catalogManifest = Path.Combine(workspace.Path, "catalog", "base", "pack.yml");
        var manifest = await File.ReadAllTextAsync(catalogManifest);
        var newer = Path.Combine(workspace.Path, "catalog", "newer-base");
        Directory.CreateDirectory(newer);
        await File.WriteAllTextAsync(
            Path.Combine(newer, "pack.yml"),
            manifest.Replace("version: 1.0.0", "version: 2.0.0", StringComparison.Ordinal)
        );
        await File.WriteAllTextAsync(Path.Combine(newer, "content.txt"), "Newer release");
        await File.AppendAllTextAsync(
            Path.Combine(workspace.Path, "lunapack-lock.yml"),
            "\n# Keep the original lock bytes.\n"
        );
        var before = ReadState(workspace.Path);
        var hookHistory = await File.ReadAllBytesAsync(history);

        var preview = await RunAsync(
            workspace.Path,
            "install",
            "base",
            "--dry-run",
            "--scripts",
            "run"
        );
        await Assert.That(preview.StandardOutput).Contains("base@1.0.0");
        await Assert
            .That(preview.StandardOutput)
            .Contains("Add the installed dependency as a requested pack");
        await Assert.That(preview.StandardOutput).DoesNotContain("preInstall");
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);
        await Assert.That(await File.ReadAllTextAsync(target)).IsEqualTo("Local edit");
        await Assert.That(await File.ReadAllBytesAsync(history)).IsEquivalentTo(hookHistory);

        var install = await RunAsync(workspace.Path, "install", "base", "--scripts", "run");
        var promoted = ReadState(workspace.Path);
        await Assert.That(install.StandardOutput).Contains("Added installed dependency 'base'");
        await Assert.That(promoted.Configuration).Contains("id: base");
        await Assert.That(promoted.Configuration).DoesNotContain("version:");
        await Assert.That(promoted.Lock).IsEqualTo(before.Lock);
        await Assert.That(await File.ReadAllTextAsync(target)).IsEqualTo("Local edit");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "base.txt"))).IsFalse();
        await Assert.That(await File.ReadAllBytesAsync(history)).IsEquivalentTo(hookHistory);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Install_WhenCatalogHasSameVersionAtAnotherPath_RequiresLockedPath(
        bool removeLockedRelease
    )
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path);
        var catalog = Path.Combine(workspace.Path, "catalog");
        var lockedRelease = Path.Combine(catalog, "base");
        var duplicate = Path.Combine(catalog, "aaa");
        Directory.CreateDirectory(duplicate);
        File.Copy(Path.Combine(lockedRelease, "pack.yml"), Path.Combine(duplicate, "pack.yml"));
        await File.WriteAllTextAsync(Path.Combine(duplicate, "content.txt"), "Duplicate release");
        if (removeLockedRelease)
        {
            File.Delete(Path.Combine(lockedRelease, "pack.yml"));
        }
        var before = ReadState(workspace.Path);

        var preview = await CliProcess.InvokeAsync(workspace.Path, "install", "base", "--dry-run");
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);
        var install = await CliProcess.InvokeAsync(workspace.Path, "install", "base");

        if (removeLockedRelease)
        {
            foreach (var result in new[] { preview, install })
            {
                await Assert.That(result.ExitCode).IsEqualTo(1);
                await Assert.That(result.StandardOutput).Contains("recorded pack path");
                await Assert
                    .That(result.StandardOutput)
                    .Contains("source and release, then retry.");
            }
            await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);
        }
        else
        {
            await Assert.That(preview.ExitCode).IsEqualTo(0).Because(preview.StandardOutput);
            await Assert.That(preview.StandardOutput).Contains("base@1.0.0");
            await Assert.That(install.ExitCode).IsEqualTo(0).Because(install.StandardOutput);
            await Assert.That(ReadState(workspace.Path).Configuration).Contains("id: base");
            await Assert.That(ReadState(workspace.Path).Lock).IsEqualTo(before.Lock);
        }
        await Assert
            .That(await File.ReadAllTextAsync(Path.Combine(workspace.Path, "base.txt")))
            .IsEqualTo("Original");
    }

    [Test]
    [Arguments("demo", "base")]
    [Arguments("base", "demo")]
    public async Task Uninstall_WhenBothPacksAreRequested_KeepsDependencyUntilLastRootIsRemoved(
        string first,
        string last
    )
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path);
        var before = ReadState(workspace.Path);

        await RunAsync(workspace.Path, "install", "base@1.0.0");
        var promoted = ReadState(workspace.Path);
        await Assert.That(promoted.Configuration).Contains("id: base");
        await Assert.That(promoted.Configuration).Contains("version: 1.0.0");
        await Assert.That(promoted.Lock).IsEqualTo(before.Lock);

        var repeated = await CliProcess.InvokeAsync(workspace.Path, "install", "base");
        await Assert.That(repeated.ExitCode).IsEqualTo(1);
        await Assert.That(repeated.StandardOutput).Contains("already installed");
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(promoted);

        await RunAsync(workspace.Path, "uninstall", first, "--scripts", "skip");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "base.txt"))).IsTrue();
        var remaining = ReadState(workspace.Path);
        await Assert.That(remaining.Configuration).Contains($"id: {last}");
        await Assert.That(remaining.Configuration).DoesNotContain($"id: {first}");
        await Assert.That(remaining.Lock).Contains("id: base");

        await RunAsync(workspace.Path, "uninstall", last, "--scripts", "skip");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "base.txt"))).IsFalse();
        await Assert.That(ReadState(workspace.Path).Lock).DoesNotContain("id: base");
    }

    [Test]
    [Arguments("base@2.0.0", "version '2.0.0'")]
    [Arguments("base --destination elsewhere", "--destination")]
    [Arguments("base --parameter title=Changed", "--parameter")]
    [Arguments("base --prompt-parameters", "--prompt-parameters")]
    [Arguments("base --no-variables", "--no-variables")]
    [Arguments("base --skip-variable title", "--skip-variable")]
    [Arguments("base --remap-file base.txt=other.txt --save-remap", "--remap-file")]
    [Arguments("base --adopt-existing", "--adopt-existing")]
    public async Task Install_WhenPromotionWouldChangeInstallation_RejectsWithoutMutation(
        string request,
        string reason
    )
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path);
        var before = ReadState(workspace.Path);
        var args = request.Split(' ');

        var install = await CliProcess.InvokeAsync(workspace.Path, ["install", .. args]);
        var preview = await CliProcess.InvokeAsync(
            workspace.Path,
            ["install", .. args, "--dry-run"]
        );

        foreach (var result in new[] { install, preview })
        {
            await Assert.That(result.ExitCode).IsEqualTo(1);
            await Assert.That(result.StandardOutput).Contains(reason);
            await Assert.That(result.StandardOutput).Contains("'luna install base'");
        }
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);
        await Assert
            .That(await File.ReadAllTextAsync(Path.Combine(workspace.Path, "base.txt")))
            .IsEqualTo("Original");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Install_WhenPolicyOrSourceIdentityConflicts_RejectsWithoutMutation(
        bool denySource
    )
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path);
        if (denySource)
        {
            await File.AppendAllTextAsync(
                Path.Combine(workspace.Path, "lunapack.yml"),
                "\npolicy:\n  version: 1\n  enforcement: block\n  sources:\n    deny:\n      - type: local\n        path: catalog\n"
            );
        }
        else
        {
            var path = Path.Combine(workspace.Path, "lunapack.yml");
            var configuration = await File.ReadAllTextAsync(path);
            await File.WriteAllTextAsync(
                path,
                configuration.Replace(
                    "path: catalog",
                    "path: other-catalog",
                    StringComparison.Ordinal
                )
            );
        }
        var before = ReadState(workspace.Path);

        var result = await CliProcess.InvokeAsync(workspace.Path, "install", "base");

        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert
            .That(result.StandardOutput)
            .Contains(denySource ? "Project policy blocked" : "Restore the recorded source");
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);
    }

    [Test]
    public async Task Install_WhenAnotherLockedPackLosesItsSource_GuidesRestoration()
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path);
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "other-catalog", "pack.yml"),
            """
            id: extra
            version: 1.0.0
            license: MIT
            author: Example
            """
        );
        await RunAsync(workspace.Path, "sources", "add", "local", "archive", "other-catalog");
        await RunAsync(workspace.Path, "install", "extra");
        var configurationPath = Path.Combine(workspace.Path, "lunapack.yml");
        var configuration = await File.ReadAllTextAsync(configurationPath);
        await File.WriteAllTextAsync(
            configurationPath,
            configuration.Replace("name: archive", "name: replacement", StringComparison.Ordinal)
        );
        var before = ReadState(workspace.Path);

        var preview = await CliProcess.InvokeAsync(workspace.Path, "install", "base", "--dry-run");
        var install = await CliProcess.InvokeAsync(workspace.Path, "install", "base");

        foreach (var result in new[] { preview, install })
        {
            await Assert.That(result.ExitCode).IsEqualTo(1);
            var message = Regex.Replace(
                result.StandardOutput,
                @"\s+",
                " ",
                RegexOptions.NonBacktracking
            );
            await Assert.That(message).Contains("source 'archive' is not configured");
            await Assert
                .That(message)
                .Contains("Restore its original configuration before retrying");
            await Assert.That(message).DoesNotContain("other-catalog");
        }
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);

        await File.WriteAllTextAsync(configurationPath, configuration);
        await RunAsync(workspace.Path, "install", "base");
        var promoted = ReadState(workspace.Path);
        await Assert.That(promoted.Configuration).Contains("id: base");
        await Assert.That(promoted.Lock).IsEqualTo(before.Lock);
    }

    [Test]
    public async Task Install_WhenLockedReleaseIsDependencyOnly_RejectsPromotion()
    {
        using var workspace = new TestWorkspace();
        await InstallDemoAsync(workspace.Path, directInstallable: false);
        var before = ReadState(workspace.Path);

        var result = await CliProcess.InvokeAsync(workspace.Path, "install", "base");

        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.StandardOutput).Contains("not directly installable");
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(before);
    }

    private static async Task InstallDemoAsync(
        string workspace,
        bool withHooksAndRemap = false,
        bool directInstallable = true
    )
    {
        var catalog = Path.Combine(workspace, "catalog");
        var basePack = Path.Combine(catalog, "base");
        var demoPack = Path.Combine(catalog, "demo");
        Directory.CreateDirectory(basePack);
        Directory.CreateDirectory(demoPack);
        Directory.CreateDirectory(Path.Combine(workspace, "other-catalog"));
        var baseManifest = """
            id: base
            version: 1.0.0
            license: MIT
            author: Example
            parameters:
              title:
                type: string
                required: true
            managedFiles:
              - source: content.txt
                target: base.txt
                template: true
            """;
        var demoManifest = """
            id: demo
            version: 1.0.0
            license: MIT
            author: Example
            parameters:
              title:
                type: string
                required: true
            packs:
              - id: base
                version: 1.0.0
            """;
        if (withHooksAndRemap)
        {
            baseManifest +=
                "\nhooks:\n  preInstall:\n    - type: script\n      command: dotnet\n      arguments: [--version]\n";
            demoManifest += "\n    remap:\n      files:\n        base.txt: remapped.txt\n";
        }
        if (!directInstallable)
        {
            baseManifest += "\ndirectInstallable: false\n";
        }
        await File.WriteAllTextAsync(Path.Combine(basePack, "pack.yml"), baseManifest);
        await File.WriteAllTextAsync(Path.Combine(basePack, "content.txt"), "{{ title }}");
        await File.WriteAllTextAsync(Path.Combine(demoPack, "pack.yml"), demoManifest);

        await RunAsync(workspace, "init");
        await RunAsync(workspace, "sources", "add", "local", "local", "catalog");
        await RunAsync(
            workspace,
            "install",
            "demo",
            "--parameter",
            "title=Original",
            "--scripts",
            "run"
        );
    }

    private static (string Configuration, string Lock) ReadState(string workspace) =>
        (
            File.ReadAllText(Path.Combine(workspace, "lunapack.yml")),
            File.ReadAllText(Path.Combine(workspace, "lunapack-lock.yml"))
        );

    private static async Task<CliResult> RunAsync(string workspace, params string[] arguments)
    {
        var result = await CliProcess.InvokeAsync(workspace, arguments);
        await Assert
            .That(result.ExitCode)
            .IsEqualTo(0)
            .Because(result.StandardOutput + result.StandardError);
        return result;
    }
}
