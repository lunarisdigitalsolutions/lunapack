namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

[Property("FileSystem", "Real")]
public sealed class PackRenameProcessTests
{
    [Test]
    [NotInParallel(nameof(GitProcess))]
    public async Task GitSource_WhenOldFolderWasDeleted_MigratesAndDependencyFollows()
    {
        using var workspace = new TestWorkspace();
        using var repository = new TestWorkspace();
        await GitProcess.InvokeAsync(repository.Path, "init", "--quiet", "-b", "main");
        WritePack(repository.Path, "old", "1.0.0");
        WritePack(
            repository.Path,
            "composite",
            "1.0.0",
            "packs:\n  - id: old\n    version: 1.0.0\n"
        );
        await CommitAllAsync(repository.Path, "Add packs");
        await RunAsync(workspace.Path, "init");
        await RunAsync(
            workspace.Path,
            "sources",
            "add",
            "git",
            "git",
            repository.Path,
            "--ref",
            "main"
        );
        await RunAsync(workspace.Path, "install", "old");
        await RunAsync(workspace.Path, "install", "composite");

        Directory.Delete(Path.Combine(repository.Path, "old"), recursive: true);
        WritePack(repository.Path, "new", "1.0.0", "replaces:\n  - old\n", target: "old.txt");
        await CommitAllAsync(repository.Path, "Rename old to new");
        var outdated = await RunAsync(workspace.Path, "outdated", "--format", "json");
        var update = await RunAsync(workspace.Path, "update");
        var migrated = ReadState(workspace.Path);
        var repeated = await RunAsync(workspace.Path, "update");
        var audit = await RunAsync(workspace.Path, "audit");

        await Assert.That(outdated.StandardOutput).Contains("\"renamedFrom\":\"old\"");
        await Assert.That(update.StandardOutput).Contains("Updated 'old' to 'new'");
        await Assert.That(migrated).Contains("id: new");
        await Assert.That(migrated).DoesNotContain("id: old");
        await Assert.That(repeated.StandardOutput).Contains("No updates are available.");
        await Assert.That(ReadState(workspace.Path)).IsEqualTo(migrated);
        await Assert.That(audit.ExitCode).IsEqualTo(0);

        // The lock already records the rename, so the composite works without the renamed version.
        Directory.Delete(Path.Combine(repository.Path, "new"), recursive: true);
        WritePack(repository.Path, "new", "2.0.0", target: "old.txt");
        await CommitAllAsync(repository.Path, "Replace new 1.0.0");
        await RunAsync(workspace.Path, "uninstall", "new");
        WritePack(repository.Path, "extra", "1.0.0");
        await CommitAllAsync(repository.Path, "Add extra");
        await RunAsync(workspace.Path, "install", "extra");
        WritePack(repository.Path, "extra", "2.0.0");
        await CommitAllAsync(repository.Path, "Update extra");
        await RunAsync(workspace.Path, "update");
        await Assert.That(ReadState(workspace.Path)).DoesNotContain("id: old");
    }

    [Test]
    [NotInParallel(nameof(GitProcess))]
    public async Task GitSource_WhenOldIdIsOnlyDependency_InstallsRenamedPack()
    {
        using var workspace = new TestWorkspace();
        using var repository = new TestWorkspace();
        await GitProcess.InvokeAsync(repository.Path, "init", "--quiet", "-b", "main");
        WritePack(repository.Path, "new", "1.0.0", "replaces:\n  - old\n");
        WritePack(
            repository.Path,
            "composite",
            "1.0.0",
            "packs:\n  - id: old\n    version: 1.0.0\n"
        );
        await CommitAllAsync(repository.Path, "Add packs");
        await RunAsync(workspace.Path, "init");
        await RunAsync(
            workspace.Path,
            "sources",
            "add",
            "git",
            "git",
            repository.Path,
            "--ref",
            "main"
        );

        await RunAsync(workspace.Path, "install", "composite");
        var repeated = await RunAsync(workspace.Path, "update");

        await Assert.That(File.Exists(Path.Combine(workspace.Path, "new.txt"))).IsTrue();
        await Assert.That(ReadState(workspace.Path)).DoesNotContain("id: old");
        await Assert.That(repeated.StandardOutput).Contains("No updates are available.");
    }

    [Test]
    [Arguments("1.0.0", 0, "new@1.0.0 is valid.")]
    [Arguments("2.0.0", 1, "'old' never had version '2.0.0'. Known versions: 1.0.0.")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Validate_WhenOldFolderWasDeleted_ChecksGitHistory(
        string version,
        int expectedExitCode,
        string expectedMessage
    )
    {
        using var workspace = new TestWorkspace();
        await GitProcess.InvokeAsync(workspace.Path, "init", "--quiet", "-b", "main");
        var catalog = Path.Combine(workspace.Path, "catalog");
        WritePack(catalog, "old", "1.0.0");
        await CommitAllAsync(workspace.Path, "Add old");
        Directory.Delete(Path.Combine(catalog, "old"), recursive: true);
        WritePack(catalog, "new", version, "replaces:\n  - old\n");
        await RunAsync(workspace.Path, "init");
        await RunAsync(workspace.Path, "sources", "add", "local", "catalog", "catalog");

        var result = await CliProcess.InvokeAsync(workspace.Path, "validate", "new");
        var output = result.StandardOutput + result.StandardError;

        await Assert.That(result.ExitCode).IsEqualTo(expectedExitCode).Because(output);
        await Assert
            .That(
                string.Join(" ", output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            )
            .Contains(expectedMessage);
        await Assert.That(output).DoesNotContain("Unable to verify");
    }

    private static async Task<CliResult> RunAsync(string workspacePath, params string[] arguments)
    {
        var result = await CliProcess.InvokeAsync(workspacePath, arguments);
        await Assert
            .That(result.ExitCode)
            .IsEqualTo(0)
            .Because($"{result.StandardOutput}{result.StandardError}");
        return result;
    }

    private static string ReadState(string workspacePath) =>
        File.ReadAllText(Path.Combine(workspacePath, "lunapack.yml"))
        + File.ReadAllText(Path.Combine(workspacePath, "lunapack-lock.yml"));

    private static void WritePack(
        string catalogPath,
        string id,
        string version,
        string extra = "",
        string? target = null
    )
    {
        var directory = Directory.CreateDirectory(Path.Combine(catalogPath, id));
        File.WriteAllText(
            Path.Combine(directory.FullName, "pack.yml"),
            $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\n{extra}managedFiles:\n  - source: content.txt\n    target: {target ?? $"{id}.txt"}\n"
        );
        File.WriteAllText(Path.Combine(directory.FullName, "content.txt"), "content\n");
    }

    private static async Task CommitAllAsync(string repositoryPath, string message)
    {
        await GitProcess.InvokeAsync(repositoryPath, "add", "--all");
        await GitProcess.InvokeAsync(
            repositoryPath,
            "-c",
            "user.email=lunapack@example.test",
            "-c",
            "user.name=Lunapack Test",
            "commit",
            "--quiet",
            "-m",
            message
        );
    }
}
