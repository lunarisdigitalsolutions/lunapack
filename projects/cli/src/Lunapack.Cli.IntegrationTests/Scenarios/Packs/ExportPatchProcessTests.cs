using System.Diagnostics;
using System.IO.Abstractions;
using System.Text;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

[Property("FileSystem", "Real")]
public sealed class ExportPatchProcessTests
{
    [Test]
    public async Task Export_RoundTripsRemappedEditAgainstPackSource()
    {
        using var workspace = new TestWorkspace();
        using var recipient = new TestWorkspace();
        const string middle = "one\r\ntwo\r\nthree\r\nfour\r\nfive\r\nsix\r\nseven\r\n";
        const string baseline = "first\r\nold\r\n" + middle + "last";
        const string edited = "first\r\nnew é\r\n" + middle + "last\r\n";
        var source = await InstallAsync(workspace.Path, baseline);
        var target = Path.Combine(workspace.Path, "local name.txt");
        await File.WriteAllTextAsync(target, edited);
        var before = WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(workspace.Path));

        var first = await RunAsync(workspace.Path, "export-patch", "example");
        var second = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(first.StandardOutput).IsEqualTo(second.StandardOutput);
        await Assert.That(first.StandardOutput).Contains("LunaPack: example@1.0.0");
        await Assert.That(first.StandardOutput).Contains("LunaPack-Baseline-SHA256:");
        await Assert.That(first.StandardOutput).DoesNotContain("local name.txt");
        await Assert.That(first.StandardOutput).DoesNotContain("four");
        await Assert.That(first.StandardError).IsEmpty();
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(workspace.Path)))
            .IsEqualTo(before);
        await Assert.That(await File.ReadAllTextAsync(source)).IsEqualTo(baseline);

        await RunGitAsync(recipient.Path, "init");
        var recipientPack = Directory.CreateDirectory(
            Path.Combine(recipient.Path, "pack directory")
        );
        var receivedFile = Path.Combine(recipientPack.FullName, "pack café.txt");
        await File.WriteAllTextAsync(receivedFile, baseline);
        await File.WriteAllTextAsync(
            Path.Combine(recipient.Path, "received.patch"),
            first.StandardOutput
        );
        await RunGitAsync(recipient.Path, "apply", "--directory=pack directory", "received.patch");
        await Assert
            .That(Convert.ToHexString(await File.ReadAllBytesAsync(receivedFile)))
            .IsEqualTo(Convert.ToHexString(Encoding.UTF8.GetBytes(edited)));
    }

    [Test]
    public async Task Export_SkipsChangedMutableBaselineAndProjectDeletion()
    {
        using var workspace = new TestWorkspace();
        var source = await InstallAsync(workspace.Path, "original baseline");
        var target = Path.Combine(workspace.Path, "local name.txt");
        await File.WriteAllTextAsync(source, "wrong replacement baseline");
        await File.WriteAllTextAsync(target, "local change");

        var drift = await RunAsync(workspace.Path, "export-patch", "example");

        await Assert.That(drift.StandardOutput).IsEmpty();
        await Assert.That(drift.StandardError).Contains("locked digest");
        await Assert.That(drift.StandardError).DoesNotContain("wrong replacement baseline");

        File.Delete(target);
        var deletion = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(deletion.StandardOutput).IsEmpty();
        await Assert.That(deletion.StandardError).Contains("deletion");
        await Assert.That(File.Exists(target)).IsFalse();
    }

    [Test]
    public async Task Export_DoesNotUseTheSameReleaseFromADifferentPackPath()
    {
        using var workspace = new TestWorkspace();
        await InstallAsync(workspace.Path, "original baseline");
        var catalog = Path.Combine(workspace.Path, "catalog");
        Directory.Move(Path.Combine(catalog, "example"), Path.Combine(catalog, "relocated"));
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "local name.txt"),
            "local change"
        );

        var patch = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(patch.StandardOutput).IsEmpty();
        await Assert.That(patch.StandardError).Contains("at the recorded path");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Export_WhenManifestChangesWithEqualBaselineBytes_SkipsLocalEdit(
        bool originalWasTemplate
    )
    {
        using var workspace = new TestWorkspace();
        const string baseline = "same original bytes";
        var source = await InstallAsync(workspace.Path, baseline, originalWasTemplate);
        var pack = Path.GetDirectoryName(source)!;
        var manifestPath = Path.Combine(pack, "pack.yml");
        var manifest = await File.ReadAllTextAsync(manifestPath);
        var replacementManifest = originalWasTemplate
            ? manifest.Replace("template: true", "template: false", StringComparison.Ordinal)
            : manifest.Replace(
                Path.GetFileName(source),
                "replacement.txt",
                StringComparison.Ordinal
            );
        await File.WriteAllTextAsync(Path.Combine(pack, "replacement.txt"), baseline);
        await File.WriteAllTextAsync(manifestPath, replacementManifest);
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "local name.txt"),
            "local change"
        );

        var patch = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(patch.StandardOutput).IsEmpty();
        await Assert.That(patch.StandardError).Contains("locked manifest digest");
    }

    [Test]
    public async Task Export_WhenLegacyLocalLockHasNoEvidence_SkipsAndLeavesLockReadable()
    {
        using var workspace = new TestWorkspace();
        await InstallAsync(workspace.Path, "original baseline");
        var lockPath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var installedLock = await File.ReadAllLinesAsync(lockPath);
        var legacyLock = installedLock.Where(line =>
            !line.TrimStart().StartsWith("localManifestSha256:", StringComparison.Ordinal)
            && !line.TrimStart().StartsWith("localCopySourcePath:", StringComparison.Ordinal)
        );
        await File.WriteAllLinesAsync(lockPath, legacyLock);
        var before = await File.ReadAllTextAsync(lockPath);
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "local name.txt"),
            "local change"
        );

        var patch = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(patch.StandardOutput).IsEmpty();
        await Assert.That(patch.StandardError).Contains("predates source evidence");
        await Assert.That(await File.ReadAllTextAsync(lockPath)).IsEqualTo(before);
    }

    [Test]
    public async Task Export_WhenFlattenedSourceMoves_DoesNotUseAnotherFileWithTheSameBytes()
    {
        using var workspace = new TestWorkspace();
        const string baseline = "same original bytes";
        var source = await CreatePackAsync(Path.Combine(workspace.Path, "catalog"), baseline);
        var pack = Path.GetDirectoryName(source)!;
        var sources = Directory.CreateDirectory(Path.Combine(pack, "files", "original"));
        var original = Path.Combine(sources.FullName, "selected.txt");
        await File.WriteAllTextAsync(original, baseline);
        await File.AppendAllTextAsync(
            Path.Combine(pack, "pack.yml"),
            "\n  - directory: files\n    target: dest\n    flatten: true\n"
        );
        await RunAsync(workspace.Path, "init");
        await RunAsync(workspace.Path, "sources", "add", "local", "catalog", "catalog");
        await RunAsync(workspace.Path, "install", "example");
        var moved = Directory.CreateDirectory(Path.Combine(pack, "files", "moved"));
        File.Move(original, Path.Combine(moved.FullName, "selected.txt"));
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "dest", "selected.txt"), "edit");
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "declared.txt"), "other edit");

        var patch = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(patch.StandardOutput).Contains("+other edit\n");
        await Assert.That(patch.StandardOutput).DoesNotContain("selected.txt");
        await Assert.That(patch.StandardError).Contains("locked baseline file is missing");
    }

    [Test]
    public async Task Export_WhenCatalogHasAnUnrelatedLinkedDirectory_ReadsOnlyLockedPack()
    {
        using var workspace = new TestWorkspace();
        using var outside = new TestWorkspace();
        await InstallAsync(workspace.Path, "original baseline");
        await File.WriteAllTextAsync(Path.Combine(outside.Path, "pack.yml"), "malformed: [");
        try
        {
            Directory.CreateSymbolicLink(
                Path.Combine(workspace.Path, "catalog", "other"),
                outside.Path
            );
        }
        catch (Exception exception)
            when (OperatingSystem.IsWindows()
                && exception is UnauthorizedAccessException or IOException
            )
        {
            Skip.Test("Creating symbolic links requires Developer Mode on this system.");
        }
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "local name.txt"),
            "local change"
        );

        var patch = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(patch.StandardOutput).Contains("+local change\n");
        await Assert.That(patch.StandardError).IsEmpty();
    }

    [Test]
    [Arguments(ProjectStateStore.ConfigurationFileName)]
    [Arguments(ProjectStateStore.LockFileName)]
    public async Task Export_WhenStateFileIsLinked_RejectsItBeforeReadingPreferences(string name)
    {
        using var workspace = new TestWorkspace();
        using var outside = new TestWorkspace();
        await RunAsync(workspace.Path, "init");
        var statePath = Path.Combine(workspace.Path, name);
        var linkedFile = Path.Combine(outside.Path, name);
        File.Delete(statePath);
        await File.WriteAllTextAsync(linkedFile, "invalid state must not be loaded: [");
        try
        {
            File.CreateSymbolicLink(statePath, linkedFile);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.Test("Creating symbolic links requires Developer Mode on this system.");
        }
        catch (IOException) when (OperatingSystem.IsWindows())
        {
            Skip.Test("Creating symbolic links requires Developer Mode on this system.");
        }

        var patch = await CliProcess.InvokeAsync(workspace.Path, "export-patch");

        await Assert.That(patch.ExitCode).IsEqualTo(1);
        await Assert.That(patch.StandardOutput).IsEmpty();
        await Assert.That(patch.StandardError).Contains("Unable to read the workspace safely");
    }

    [Test]
    [Arguments("local name.txt", "project file could not be read safely", 0)]
    [Arguments("catalog/example/pack café.txt", "baseline file could not be read safely", 0)]
    [Arguments("catalog/example/pack.yml", "exact locked release is unavailable", 0)]
    [Arguments(ProjectStateStore.ConfigurationFileName, "Unable to read the workspace safely", 1)]
    [Arguments(ProjectStateStore.LockFileName, "Unable to read the workspace safely", 1)]
    public async Task Export_WhenInputIsAFifo_RejectsItWithoutAWriter(
        string path,
        string diagnostic,
        int expectedExitCode
    )
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("FIFO filesystem entries are supported on Unix.");
        }

        using var workspace = new TestWorkspace();
        await InstallAsync(workspace.Path, "original baseline");
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "local name.txt"), "local edit");
        var fifo = Path.Combine(workspace.Path, path);
        File.Delete(fifo);
        var mkfifo = new ProcessStartInfo("mkfifo") { ArgumentList = { fifo } };
        var setup = await TestProcess.RunAsync(mkfifo);
        await Assert.That(setup.ExitCode).IsEqualTo(0).Because(setup.StandardError);

        var patch = await CliProcess.InvokeAsync(workspace.Path, "export-patch");

        await Assert.That(patch.ExitCode).IsEqualTo(expectedExitCode);
        await Assert.That(patch.StandardOutput).IsEmpty();
        await Assert.That(patch.StandardError).Contains(diagnostic);
    }

    private static async Task<string> InstallAsync(
        string workspace,
        string baseline,
        bool template = false
    )
    {
        var source = await CreatePackAsync(Path.Combine(workspace, "catalog"), baseline);
        if (template)
        {
            var manifest = Path.Combine(Path.GetDirectoryName(source)!, "pack.yml");
            await File.AppendAllTextAsync(manifest, "\n    template: true\n");
        }

        await RunAsync(workspace, "init");
        await RunAsync(workspace, "sources", "add", "local", "catalog", "catalog");
        await RunAsync(
            workspace,
            "install",
            "example",
            "--remap-file",
            "declared.txt=local name.txt"
        );
        return source;
    }

    [Test]
    public async Task Export_WhenSelectedByResponseFile_RejectsItWithEmptyStdout()
    {
        using var workspace = new TestWorkspace();
        await InstallAsync(workspace.Path, "original baseline");
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "local name.txt"),
            "local change"
        );
        var responseFile = Path.Combine(workspace.Path, "export.rsp");
        await File.WriteAllTextAsync(responseFile, "export-patch");

        var rejected = await CliProcess.InvokeAsync(
            workspace.Path,
            "--log-level",
            "debug",
            $"@{responseFile}"
        );

        await Assert.That(rejected.ExitCode).IsEqualTo(1);
        await Assert.That(rejected.StandardOutput).IsEmpty();
        await Assert.That(rejected.StandardError).Contains("directly on the command line");
    }

    [Test]
    public async Task Export_UsesLockedGitCommitAfterTheRefMoves()
    {
        using var workspace = new TestWorkspace();
        using var repository = new TestWorkspace();
        await RunGitAsync(repository.Path, "init", "-b", "main");
        var source = await CreatePackAsync(repository.Path, "original baseline");
        await RunGitAsync(repository.Path, "add", ".");
        await CommitAsync(repository.Path, "Publish first version");
        var lockedCommit = (await RunGitAsync(repository.Path, "rev-parse", "HEAD")).Trim();
        await RunAsync(workspace.Path, "init");
        await RunAsync(
            workspace.Path,
            "sources",
            "add",
            "git",
            "catalog",
            repository.Path,
            "--ref",
            "main"
        );
        await RunAsync(workspace.Path, "install", "example");

        await File.WriteAllTextAsync(source, "new upstream content");
        await RunGitAsync(repository.Path, "add", ".");
        await CommitAsync(repository.Path, "Amend the same advertised version");
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "declared.txt"), "local change");

        var hookRan = Path.Combine(workspace.Path, "checkout-hook-ran.txt");
        var hooks = Directory.CreateDirectory(Path.Combine(repository.Path, "export-test-hooks"));
        var hookPath = Path.Combine(hooks.FullName, "post-checkout");
        var marker = hookRan.Replace('\\', '/').Replace("'", "'\\''", StringComparison.Ordinal);
        await File.WriteAllTextAsync(hookPath, $"#!/bin/sh\nprintf ran > '{marker}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hookPath, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        var gitSource = new ProjectConfiguration.GitSource
        {
            Name = "catalog",
            Url = repository.Path,
            Ref = "main",
        };
        var cache = new GitSourceCache(new FileSystem());
        var legacyPath = cache.GetLegacyCachePath(workspace.Path, gitSource);
        Directory.CreateDirectory(cache.GetLegacyCacheDirectory(workspace.Path));
        const string legacyCache = "{}";
        await File.WriteAllTextAsync(legacyPath, legacyCache);

        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["LUNAPACK_USER_PROFILE"] = Path.Combine(workspace.Path, "fresh-export-profile"),
            ["GIT_CONFIG_COUNT"] = "1",
            ["GIT_CONFIG_KEY_0"] = "core.hooksPath",
            ["GIT_CONFIG_VALUE_0"] = hooks.FullName,
        };
        var patch = await CliProcess.InvokeAsync(workspace.Path, environment, "export-patch");
        await Assert.That(patch.ExitCode).IsEqualTo(0).Because(patch.StandardError);
        await Assert.That(File.Exists(hookRan)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(legacyPath)).IsEqualTo(legacyCache);
        await Assert
            .That(Directory.GetFiles(Path.GetDirectoryName(legacyPath)!).Length)
            .IsEqualTo(1);
        await Assert.That(patch.StandardOutput).Contains($"LunaPack-Commit: {lockedCommit}");
        await Assert.That(patch.StandardOutput).Contains("-original baseline\n");
        await Assert.That(patch.StandardOutput).Contains("+local change\n");
        await Assert.That(patch.StandardOutput).DoesNotContain("new upstream content");
        await Assert.That(patch.StandardOutput).DoesNotContain(repository.Path);
    }

    [Test]
    public async Task Export_SkipsBinaryOversizedAndRenderedFilesAndKeepsEligibleEdit()
    {
        using var workspace = new TestWorkspace();
        var catalog = Path.Combine(workspace.Path, "catalog");
        var source = await CreatePackAsync(catalog, "baseline text");
        var pack = Path.GetDirectoryName(source) ?? throw new InvalidOperationException();
        await File.WriteAllTextAsync(
            Path.Combine(pack, "template.json"),
            """{"value":"baseline"}"""
        );
        await File.WriteAllTextAsync(Path.Combine(pack, "binary.txt"), "baseline binary");
        await File.WriteAllTextAsync(Path.Combine(pack, "large.txt"), "baseline large");
        await File.AppendAllTextAsync(
            Path.Combine(pack, "pack.yml"),
            "\n  - path: template.json\n    target: template.json\n    template: true\n    templateFormat: json\n"
                + "  - path: binary.txt\n    target: binary.txt\n"
                + "  - path: large.txt\n    target: large.txt\n"
        );
        await RunAsync(workspace.Path, "init");
        await RunAsync(workspace.Path, "sources", "add", "local", "catalog", "catalog");
        await RunAsync(workspace.Path, "install", "example");
        await File.WriteAllTextAsync(Path.Combine(workspace.Path, "declared.txt"), "local change");
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "template.json"),
            """{"value":"private rendered value"}"""
        );
        await File.WriteAllBytesAsync(Path.Combine(workspace.Path, "binary.txt"), [0, 0xFF]);
        await File.WriteAllTextAsync(
            Path.Combine(workspace.Path, "large.txt"),
            new string('x', 1024 * 1024 + 1)
        );

        var patch = await RunAsync(workspace.Path, "export-patch");

        await Assert.That(patch.StandardOutput).Contains("+local change\n");
        await Assert.That(patch.StandardOutput).DoesNotContain("template.json");
        await Assert.That(patch.StandardOutput).DoesNotContain("binary.txt");
        await Assert.That(patch.StandardOutput).DoesNotContain("large.txt");
        await Assert.That(patch.StandardOutput).DoesNotContain("private rendered value");
        await Assert.That(patch.StandardError).DoesNotContain("private rendered value");
        await Assert.That(patch.StandardError).Contains("templates are not exported");
        await Assert.That(patch.StandardError).Contains("binary or non-UTF-8");
        await Assert.That(patch.StandardError).Contains("byte limit");
    }

    private static async Task<string> CreatePackAsync(string catalog, string baseline)
    {
        var pack = Directory.CreateDirectory(Path.Combine(catalog, "example"));
        var source = Path.Combine(pack.FullName, "pack café.txt");
        await File.WriteAllTextAsync(source, baseline);
        await File.WriteAllTextAsync(
            Path.Combine(pack.FullName, "pack.yml"),
            """
            id: example
            version: 1.0.0
            license: MIT
            author: LunaPack Tests
            managedFiles:
              - path: pack café.txt
                target: declared.txt
            """
        );
        return source;
    }

    private static Task<string> CommitAsync(string repository, string subject) =>
        RunGitAsync(
            repository,
            "-c",
            "user.name=LunaPack Tests",
            "-c",
            "user.email=luna@example.test",
            "-c",
            "commit.gpgSign=false",
            "commit",
            "-m",
            subject
        );

    private static async Task<string> RunGitAsync(string directory, params string[] arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = directory };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        var result = await TestProcess.RunAsync(info);
        await Assert.That(result.ExitCode).IsEqualTo(0).Because(result.StandardError);
        return result.StandardOutput;
    }

    private static async Task<CliResult> RunAsync(string workspace, params string[] arguments)
    {
        var result = await CliProcess.InvokeAsync(workspace, arguments);
        await Assert
            .That(result.ExitCode)
            .IsEqualTo(0)
            .Because($"{result.StandardOutput}{result.StandardError}");
        return result;
    }
}
