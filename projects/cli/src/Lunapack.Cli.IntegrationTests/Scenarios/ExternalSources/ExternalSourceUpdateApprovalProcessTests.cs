using System.Security.Cryptography;

namespace Lunapack.Cli.IntegrationTests.Scenarios.ExternalSources;

[Property("FileSystem", "Real")]
public sealed class ExternalSourceUpdateApprovalProcessTests
{
    private const string ApprovalError = "External source approval was declined.";
    private const string FetchMessage = "Materializing external source";
    private const string ProfileDirectoryName = ".lunapack-test-profile";

    [Test]
    [Arguments("update external")]
    [Arguments("update external@1.0.0")]
    [Arguments("update")]
    [Arguments("update external other")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenNewVersionAddsSourceWithoutApproval_ChangesNothing(string command)
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "0.9.0");
        WritePack(workspace.Path, "other", "0.9.0");
        await RunAsync(workspace.Path, "install external other");
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        WritePack(workspace.Path, "other", "1.0.0");

        await AssertApprovalRequiredAsync(workspace.Path, command);
    }

    [Test]
    [Arguments("update root")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenDependencyAddsSourceWithoutApproval_ChangesNothing(string command)
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "0.9.0");
        WritePack(workspace.Path, "root", "0.9.0", DependsOnExternal("0.9.0"));
        await RunAsync(workspace.Path, "install root");
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        WritePack(workspace.Path, "root", "1.0.0", DependsOnExternal("1.0.0"));

        await AssertApprovalRequiredAsync(workspace.Path, command);

        await RunAsync(workspace.Path, $"{command} --accept-sources");
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("content");
    }

    [Test]
    [Arguments("update external")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenSourceIsApproved_AsksAgainOnlyForAnotherSource(string command)
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "0.9.0");
        await RunAsync(workspace.Path, "install external");

        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        var accepted = await RunAsync(
            workspace.Path,
            $"{command} --accept-sources --log-level debug"
        );
        await Assert.That(accepted.StandardOutput).Contains(FetchMessage);
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("content");

        WritePack(workspace.Path, "external", "1.1.0", Source("upstream", repository.Path));
        var approved = await RunAsync(workspace.Path, command);
        await Assert.That(approved.StandardOutput).Contains("Updated 'external' (version '1.1.0')");

        WritePack(workspace.Path, "external", "1.2.0", Source("next", repository.Path, "next"));
        await AssertApprovalRequiredAsync(workspace.Path, command);

        await RunAsync(workspace.Path, $"{command} --accept-sources");
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("next content");
    }

    [Test]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenChangedSourceKeepsItsName_RequiresExplicitConfiguration()
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        await RunAsync(workspace.Path, "install external --accept-sources");
        WritePack(workspace.Path, "external", "1.1.0", Source("upstream", repository.Path, "next"));

        await AssertRejectedAsync(workspace.Path, "update external", "was cancelled");
        await AssertRejectedAsync(
            workspace.Path,
            "update external --accept-sources",
            "Source identifier 'upstream' is already in use"
        );

        var source = await CliProcess.InvokeAsync(
            workspace.Path,
            "sources",
            "add",
            "git",
            "reviewed",
            repository.Path,
            "--ref",
            "next"
        );
        await Assert.That(source.ExitCode).IsEqualTo(0).Because(source.StandardError);
        await RunAsync(workspace.Path, "update external");
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("next content");
    }

    [Test]
    [Arguments("update external")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenInstalledVersionChangesSource_RequiresAndRecordsApproval(
        string command
    )
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        await RunAsync(workspace.Path, "install external --accept-sources");

        // The other branch has the same content, so only the source itself changes.
        WritePack(workspace.Path, "external", "1.0.0", Source("same", repository.Path, "same"));
        var preview = await RunAsync(workspace.Path, $"{command} --dry-run");
        await Assert.That(preview.StandardOutput).Contains("approval required");
        await Assert.That(preview.StandardOutput).DoesNotContain("is current");
        await AssertApprovalRequiredAsync(workspace.Path, command);

        await RunAsync(workspace.Path, $"{command} --accept-sources");
        await Assert.That(ReadConfiguration(workspace.Path)).Contains("name: same");
        await RunAsync(workspace.Path, command);
    }

    [Test]
    [Arguments("update external")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Preview_WhenNewVersionAddsSource_MatchesInstallAndGrantsNothing(
        string command
    )
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        using var installWorkspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "0.9.0");
        await RunAsync(workspace.Path, "install external");
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        WritePack(installWorkspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        var before = ReadTree(workspace.Path);

        var preview = await RunAsync(workspace.Path, $"{command} --dry-run");
        var acceptingPreview = await RunAsync(
            workspace.Path,
            $"{command} --dry-run --accept-sources"
        );
        var installPreview = await RunAsync(installWorkspace.Path, "install external --dry-run");

        var sourceLines = ReadSourceLines(preview);
        await Assert.That(sourceLines).Contains("approval required");
        await Assert.That(sourceLines).IsEqualTo(ReadSourceLines(installPreview));
        await Assert.That(sourceLines).IsEqualTo(ReadSourceLines(acceptingPreview));
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
        await AssertApprovalRequiredAsync(workspace.Path, command);
    }

    [Test]
    [Arguments("update external --accept-sources")]
    [Arguments("update --accept-sources")]
    [Arguments("update external --dry-run")]
    public async Task Update_WhenPolicyDeniesNewSource_FailsBeforeContactingIt(string command)
    {
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "0.9.0");
        await RunAsync(workspace.Path, "install external");
        var configurationPath = Path.Combine(workspace.Path, "lunapack.yml");
        File.AppendAllText(
            configurationPath,
            "policy:\n  version: 1\n  enforcement: block\n  sources:\n    deny:\n      - type: git\n"
        );
        // Contacting this repository would fail with a Git error instead of the policy finding.
        var missingRepository = Path.Combine(workspace.Path, "missing-repository");
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", missingRepository));

        await AssertRejectedAsync(workspace.Path, command, "source-denied");
    }

    [Test]
    [NotInParallel(nameof(GitProcess))]
    public async Task Outdated_WhenInstalledVersionAddsSource_ReportsItWithoutFetching()
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        await RunAsync(workspace.Path, "install external --accept-sources");
        WritePack(workspace.Path, "external", "1.0.0", Source("next", repository.Path, "next"));
        var before = ReadTree(workspace.Path);

        var outdated = await RunAsync(workspace.Path, "outdated --format json --log-level debug");

        await Assert.That(outdated.StandardOutput).Contains("external source approval required");
        await Assert.That(ReadOutput(outdated)).DoesNotContain(FetchMessage);
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
    }

    private static Task AssertApprovalRequiredAsync(string workspacePath, string command) =>
        AssertRejectedAsync(workspacePath, command, ApprovalError);

    private static async Task AssertRejectedAsync(
        string workspacePath,
        string command,
        string expectedError
    )
    {
        var before = ReadTree(workspacePath);

        var result = await CliProcess.InvokeAsync(
            workspacePath,
            $"{command} --log-level debug".Split(' ')
        );

        var output = ReadOutput(result);
        await Assert.That(result.ExitCode).IsEqualTo(1).Because(output);
        await Assert.That(output).Contains(expectedError);
        await Assert.That(output).DoesNotContain(FetchMessage);
        await Assert.That(ReadTree(workspacePath)).IsEqualTo(before);
    }

    /// <summary>
    /// Creates a repository with the branches main, same (equal content), and next.
    /// </summary>
    private static async Task<TestWorkspace> CreateRepositoryAsync()
    {
        var repository = new TestWorkspace();
        var contentPath = Path.Combine(repository.Path, "external.txt");
        File.WriteAllText(contentPath, "content");
        await GitProcess.InvokeAsync(repository.Path, "init", "--quiet", "--initial-branch=main");
        await CommitAllAsync(repository.Path);
        await GitProcess.InvokeAsync(repository.Path, "branch", "same");
        await GitProcess.InvokeAsync(repository.Path, "checkout", "--quiet", "-b", "next");
        File.WriteAllText(contentPath, "next content");
        await CommitAllAsync(repository.Path);
        return repository;
    }

    private static async Task CommitAllAsync(string repositoryPath)
    {
        await GitProcess.InvokeAsync(repositoryPath, "add", ".");
        await GitProcess.InvokeAsync(
            repositoryPath,
            "-c",
            "user.email=lunapack@example.test",
            "-c",
            "user.name=Lunapack Test",
            "commit",
            "--quiet",
            "-m",
            "Update content"
        );
    }

    private static async Task<TestWorkspace> CreateWorkspaceAsync()
    {
        var workspace = new TestWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.Path, "catalog"));
        await RunAsync(workspace.Path, "init");
        await RunAsync(workspace.Path, "sources add local catalog catalog");
        return workspace;
    }

    private static void WritePack(
        string workspacePath,
        string id,
        string version,
        string content = ""
    )
    {
        var directory = Directory.CreateDirectory(Path.Combine(workspacePath, "catalog", id));
        File.WriteAllText(
            Path.Combine(directory.FullName, "pack.yml"),
            $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\n{content}"
        );
    }

    private static string Source(string alias, string repositoryPath, string branch = "main") =>
        $"sources:\n  {alias}:\n    type: git\n    url: '{repositoryPath}'\n    ref: refs/heads/{branch}\nmanagedFiles:\n  - source: {alias}\n    path: external.txt\n    target: external.txt\n";

    private static string DependsOnExternal(string version) =>
        $"packs:\n  - id: external\n    version: {version}\n";

    private static async Task<CliResult> RunAsync(string workspacePath, string command)
    {
        var result = await CliProcess.InvokeAsync(workspacePath, command.Split(' '));
        await Assert.That(result.ExitCode).IsEqualTo(0).Because($"{command}: {ReadOutput(result)}");
        return result;
    }

    private static string ReadOutput(CliResult result) =>
        result.StandardOutput + result.StandardError;

    private static string ReadSourceLines(CliResult result) =>
        string.Join(
            '\n',
            result
                .StandardOutput.ReplaceLineEndings("\n")
                .Split("External sources\n")[1]
                .Split("\n\n")[0]
        );

    private static string ReadConfiguration(string workspacePath) =>
        File.ReadAllText(Path.Combine(workspacePath, "lunapack.yml"));

    private static string ReadExternalFile(string workspacePath) =>
        File.ReadAllText(Path.Combine(workspacePath, "external.txt"));

    /// <summary>
    /// Lists every directory and the hash of every file. It omits the user profile, where each
    /// command writes cache leases.
    /// </summary>
    private static string ReadTree(string workspacePath) =>
        string.Join(
            '\n',
            Directory
                .EnumerateFileSystemEntries(workspacePath, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(workspacePath, path))
                .Where(path => !path.StartsWith(ProfileDirectoryName, StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
                .Select(path => $"{path} {HashFile(Path.Combine(workspacePath, path))}")
        );

    private static string HashFile(string path) =>
        Directory.Exists(path)
            ? "directory"
            : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
