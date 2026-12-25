using Lunapack.Cli.UnitTests.TestSupport;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Packs;

public sealed class PackUninstallPreviewTests
{
    [Test]
    [Arguments("--dry-run")]
    [Arguments("-D")]
    public async Task UninstallDryRun_WhenDependencyIsUnused_ListsRemovalsWithoutChanges(
        string option
    )
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack("shared", File("shared.txt"));
        preview.WritePack("root-one", $"{File("one.txt")}{Reference("shared")}");
        await preview.RunAsync("install", "root-one");

        var output = await preview.PreviewAsync("uninstall", "root-one", option);

        await Assert
            .That(output)
            .IsEquivalentTo([
                "Uninstall plan",
                "- Remove  root-one@1.0.0",
                "- Remove  shared@1.0.0 (no longer required)",
                "",
                "File changes",
                "- Delete  one.txt",
                "- Delete  shared.txt",
            ]);
    }

    [Test]
    public async Task UninstallDryRun_WhenDependencyIsShared_ListsOnlyTheRequestedPack()
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack("shared", File("shared.txt"));
        preview.WritePack("root-one", $"{File("one.txt")}{Reference("shared")}");
        preview.WritePack("root-two", $"{File("two.txt")}{Reference("shared")}");
        await preview.RunAsync("install", "root-one", "root-two");

        var output = await preview.PreviewAsync("uninstall", "root-one", "-D");

        await Assert
            .That(output)
            .IsEquivalentTo([
                "Uninstall plan",
                "- Remove  root-one@1.0.0",
                "",
                "File changes",
                "- Delete  one.txt",
            ]);
    }

    [Test]
    public async Task UninstallDryRun_WhenPackIsStillRequired_SaysThatItStays()
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack("shared", File("shared.txt"));
        preview.WritePack("root-one", $"{File("one.txt")}{Reference("shared")}");
        await preview.RunAsync("install", "shared");
        await preview.RunAsync("install", "root-one");

        var output = await preview.PreviewAsync("uninstall", "shared", "-D");

        await Assert
            .That(output)
            .IsEquivalentTo([
                "Uninstall plan",
                "= Keep    shared@1.0.0 (required by another pack; only its entry in lunapack.yml is removed)",
            ]);
    }

    [Test]
    public async Task UninstallDryRun_WhenFilesStay_ExplainsWhy()
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack(
            "example",
            $"{File("missing.txt")}{File("lines.txt", "lines")}{File("section.txt", "section")}"
        );
        await preview.RunAsync("install", "example");
        System.IO.File.Delete(Path.Combine(preview.Workspace.Path, "missing.txt"));

        var output = await preview.PreviewAsync("uninstall", "example", "-D");

        await Assert
            .That(output.Skip(3))
            .IsEquivalentTo([
                "File changes",
                "= Forget  missing.txt (already missing)",
                "= Keep    lines.txt (merged content stays)",
                "~ Remove  section.txt (section)",
            ]);
    }

    [Test]
    public async Task UninstallDryRun_WhenTargetIsModified_FailsLikeTheUninstall()
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack("example", File("example.txt"));
        await preview.RunAsync("install", "example");
        System.IO.File.WriteAllText(
            Path.Combine(preview.Workspace.Path, "example.txt"),
            "local edit"
        );

        var (previewExitCode, previewOutput) = await preview.InvokeAsync(
            "uninstall",
            "example",
            "-D"
        );
        var (exitCode, output) = await preview.InvokeAsync("uninstall", "example");

        await Assert.That(previewExitCode).IsEqualTo(1);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(previewOutput)
            .Contains("error: Managed target 'example.txt' has changed.");
        await Assert.That(output).Contains("error: Managed target 'example.txt' has changed.");
    }

    [Test]
    [Arguments("run", "allowed (--scripts run)")]
    [Arguments("skip", "skipped (--scripts skip)")]
    [Arguments("prompt", "confirmation required")]
    public async Task UninstallDryRun_WhenPackHasHooks_ReportsHandlingWithoutRunningThem(
        string scripts,
        string status
    )
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack(
            "example",
            $"{File("example.txt")}hooks:\n  preUninstall:\n    - type: script\n      command: {(OperatingSystem.IsWindows() ? "cmd" : "/bin/sh")}\n      arguments: ['{(OperatingSystem.IsWindows() ? "/c" : "-c")}', 'echo ran > marker.txt']\n"
        );
        await preview.RunAsync("install", "example");

        var output = await preview.PreviewAsync("uninstall", "example", "-D", "--scripts", scripts);

        await Assert
            .That(output.Skip(6))
            .IsEquivalentTo([
                "Lifecycle",
                $"> Scripts    {scripts}",
                "> Pre-hook   example@1.0.0",
                $"    Script       {status}",
            ]);
    }

    [Test]
    public async Task UninstallDryRun_WhenSourceIsGone_ReportsUnavailableHooks()
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack("example", File("example.txt"));
        await preview.RunAsync("install", "example");
        Directory.Delete(Path.Combine(preview.Workspace.Path, "source", "example"), true);

        var output = await preview.PreviewAsync("uninstall", "example", "-D");

        await Assert.That(output).Contains("- Delete  example.txt");
        await Assert.That(output).Contains("! Uninstall hooks are unavailable and would not run");
    }

    [Test]
    public async Task UninstallDryRun_WhenSeveralPacksAreNamed_PlansEachAgainstTheCurrentState()
    {
        using var preview = await PreviewWorkspace.CreateAsync();
        preview.WritePack("shared", File("shared.txt"));
        preview.WritePack("root-one", $"{File("one.txt")}{Reference("shared")}");
        preview.WritePack("root-two", $"{File("two.txt")}{Reference("shared")}");
        await preview.RunAsync("install", "root-one", "root-two");

        var output = await preview.PreviewAsync("uninstall", "root-one", "root-two", "-D");

        await Assert
            .That(output.Count(line => line.Equals("Uninstall plan", StringComparison.Ordinal)))
            .IsEqualTo(2);
        await Assert.That(output).DoesNotContain("- Delete  shared.txt");
    }

    private static string File(string target, string? merge = null) =>
        $"  - source: content.txt\n    target: {target}\n"
        + (
            merge is null
                ? string.Empty
                : $"    strategy:\n      type: merge\n      method: {merge}\n"
        );

    private static string Reference(string id) => $"packs:\n  - id: {id}\n    version: 1.0.0\n";

    private sealed class PreviewWorkspace : IDisposable
    {
        private readonly SpectreTestConsole _console = new();

        private PreviewWorkspace()
        {
            _console.Profile.Width = 500;
            _console.Profile.Capabilities.Interactive = false;
            Workspace = new TestWorkspace(ansiConsole: _console);
        }

        public TestWorkspace Workspace { get; }

        public static async Task<PreviewWorkspace> CreateAsync()
        {
            var preview = new PreviewWorkspace();
            Directory.CreateDirectory(Path.Combine(preview.Workspace.Path, "source"));
            await preview.RunAsync("init");
            await preview.RunAsync("sources", "add", "local", "local", "source");
            return preview;
        }

        public void WritePack(string id, string managedFilesAndRest)
        {
            var directory = Directory.CreateDirectory(Path.Combine(Workspace.Path, "source", id));
            System.IO.File.WriteAllText(
                Path.Combine(directory.FullName, "pack.yml"),
                $"id: {id}\nversion: 1.0.0\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n{managedFilesAndRest}"
            );
            System.IO.File.WriteAllText(
                Path.Combine(directory.FullName, "content.txt"),
                $"# {id}:start\n{id}\n# {id}:end\n"
            );
        }

        public async Task RunAsync(params string[] arguments)
        {
            var (exitCode, output) = await InvokeAsync(arguments);
            await Assert.That(exitCode).IsEqualTo(0).Because(output);
        }

        public async Task<(int ExitCode, string Output)> InvokeAsync(params string[] arguments)
        {
            var start = _console.Output.Length;
            var exitCode = await Workspace.Application.RunAsync(arguments, Workspace.Path);
            return (exitCode, _console.Output[start..]);
        }

        /// <summary>
        /// Runs a preview and checks that it changes nothing outside the user profile.
        /// </summary>
        public async Task<string[]> PreviewAsync(params string[] arguments)
        {
            var before = ReadProject();
            var (exitCode, output) = await InvokeAsync(arguments);

            await Assert.That(exitCode).IsEqualTo(0).Because(output);
            await Assert.That(ReadProject()).IsEqualTo(before);
            return
            [
                .. output
                    .TrimEnd()
                    .ReplaceLineEndings("\n")
                    .Split('\n')
                    .Select(line => line.TrimEnd()),
            ];
        }

        public void Dispose()
        {
            Workspace.Dispose();
            _console.Dispose();
        }

        private string ReadProject() =>
            string.Join(
                '\n',
                Directory
                    .EnumerateFiles(Workspace.Path, "*", SearchOption.AllDirectories)
                    .Select(path => Path.GetRelativePath(Workspace.Path, path))
                    .Where(path => !path.StartsWith("profile", StringComparison.Ordinal))
                    .Order(StringComparer.Ordinal)
                    .Select(path =>
                        $"{path}\n{System.IO.File.ReadAllText(Path.Combine(Workspace.Path, path))}"
                    )
            );
    }
}
