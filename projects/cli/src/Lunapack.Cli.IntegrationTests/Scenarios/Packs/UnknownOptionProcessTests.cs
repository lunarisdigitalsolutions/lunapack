using System.Text.Json;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

[Property("FileSystem", "Real")]
public sealed class UnknownOptionProcessTests
{
    private const string LinkName = "raw-link";
    private const string TypographicDashHint =
        "Options start with '-' or '--', not with a typographic dash.";

    private static readonly WorkspaceTemplate _registeredTemplate = new(
        "registered packs and link",
        BuildRegisteredAsync
    );
    private static readonly WorkspaceTemplate _installedTemplate = new(
        "installed packs and link with updates",
        BuildInstalledAsync
    );

    [Test]
    [Arguments("install first --formatted json", "--formatted")]
    [Arguments("install first --dry-run --format json --bogus", "--bogus")]
    [Arguments("install first --bogus", "--bogus")]
    [Arguments("install first --dryrun", "--dryrun")]
    [Arguments("install --bogus first second", "--bogus")]
    [Arguments("install first --bogus second", "--bogus")]
    [Arguments("install first second --bogus", "--bogus")]
    [Arguments("install first -- --dry-run", "--dry-run")]
    [Arguments("install raw-link --bogus", "--bogus")]
    public async Task Install_WhenOptionIsUnknown_ChangesNothing(string command, string option)
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            $"Unrecognized command or argument '{option}'."
        );
    }

    [Test]
    [Arguments("uninstall first --dryrun", "--dryrun")]
    [Arguments("uninstall first --bogus", "--bogus")]
    [Arguments("uninstall --bogus first second", "--bogus")]
    [Arguments("uninstall first --bogus second", "--bogus")]
    [Arguments("uninstall first second --bogus", "--bogus")]
    [Arguments("update first --bogus", "--bogus")]
    [Arguments("update --bogus first second", "--bogus")]
    [Arguments("update first --bogus second", "--bogus")]
    [Arguments("update first second --bogus", "--bogus")]
    [Arguments("update raw-link --bogus", "--bogus")]
    [Arguments("update --bogus", "--bogus")]
    [Arguments("update --dry-run --format json --bogus", "--bogus")]
    [Arguments("uninstall first --dry-run --format json --bogus", "--bogus")]
    public async Task InstalledRoots_WhenOptionIsUnknown_ChangesNothing(
        string command,
        string option
    )
    {
        using var workspace = await CreateInstalledWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            $"Unrecognized command or argument '{option}'."
        );
    }

    [Test]
    [Arguments("install first --remap-file --bogus=x", "--remap-file", false)]
    [Arguments("install first --remap-directory --bogus=x", "--remap-directory", false)]
    [Arguments("update first --remap-file --bogus=x", "--remap-file", true)]
    [Arguments("update first --remap-directory --bogus=x", "--remap-directory", true)]
    public async Task Remap_WhenValueIsUnknownOption_ChangesNothing(
        string command,
        string option,
        bool installed
    )
    {
        using var workspace = installed
            ? await CreateInstalledWorkspaceAsync()
            : await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            $"Option '{option}' requires a value, but found '--bogus=x'."
        );
    }

    [Test]
    [Arguments("--remap-file", "--file.txt", "./--file.txt=renamed.txt", "renamed.txt")]
    [Arguments("--remap-directory", "--dir/file.txt", "./--dir=renamed", "renamed/file.txt")]
    public async Task Remap_WhenSourceStartsWithDash_EscapedPathWorks(
        string option,
        string target,
        string mapping,
        string expected
    )
    {
        using var workspace = await CreateWorkspaceAsync();
        WriteDashTargetPack(workspace.Path, "1.0.0", target);

        await RunAsync(workspace.Path, $"install first {option} {mapping}");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, expected)))
            .IsEqualTo("1.0.0");

        WriteDashTargetPack(workspace.Path, "2.0.0", target);
        await RunAsync(workspace.Path, $"update first {option} {mapping}");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, expected)))
            .IsEqualTo("2.0.0");
    }

    private static void WriteDashTargetPack(string workspacePath, string version, string target)
    {
        var directory = Path.Combine(workspacePath, "source", "first");
        File.WriteAllText(
            Path.Combine(directory, "pack.yml"),
            $"id: first\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: content.txt\n    target: {target}\n"
        );
        File.WriteAllText(Path.Combine(directory, "content.txt"), version);
    }

    [Test]
    [Arguments("install raw-link -sv --dry-run", "--skip-variable", "--dry-run")]
    [Arguments("install raw-link -sv -D", "--skip-variable", "-D")]
    [Arguments("install raw-link -p --dry-run", "--parameter", "--dry-run")]
    [Arguments("install raw-link --parameter -D", "--parameter", "-D")]
    public async Task Install_WhenOptionValueIsAnOption_ChangesNothing(
        string command,
        string option,
        string value
    )
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            $"Option '{option}' requires a value, but found option '{value}'."
        );
    }

    [Test]
    [Arguments("update raw-link -sv --dry-run", "--skip-variable", "--dry-run")]
    [Arguments("update raw-link -sv -D", "--skip-variable", "-D")]
    [Arguments("update raw-link --parameter --dry-run", "--parameter", "--dry-run")]
    [Arguments("update raw-link --parameter -D", "--parameter", "-D")]
    [Arguments("update first --parameter -D", "--parameter", "-D")]
    [Arguments("update first second -sv --dry-run", "--skip-variable", "--dry-run")]
    [Arguments("uninstall raw-link -sv --no-variables", "--skip-variable", "--no-variables")]
    [Arguments("uninstall raw-link -p -nv", "--parameter", "-nv")]
    [Arguments("uninstall raw-link -sv --dry-run", "--skip-variable", "--dry-run")]
    [Arguments("uninstall first -p -D", "--parameter", "-D")]
    [Arguments("uninstall first -sv --workspace", "--skip-variable", "--workspace")]
    [Arguments("uninstall first -p --help", "--parameter", "--help")]
    public async Task InstalledRoots_WhenOptionValueIsAnOption_ChangesNothing(
        string command,
        string option,
        string value
    )
    {
        using var workspace = await CreateInstalledWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            $"Option '{option}' requires a value, but found option '{value}'."
        );
    }

    [Test]
    [Arguments("install first \u2013dry-run", TypographicDashHint)]
    [Arguments("install \u2014dry-run first", TypographicDashHint)]
    [Arguments("install first \u2013D second", TypographicDashHint)]
    [Arguments("install raw-link \u2013dry-run", TypographicDashHint)]
    [Arguments("install first /D", "Invalid pack reference '/D'.")]
    [Arguments("install Bad!Id first", "Invalid pack reference 'Bad!Id'.")]
    [Arguments("install first Bad!Id second", "Invalid pack reference 'Bad!Id'.")]
    [Arguments("install raw-link first Bad!Id", "Invalid pack reference 'Bad!Id'.")]
    [Arguments("install first second@latest", "Version 'latest' is not a valid semantic version.")]
    public async Task Install_WhenReferenceIsInvalid_ChangesNothing(string command, string error)
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(workspace.Path, command, error);
    }

    [Test]
    [Arguments("uninstall first \u2013dry-run", TypographicDashHint)]
    [Arguments("uninstall first second \u2014dry-run", TypographicDashHint)]
    [Arguments("uninstall \u2013D first", TypographicDashHint)]
    [Arguments("uninstall raw-link \u2013dry-run", TypographicDashHint)]
    [Arguments("uninstall first /D second", "Invalid pack reference '/D'.")]
    [Arguments("uninstall first Bad!Id", "Invalid pack reference 'Bad!Id'.")]
    [Arguments("uninstall first second@", "must use the form id@version.")]
    [Arguments("update first \u2013dry-run", TypographicDashHint)]
    [Arguments("update raw-link \u2014dry-run", TypographicDashHint)]
    [Arguments("update first /D second", "Invalid pack reference '/D'.")]
    [Arguments("update Bad!Id first", "Invalid pack reference 'Bad!Id'.")]
    public async Task InstalledRoots_WhenReferenceIsInvalid_ChangesNothing(
        string command,
        string error
    )
    {
        using var workspace = await CreateInstalledWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(workspace.Path, command, error);
    }

    [Test]
    [Arguments("install first -d --dry-run", "--dry-run")]
    [Arguments("install first -d -D", "-D")]
    [Arguments("install first -d -Da", "-Da")]
    [Arguments("install first -d -dD", "-dD")]
    [Arguments("install first -d=-D", "-D")]
    [Arguments("install first -d:-D", "-D")]
    [Arguments("install first --destination=--dry-run", "--dry-run")]
    [Arguments("install first --destination:--dry-run", "--dry-run")]
    [Arguments("install -d -D first second", "-D")]
    [Arguments("install first -d --bogus", "--bogus")]
    [Arguments("install first -d --dryrun", "--dryrun")]
    [Arguments("install first -d --DRY-RUN", "--DRY-RUN")]
    [Arguments("install first -d \u2013dry-run", "\u2013dry-run")]
    [Arguments("install first -d -1", "-1")]
    [Arguments("install raw-link --destination --dry-run", "--dry-run")]
    [Arguments("install raw-link -d -D", "-D")]
    [Arguments("install raw-link -d --bogus", "--bogus")]
    public async Task Install_WhenDestinationStartsWithDash_ChangesNothing(
        string command,
        string value
    )
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            // The console code page may not contain a typographic dash.
            value.StartsWith('-')
                ? $"Option '--destination' requires a directory, but found '{value}'. To use a directory with that name, write './{value}'."
                : "Option '--destination' requires a directory, but found '"
        );
    }

    [Test]
    [Arguments("./-D", "-D")]
    [Arguments("./--bogus", "--bogus")]
    [Arguments("sub/-x", "sub/-x")]
    public async Task Install_WhenDestinationWithDashIsEscaped_InstallsIntoIt(
        string destination,
        string expectedDirectory
    )
    {
        using var workspace = await CreateWorkspaceAsync();

        await RunAsync(workspace.Path, $"install first -d {destination}");

        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, expectedDirectory, "first.txt")))
            .IsTrue();
    }

    [Test]
    [Arguments("install raw-link -sv 1x", "Invalid skipped variable '1x'.")]
    [Arguments("install raw-link -p bogus", "Invalid parameter 'bogus'.")]
    [Arguments(
        "install raw-link -sv --bogus",
        "Option '--skip-variable' requires a value, but found '--bogus'."
    )]
    [Arguments(
        "install raw-link -p --bogus=x",
        "Option '--parameter' requires a value, but found '--bogus=x'."
    )]
    [Arguments(
        "install first --scripts --bogus",
        "Option '--scripts' requires a value, but found '--bogus'."
    )]
    public async Task Install_WhenOptionValueIsMalformed_ChangesNothing(
        string command,
        string error
    )
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(workspace.Path, command, error);
    }

    [Test]
    [Arguments("update raw-link -sv 1x", "Invalid skipped variable '1x'.")]
    [Arguments("update raw-link --parameter bogus", "Invalid parameter 'bogus'.")]
    [Arguments(
        "update raw-link --parameter --bogus",
        "Option '--parameter' requires a value, but found '--bogus'."
    )]
    [Arguments(
        "update -sv --bogus",
        "Option '--skip-variable' requires a value, but found '--bogus'."
    )]
    [Arguments("update raw-link --dry-run", "--dry-run is not available for named link updates.")]
    [Arguments("update first raw-link -D", "--dry-run is not available for named link updates.")]
    [Arguments(
        "update first raw-link --remove-modified",
        "--remove-modified is not available for named link updates."
    )]
    [Arguments("uninstall raw-link -D", "--dry-run is not available for named link uninstalls.")]
    [Arguments(
        "uninstall first raw-link --dry-run",
        "--dry-run is not available for named link uninstalls."
    )]
    public async Task InstalledRoots_WhenOptionCannotBeUsed_ChangesNothing(
        string command,
        string error
    )
    {
        using var workspace = await CreateInstalledWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(workspace.Path, command, error);
    }

    [Test]
    [Arguments("-p a=b", "managed/raw.txt")]
    [Arguments("-sv foo", "managed/raw.txt")]
    [Arguments("-nv -sv foo", "managed/raw.txt")]
    [Arguments("-d sub", "managed/raw.txt")]
    [Arguments("-d ../outside", "managed/raw.txt")]
    [Arguments("-d sub --remap-file managed/raw.txt=other.txt", "other.txt")]
    [Arguments("-d sub --remap-directory managed=other", "other/raw.txt")]
    public async Task Install_WhenLinkIsGivenPackOnlyValues_IgnoresThem(
        string options,
        string expectedFile
    )
    {
        using var workspace = await CreateWorkspaceAsync();

        await RunAsync(workspace.Path, $"install {LinkName} {options}");

        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, expectedFile)))
            .IsEqualTo("version one");
    }

    [Test]
    [Arguments("--parameter a=b")]
    [Arguments("-sv foo")]
    [Arguments("-nv -sv foo")]
    public async Task Update_WhenLinkIsGivenPackOnlyValues_IgnoresThem(string options)
    {
        using var workspace = await CreateInstalledWorkspaceAsync();

        await RunAsync(workspace.Path, $"update {LinkName} {options}");

        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "managed", "raw.txt")))
            .IsEqualTo("version two");
    }

    [Test]
    [Arguments(
        "install raw-link first -d sub --remap-file managed/raw.txt=other.txt",
        "--destination cannot be combined with --remap-directory or --remap-file."
    )]
    [Arguments(
        "install raw-link first -nv -sv foo",
        "--no-variables cannot be combined with --skip-variable."
    )]
    [Arguments(
        "install raw-link first -d ../outside",
        "Destination must resolve within the project directory."
    )]
    public async Task Install_WhenPackAfterLinkCannotUseOptions_ChangesNothing(
        string command,
        string error
    )
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(workspace.Path, command, error);
    }

    [Test]
    [Arguments("update raw-link first -nv -sv foo")]
    [Arguments("update first raw-link -nv -sv foo")]
    public async Task Update_WhenPackWithLinkCannotUseOptions_ChangesNothing(string command)
    {
        using var workspace = await CreateInstalledWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            "--no-variables cannot be combined with --skip-variable."
        );
    }

    [Test]
    [Arguments("install raw-link -D")]
    [Arguments("install raw-link --dry-run")]
    [Arguments("install -D raw-link first")]
    [Arguments("install first raw-link -D")]
    public async Task Install_WhenLinkIsPreviewed_ChangesNothing(string command)
    {
        using var workspace = await CreateWorkspaceAsync();

        await AssertRejectedWithoutChangesAsync(
            workspace.Path,
            command,
            "error: --dry-run is not available for named link installs."
        );
    }

    [Test]
    [Arguments("-D")]
    [Arguments("--dry-run")]
    public async Task InstallAndUpdate_WhenPackIsPreviewed_ShowPlanWithoutProjectChanges(
        string option
    )
    {
        using var workspace = await CreateWorkspaceAsync();
        var beforeInstall = ReadProject(workspace.Path);

        var install = await RunAsync(workspace.Path, $"install first {option}");

        await Assert.That(install.StandardOutput).Contains("Install plan");
        await Assert.That(ReadProject(workspace.Path)).IsEqualTo(beforeInstall);

        await RunAsync(workspace.Path, "install -- first");
        PublishUpdates(workspace.Path);
        var beforeUpdate = ReadProject(workspace.Path);

        var update = await RunAsync(workspace.Path, $"update first {option}");

        await Assert.That(update.StandardOutput).Contains("Update plan").And.Contains("2.0.0");
        await Assert.That(ReadProject(workspace.Path)).IsEqualTo(beforeUpdate);
    }

    [Test]
    [Arguments("uninstall first -D")]
    [Arguments("uninstall --dry-run first second")]
    public async Task Uninstall_WhenPackIsPreviewed_ShowsPlanWithoutProjectChanges(string command)
    {
        using var workspace = await CreateInstalledWorkspaceAsync();
        var before = ReadProject(workspace.Path);

        var preview = await RunAsync(workspace.Path, command);

        await Assert
            .That(preview.StandardOutput)
            .Contains("Uninstall plan")
            .And.Contains("first@1.0.0")
            .And.Contains("Delete  first.txt");
        await Assert.That(ReadProject(workspace.Path)).IsEqualTo(before);
    }

    [Test]
    [Arguments("install third --format json", "--format json requires --dry-run.")]
    [Arguments("update --format json", "--format json requires --dry-run.")]
    [Arguments("uninstall first --format json", "--format json requires --dry-run.")]
    [Arguments("install third fourth -D --format json", "supports one pack reference.")]
    [Arguments("update first second -D --format json", "supports one pack reference.")]
    [Arguments("uninstall first second -D --format json", "supports one pack reference.")]
    [Arguments(
        "install third -D --format json --prompt-parameters",
        "--format json cannot be combined with --prompt-parameters"
    )]
    [Arguments(
        "update -D --format json --prompt",
        "--format json cannot be combined with --prompt"
    )]
    [Arguments(
        "install raw-link -D --format json",
        "--dry-run is not available for named link installs."
    )]
    [Arguments(
        "update raw-link -D --format json",
        "--dry-run is not available for named link updates."
    )]
    [Arguments(
        "uninstall raw-link -D --format json",
        "--dry-run is not available for named link uninstalls."
    )]
    [Arguments("install third -D --format=json --bogus", "'--bogus'")]
    [Arguments("update first --format json -D -p bogus=", "bogus")]
    [Arguments("uninstall Bad!Id -D --format json", "Invalid pack reference 'Bad!Id'.")]
    public async Task Json_WhenUsageIsInvalid_WritesOnlyFailureEnvelope(
        string command,
        string error
    )
    {
        using var workspace = await CreateInstalledWorkspaceAsync();
        var before = ReadTree(workspace.Path);

        var result = await CliProcess.InvokeAsync(workspace.Path, command.Split(' '));

        await Assert.That(result.ExitCode).IsEqualTo(1).Because(result.StandardError);
        // The redirected console escapes the line breaks that it adds to long messages.
        await Assert
            .That(result.StandardError.Replace("\\u000d", "").Replace("\\u000a", ""))
            .Contains(error);
        using var document = JsonDocument.Parse(result.StandardOutput);
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo(command.Split(' ')[0]);
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
        await Assert.That(ReadTree(workspace.Path)).IsEqualTo(before);
    }

    [Test]
    public async Task Json_WhenProjectStateIsUnreadable_WritesOnlyFailureEnvelope()
    {
        using var workspace = await CreateInstalledWorkspaceAsync();
        File.WriteAllText(Path.Combine(workspace.Path, "lunapack-lock.yml"), "packs: 1\n");

        foreach (var command in new[] { "install third", "update", "uninstall first" })
        {
            var result = await CliProcess.InvokeAsync(
                workspace.Path,
                [.. command.Split(' '), "--dry-run", "--format", "json"]
            );

            await Assert.That(result.ExitCode).IsEqualTo(1);
            await Assert.That(result.StandardError).Contains("error: ");
            using var document = JsonDocument.Parse(result.StandardOutput);
            await Assert
                .That(document.RootElement.GetProperty("result").ValueKind)
                .IsEqualTo(JsonValueKind.Null);
        }
    }

    private static async Task AssertRejectedWithoutChangesAsync(
        string workspacePath,
        string command,
        string expectedError
    )
    {
        var before = ReadTree(workspacePath);

        var result = await CliProcess.InvokeAsync(workspacePath, command.Split(' '));

        var output = result.StandardOutput + result.StandardError;
        await Assert.That(result.ExitCode).IsEqualTo(1).Because(output);
        await Assert.That(output).Contains(expectedError);
        await Assert.That(ReadTree(workspacePath)).IsEqualTo(before);
    }

    private static Task<TestWorkspace> CreateWorkspaceAsync() =>
        _registeredTemplate.CreateWorkspaceAsync();

    private static Task<TestWorkspace> CreateInstalledWorkspaceAsync() =>
        _installedTemplate.CreateWorkspaceAsync();

    private static async Task BuildRegisteredAsync(string workspacePath)
    {
        WritePack(workspacePath, "first", "1.0.0");
        WritePack(workspacePath, "second", "1.0.0");
        File.WriteAllText(Path.Combine(workspacePath, "source", "raw.txt"), "version one");
        await RunAsync(workspacePath, "init");
        await RunAsync(workspacePath, "sources add local local source");
        await RunAsync(
            workspacePath,
            $"links add {LinkName} --source local --include raw.txt --target managed"
        );
    }

    private static async Task BuildInstalledAsync(string workspacePath)
    {
        await _registeredTemplate.CopyToAsync(workspacePath);
        await RunAsync(workspacePath, "install first second");
        await RunAsync(workspacePath, $"install {LinkName}");
        PublishUpdates(workspacePath);
    }

    private static void PublishUpdates(string workspacePath)
    {
        WritePack(workspacePath, "first", "2.0.0");
        WritePack(workspacePath, "second", "2.0.0");
        File.WriteAllText(Path.Combine(workspacePath, "source", "raw.txt"), "version two");
    }

    private static void WritePack(string workspacePath, string id, string version)
    {
        var directory = Directory.CreateDirectory(Path.Combine(workspacePath, "source", id));
        File.WriteAllText(
            Path.Combine(directory.FullName, "pack.yml"),
            $"id: {id}\nversion: {version}\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: content.txt\n    target: {id}.txt\n"
        );
        File.WriteAllText(Path.Combine(directory.FullName, "content.txt"), $"{id} {version}\n");
    }

    private static async Task<CliResult> RunAsync(string workspacePath, string command)
    {
        var result = await CliProcess.InvokeAsync(workspacePath, command.Split(' '));
        await Assert
            .That(result.ExitCode)
            .IsEqualTo(0)
            .Because($"{command}: {result.StandardOutput}{result.StandardError}");
        return result;
    }

    private static string ReadTree(string workspacePath) =>
        WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadTree(workspacePath));

    private static string ReadProject(string workspacePath) =>
        WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(workspacePath));
}
