using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Lunapack.Cli.IntegrationTests.Scenarios.ExternalSources;

[Property("FileSystem", "Real")]
public sealed class ExternalSourceUpdateApprovalProcessTests
{
    private const string ApprovalError = "External source approval was declined.";
    private const string FetchMessage = "Materializing external source";
    private const string ProfileDirectoryName = ".lunapack-test-profile";

    [Test]
    [Arguments("update external")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenInstalledVersionAddsFirstSource_RequiresAndRecordsApproval(
        string command
    )
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "1.0.0");
        await RunAsync(workspace.Path, "install external");
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        var before = ReadTree(workspace.Path);

        var preview = await RunAsync(workspace.Path, $"{command} --dry-run");
        await Assert.That(await ReadSourceSectionAsync(preview)).Contains("approval required");
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);

        await RunAsync(workspace.Path, $"{command} --accept-sources");
        await Assert.That(ReadConfiguration(workspace.Path)).Contains("name: upstream");
        await Assert.That(ReadLockedPacks(workspace.Path)).IsEqualTo("external 1.0.0");
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("content");
    }

    [Test]
    [Arguments("update external")]
    [Arguments("update external@1.0.0")]
    [Arguments("update")]
    [Arguments("update external other")]
    [Arguments("update other external")]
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

        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);
        await Assert.That(ReadLockedPacks(workspace.Path)).IsEqualTo("external 0.9.0, other 0.9.0");
    }

    [Test]
    [Arguments("update external other", "external 0.9.0, other 0.9.0")]
    [Arguments("update other external", "external 0.9.0, other 1.0.0")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenPinnedPackNeedsApproval_KeepsOnlyEarlierUpdates(
        string command,
        string expectedPacks
    )
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WriteRelease(workspace.Path, "external", "0.9.0");
        WriteRelease(workspace.Path, "other", "0.9.0");
        await RunAsync(workspace.Path, "install external@0.9.0 other@0.9.0");
        WriteRelease(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        WriteRelease(workspace.Path, "other", "1.0.0");

        using var trace = new GitTrace();
        var result = await CliProcess.InvokeAsync(
            workspace.Path,
            trace.Environment,
            command.Split(' ')
        );

        await Assert.That(result.ExitCode).IsEqualTo(1).Because(ReadOutput(result));
        await Assert.That(ReadOutput(result)).Contains(ApprovalError);
        await AssertOnlyRefResolvedAsync(trace, repository.Path);
        await Assert.That(ReadLockedPacks(workspace.Path)).IsEqualTo(expectedPacks);
        await Assert.That(ReadConfiguration(workspace.Path)).DoesNotContain("upstream");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "external.txt"))).IsFalse();
    }

    [Test]
    [Arguments("update old")]
    [Arguments("update new")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenReplacementAddsSourceWithoutApproval_ChangesNothing(string command)
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "old", "0.9.0");
        await RunAsync(workspace.Path, "install old");
        Directory.Delete(Path.Combine(workspace.Path, "catalog", "old"), recursive: true);
        WritePack(
            workspace.Path,
            "new",
            "0.9.0",
            "replaces:\n  - old\n" + Source("upstream", repository.Path)
        );

        var preview = await RunAsync(workspace.Path, $"{command} --dry-run");
        await Assert.That(await ReadSourceSectionAsync(preview)).Contains("approval required");
        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);
        await Assert.That(ReadLockedPacks(workspace.Path)).IsEqualTo("old 0.9.0");

        await RunAsync(workspace.Path, $"{command} --accept-sources");
        await Assert.That(ReadLockedPacks(workspace.Path)).IsEqualTo("new 0.9.0");
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("content");
    }

    [Test]
    [Arguments("update root")]
    [Arguments("update")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenNewTransitiveDependencyHasSource_ChangesNothing(string command)
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "mid", "0.9.0");
        WritePack(workspace.Path, "root", "0.9.0", DependsOn("mid", "0.9.0"));
        await RunAsync(workspace.Path, "install root");
        WritePack(workspace.Path, "leaf", "1.0.0", Source("upstream", repository.Path));
        WritePack(workspace.Path, "mid", "1.0.0", DependsOn("leaf", "1.0.0"));
        WritePack(workspace.Path, "root", "1.0.0", DependsOn("mid", "1.0.0"));

        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);
        await Assert.That(ReadLockedPacks(workspace.Path)).IsEqualTo("mid 0.9.0, root 0.9.0");

        await RunAsync(workspace.Path, $"{command} --accept-sources");
        await Assert.That(ReadExternalFile(workspace.Path)).IsEqualTo("content");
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
        WritePack(workspace.Path, "root", "0.9.0", DependsOn("external", "0.9.0"));
        await RunAsync(workspace.Path, "install root");
        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        WritePack(workspace.Path, "root", "1.0.0", DependsOn("external", "1.0.0"));

        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);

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
        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);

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

        using var trace = new GitTrace();
        await AssertRejectedAsync(workspace.Path, "update external", "was cancelled", trace);
        await AssertRejectedAsync(
            workspace.Path,
            "update external --accept-sources",
            "Source identifier 'upstream' is already in use",
            trace
        );
        await AssertOnlyRefResolvedAsync(
            trace,
            repository.Path,
            await ReadCommitAsync(repository.Path, "main")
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
        await Assert.That(await ReadSourceSectionAsync(preview)).Contains("approval required");
        await Assert.That(preview.StandardOutput).DoesNotContain("is current");
        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);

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

        var sources = await ReadSourceSectionAsync(preview);
        await Assert.That(sources).Contains("approval required");
        await Assert.That(sources).IsEqualTo(await ReadSourceSectionAsync(installPreview));
        await Assert.That(sources).IsEqualTo(await ReadSourceSectionAsync(acceptingPreview));
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
        await AssertApprovalRequiredAsync(workspace.Path, command, repository.Path);
    }

    [Test]
    [Arguments("update external --dry-run")]
    [Arguments("install external --dry-run")]
    [NotInParallel(nameof(GitProcess))]
    public async Task Preview_WhenSourceIsNotApproved_FetchesIntoRemovedTemporaryFolder(
        string command
    )
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(workspace.Path, "external", "0.9.0");
        if (command.StartsWith("update", StringComparison.Ordinal))
        {
            await RunAsync(workspace.Path, "install external");
        }

        WritePack(workspace.Path, "external", "1.0.0", Source("upstream", repository.Path));
        var before = ReadTree(workspace.Path);

        using var trace = new GitTrace();
        var preview = await CliProcess.InvokeAsync(
            workspace.Path,
            trace.Environment,
            command.Split(' ')
        );

        await Assert.That(preview.ExitCode).IsEqualTo(0).Because(ReadOutput(preview));
        var fetch = trace.ReadCommands().First(arguments => arguments.Contains("--depth=1"));
        await Assert.That(fetch).Contains("fetch");
        var checkoutPath = fetch[fetch.IndexOf("-C") + 1];
        await Assert.That(Directory.Exists(checkoutPath)).IsFalse();
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
    }

    [Test]
    [Arguments("update external --accept-sources", "1.0.0")]
    [Arguments("update --accept-sources", "1.0.0")]
    [Arguments("update external --dry-run", "1.0.0")]
    [Arguments("update external --accept-sources", "0.9.0")]
    [Arguments("update --dry-run", "0.9.0")]
    public async Task Update_WhenPolicyDeniesNewSource_FailsBeforeContactingIt(
        string command,
        string version
    )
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
        WritePack(workspace.Path, "external", version, Source("upstream", missingRepository));

        using var trace = new GitTrace();
        await AssertRejectedAsync(workspace.Path, command, "source-denied", trace);

        await Assert
            .That(trace.ReadCommands().Where(arguments => arguments.Contains(missingRepository)))
            .IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [NotInParallel(nameof(GitProcess))]
    public async Task Outdated_WhenInstalledVersionAddsSource_ReportsItWithoutFetching(
        bool hadSource
    )
    {
        using var repository = await CreateRepositoryAsync();
        using var workspace = await CreateWorkspaceAsync();
        WritePack(
            workspace.Path,
            "external",
            "1.0.0",
            hadSource ? Source("upstream", repository.Path) : ""
        );
        await RunAsync(workspace.Path, "install external --accept-sources");
        WritePack(workspace.Path, "external", "1.0.0", Source("next", repository.Path, "next"));
        var before = ReadTree(workspace.Path);

        using var trace = new GitTrace();
        var outdated = await CliProcess.InvokeAsync(
            workspace.Path,
            trace.Environment,
            "outdated --format json --log-level debug".Split(' ')
        );

        await Assert.That(outdated.ExitCode).IsEqualTo(0).Because(ReadOutput(outdated));
        await Assert.That(outdated.StandardOutput).Contains("external source approval required");
        await AssertOnlyRefResolvedAsync(
            trace,
            repository.Path,
            hadSource ? await ReadCommitAsync(repository.Path, "main") : null
        );
        await Assert.That(ReadOutput(outdated)).DoesNotContain(FetchMessage);
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
    }

    private static async Task AssertApprovalRequiredAsync(
        string workspacePath,
        string command,
        string repositoryPath
    )
    {
        using var trace = new GitTrace();
        await AssertRejectedAsync(workspacePath, command, ApprovalError, trace);
        await AssertOnlyRefResolvedAsync(trace, repositoryPath);
    }

    /// <summary>
    /// Luna resolves the declared ref before it asks for approval. It fetches no content, except
    /// for a commit of a source that the workspace already configures and searches for packs.
    /// </summary>
    private static async Task AssertOnlyRefResolvedAsync(
        GitTrace trace,
        string repositoryPath,
        string? configuredCommit = null
    )
    {
        var commands = trace.ReadCommands();
        await Assert
            .That(
                commands.Any(arguments =>
                    arguments.Contains("ls-remote")
                    && arguments.Contains("--exit-code")
                    && arguments.Contains(repositoryPath)
                )
            )
            .IsTrue();
        await Assert
            .That(
                commands
                    .Where(arguments => arguments.Contains("fetch") || arguments.Contains("clone"))
                    .Where(arguments =>
                        configuredCommit is null || !arguments.Contains(configuredCommit)
                    )
                    .Select(arguments => string.Join(' ', arguments))
            )
            .IsEmpty();
    }

    private static async Task AssertRejectedAsync(
        string workspacePath,
        string command,
        string expectedError,
        GitTrace trace
    )
    {
        var before = ReadTree(workspacePath);

        var result = await CliProcess.InvokeAsync(
            workspacePath,
            trace.Environment,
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

    private static async Task<string> ReadCommitAsync(string repositoryPath, string branch) =>
        (await GitProcess.InvokeAsync(repositoryPath, "rev-parse", branch)).Trim();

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
    ) => WriteManifest(Path.Combine(workspacePath, "catalog", id), id, version, content);

    /// <summary>
    /// Writes a pack version next to the other versions, so that a pinned version stays available.
    /// </summary>
    private static void WriteRelease(
        string workspacePath,
        string id,
        string version,
        string content = ""
    ) => WriteManifest(Path.Combine(workspacePath, "catalog", id, version), id, version, content);

    private static void WriteManifest(
        string directoryPath,
        string id,
        string version,
        string content
    )
    {
        Directory.CreateDirectory(directoryPath);
        File.WriteAllText(
            Path.Combine(directoryPath, "pack.yml"),
            $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\n{content}"
        );
    }

    private static string Source(string alias, string repositoryPath, string branch = "main") =>
        $"sources:\n  {alias}:\n    type: git\n    url: '{repositoryPath}'\n    ref: refs/heads/{branch}\nmanagedFiles:\n  - source: {alias}\n    path: external.txt\n    target: external.txt\n";

    private static string DependsOn(string id, string version) =>
        $"packs:\n  - id: {id}\n    version: {version}\n";

    private static async Task<CliResult> RunAsync(string workspacePath, string command)
    {
        var result = await CliProcess.InvokeAsync(workspacePath, command.Split(' '));
        await Assert.That(result.ExitCode).IsEqualTo(0).Because($"{command}: {ReadOutput(result)}");
        return result;
    }

    private static string ReadOutput(CliResult result) =>
        result.StandardOutput + result.StandardError;

    /// <summary>
    /// Reads the external sources of a preview as one line. In GitHub Actions, headings keep their
    /// ANSI styles despite NO_COLOR. Long lines wrap at a position that depends on the temporary path.
    /// </summary>
    private static async Task<string> ReadSourceSectionAsync(CliResult result)
    {
        var parts = Regex
            .Replace(
                result.StandardOutput,
                "\u001b\\[[0-9;]*m",
                string.Empty,
                RegexOptions.NonBacktracking
            )
            .ReplaceLineEndings("\n")
            .Split("External sources\n");
        await Assert.That(parts.Length).IsEqualTo(2).Because(ReadOutput(result));
        var words = parts[1]
            .Split("\n\n")[0]
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words);
    }

    private static string ReadConfiguration(string workspacePath) =>
        File.ReadAllText(Path.Combine(workspacePath, "lunapack.yml"));

    private static string ReadLockedPacks(string workspacePath) =>
        string.Join(
            ", ",
            File.ReadLines(Path.Combine(workspacePath, "lunapack-lock.yml"))
                .Where(line =>
                    line.StartsWith("  id: ", StringComparison.Ordinal)
                    || line.StartsWith("  version: ", StringComparison.Ordinal)
                )
                .Select(line => line.Split(": ")[1])
                .Chunk(2)
                .Select(pack => string.Join(' ', pack))
                .Order(StringComparer.Ordinal)
        );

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
