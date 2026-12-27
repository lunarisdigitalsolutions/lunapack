using System.Globalization;
using System.IO.Abstractions.TestingHelpers;
using System.Text.RegularExpressions;
using Lunapack.Cli.Doctor;
using Lunapack.Cli.Project;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests;

public sealed class CliApplicationTests
{
    [Test]
    public async Task Doctor_WhenNetworkOptionIsUsed_ForwardsSelectedWorkspace()
    {
        var ansiConsole = new SpectreTestConsole();
        var doctor = new RecordingDoctorService();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole, doctorService: doctor);

        var exitCode = await workspace.Application.RunAsync(
            ["doctor", "--network", "--workspace", "nested"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(doctor.CheckNetwork).IsTrue();
        await Assert
            .That(doctor.ProjectDirectory)
            .IsEqualTo(Path.Combine(workspace.Path, "nested"));
        await Assert.That(ansiConsole.Output).Contains("[PASS] Environment");
    }

    [Test]
    public async Task Doctor_WhenAResultIsBlocking_ReturnsNonZero()
    {
        var ansiConsole = new SpectreTestConsole();
        var doctor = new RecordingDoctorService(hasFailure: true);
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole, doctorService: doctor);

        var exitCode = await workspace.Application.RunAsync(["doctor"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(ansiConsole.Output).Contains("[FAIL] Environment");
    }

    [Test]
    public async Task Doctor_WhenDiagnosticContainsControls_SanitizesOutput()
    {
        var ansiConsole = new SpectreTestConsole();
        var doctor = new RecordingDoctorService(
            name: "unsafe\rname",
            message: "first\n\u001b]0;secret\u0007"
        );
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole, doctorService: doctor);

        var exitCode = await workspace.Application.RunAsync(["doctor"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).DoesNotContain("\u001b");
        await Assert.That(ansiConsole.Output).Contains(@"\u000D");
        await Assert.That(ansiConsole.Output).Contains(@"\u001B");
    }

    [Test]
    public async Task Complete_WhenCommandLineIsPartial_ReturnsContextualSuggestions()
    {
        using var workspace = new TestWorkspace();
        CreatePack(
            workspace.Path,
            "dotnet-sdk",
            "id: dotnet-sdk\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: sdk.txt\n",
            "sdk"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );

        await using var output = new StringWriter();
        var commandLine = "luna install dot";
        var exitCode = await workspace.Application.RunAsync(
            [
                "complete",
                "--position",
                commandLine.Length.ToString(CultureInfo.InvariantCulture),
                commandLine,
            ],
            workspace.Path,
            output
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("dotnet-sdk");

        var commandSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna pa"
        );
        var subcommandSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna pack se"
        );
        var argumentSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna remap set d"
        );

        await Assert.That(commandSuggestions).Contains("pack");
        await Assert.That(subcommandSuggestions).Contains("set");
        await Assert.That(argumentSuggestions).Contains("directory");
    }

    [Test]
    public async Task Complete_WhenPositionExceedsCommandLine_ReturnsNoSuggestions()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await using var output = new StringWriter();
        const string commandLine = "luna sources";

        var exitCode = await workspace.Application.RunAsync(
            [
                "complete",
                "--position",
                (commandLine.Length + 1).ToString(CultureInfo.InvariantCulture),
                commandLine,
            ],
            workspace.Path,
            output
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(ansiConsole.Output).IsEmpty();
    }

    [Test]
    public async Task Complete_WhenInstallPositionIncludesStrippedSpace_ReturnsAvailablePacks()
    {
        using var workspace = new TestWorkspace();
        CreatePack(
            workspace.Path,
            "dotnet-sdk",
            "id: dotnet-sdk\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: sdk.txt\n",
            "sdk"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        await using var output = new StringWriter();
        const string commandLine = "luna install";

        var exitCode = await workspace.Application.RunAsync(
            [
                "complete",
                "--position",
                (commandLine.Length + 1).ToString(CultureInfo.InvariantCulture),
                commandLine,
            ],
            workspace.Path,
            output
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("dotnet-sdk");
    }

    [Test]
    [Arguments("install")]
    [Arguments("inspect")]
    [Arguments("uninstall")]
    [Arguments("update")]
    [Arguments("validate")]
    public async Task PackCommandHelp_WhenPackCompletionsExist_ShowsStableArgumentName(
        string command
    )
    {
        using var workspace = new TestWorkspace();
        CreatePack(
            workspace.Path,
            "dotnet-sdk",
            "id: dotnet-sdk\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: sdk.txt\n",
            "sdk"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        await workspace.Application.RunAsync(
            ["install", "dotnet-sdk", "--scripts", "skip"],
            workspace.Path
        );
        await using var output = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            [command, "--help"],
            workspace.Path,
            output
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("<pack-reference>");
        await Assert.That(output.ToString()).DoesNotContain("<dotnet-sdk>");
    }

    [Test]
    public async Task SourceCommandHelp_WhenSourceCompletionsExist_ShowsStableArgumentName()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        Directory.CreateDirectory(Path.Combine(workspace.Path, "source"));
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        await using var output = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "rm", "--help"],
            workspace.Path,
            output
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("<name>");
        await Assert.That(output.ToString()).DoesNotContain("<local>");
    }

    [Test]
    public async Task CompletionsScript_WhenSupportedShellRequested_EmitsNativeRegistration()
    {
        using var workspace = new TestWorkspace();
        var shells = new[]
        {
            (Name: "bash", Marker: "complete -f -F"),
            (Name: "fish", Marker: "complete -f -c luna"),
            (Name: "nushell", Marker: "nu-complete luna"),
            (Name: "pwsh", Marker: "Register-ArgumentCompleter"),
            (Name: "zsh", Marker: "compdef"),
        };

        foreach (var (Name, Marker) in shells)
        {
            await using var output = new StringWriter();
            var exitCode = await workspace.Application.RunAsync(
                ["completions", "script", Name],
                workspace.Path,
                output
            );

            await Assert.That(exitCode).IsEqualTo(0).Because(Name);
            await Assert.That(output.ToString()).Contains(Marker).Because(Name);
            await Assert.That(output.ToString()).Contains("luna complete").Because(Name);
        }
    }

    [Test]
    public async Task CompletionsScriptInstall_WhenConfirmationDefaultsToNo_DoesNotCreateProfile()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Input.PushKey(ConsoleKey.Enter);
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var profilePath = Path.Combine(workspace.Path, "profile", ".bashrc");

        var exitCode = await workspace.Application.RunAsync(
            ["completions", "script", "bash", "--install"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("Destination:");
        await Assert.That(ansiConsole.Output).Contains(".bashrc");
        await Assert.That(ansiConsole.Output).Contains("complete -f -F");
        await Assert.That(File.Exists(profilePath)).IsFalse();
    }

    [Test]
    public async Task CompletionsScriptInstall_WhenConfirmed_AppendsScriptToProfile()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Input.PushKey(ConsoleKey.Y);
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var profilePath = Path.Combine(workspace.Path, "profile", ".bashrc");
        Directory.CreateDirectory(Path.GetDirectoryName(profilePath)!);
        await File.WriteAllTextAsync(profilePath, "# existing\n");

        var exitCode = await workspace.Application.RunAsync(
            ["completions", "script", "bash", "--install"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(profilePath)).StartsWith("# existing\n");
        await Assert.That(await File.ReadAllTextAsync(profilePath)).Contains("complete -f -F");
    }

    [Test]
    public async Task Completion_WhenWorkspaceHasKnownValues_ReturnsContextualSuggestions()
    {
        using var workspace = new TestWorkspace();
        CreatePack(
            workspace.Path,
            "dotnet-sdk",
            "id: dotnet-sdk\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: sdk.txt\n",
            "sdk"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        await workspace.Application.RunAsync(
            [
                "links",
                "add",
                "dotnet-link",
                "--source",
                "local",
                "--include",
                "dotnet-sdk/pack.yml",
            ],
            workspace.Path
        );
        await workspace.Application.RunAsync(
            ["variables", "set", "companyName", "Lunaris"],
            workspace.Path
        );

        var installSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna install dot"
        );
        await workspace.Application.RunAsync(["install", "dotnet-sdk"], workspace.Path);
        var updateSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna update dot"
        );
        var sourceSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna sources rm loc"
        );
        var linkSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna links show dot"
        );
        var variableSuggestions = await GetCompletionsAsync(
            workspace.Application,
            workspace.Path,
            "luna variables rm comp"
        );

        await Assert.That(installSuggestions).Contains("dotnet-sdk");
        await Assert.That(installSuggestions).Contains("dotnet-link");
        await Assert.That(updateSuggestions).Contains("dotnet-sdk");
        await Assert.That(sourceSuggestions).Contains("local");
        await Assert.That(linkSuggestions).Contains("dotnet-link");
        await Assert.That(variableSuggestions).Contains("companyName");
    }

    [Test]
    public async Task Install_WhenRequiredParameterUnresolved_PromptsAndInstalls()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = true;
        ansiConsole.Input.PushTextWithEnter("Prompted Corporation");
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var packDirectory = Path.Combine(workspace.Path, "source", "license-mit");
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);
        File.WriteAllText(
            Path.Combine(packDirectory, "pack.yml"),
            "id: license-mit\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nparameters:\n  companyName:\n    type: string\n    required: true\n    displayName: Company name\n    description: Legal entity name.\nmanagedFiles:\n  - source: templates/content.txt\n    target: LICENSE.md\n    template: true\n"
        );
        File.WriteAllText(Path.Combine(templatesDirectory, "content.txt"), "{{ companyName }}");
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "license-mit"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("Company name");
        await Assert.That(ansiConsole.Output).Contains("Legal entity name.");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "LICENSE.md")))
            .IsEqualTo("Prompted Corporation");
    }

    [Test]
    public async Task Install_WhenNotInteractiveAndRequiredChoiceHasDefault_InstallsWithDefault()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await CreateRequiredChoicePackAsync(workspace, "    default: azure\n");

        var exitCode = await workspace.Application.RunAsync(
            ["install", "pipeline"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "platform.txt")))
            .IsEqualTo("azure");
    }

    [Test]
    public async Task Install_WhenNotInteractiveAndRequiredChoiceHasNoValue_FailsWithParameterName()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = false;
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await CreateRequiredChoicePackAsync(workspace, string.Empty);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "pipeline"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(ansiConsole.Output.ReplaceLineEndings(" "))
            .Contains("Cannot prompt for required parameter 'platform'");
        await Assert.That(ansiConsole.Output).Contains("--parameter platform=<value>");
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "platform.txt"))).IsFalse();
    }

    private static async Task CreateRequiredChoicePackAsync(
        TestWorkspace workspace,
        string defaultLine
    )
    {
        var packDirectory = Path.Combine(workspace.Path, "source", "pipeline");
        Directory.CreateDirectory(packDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(packDirectory, "pack.yml"),
            "id: pipeline\nversion: 1.0.0\nlicense: MIT\nauthor: Example Author\nparameters:\n  platform:\n    type: enum\n    required: true\n    values: [github, azure]\n"
                + defaultLine
                + "managedFiles:\n  - source: platform.txt\n    target: platform.txt\n    template: true\n"
        );
        await File.WriteAllTextAsync(Path.Combine(packDirectory, "platform.txt"), "{{ platform }}");
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
    }

    [Test]
    public async Task InstallDryRun_WhenOptionalParameterControlsReference_PromptsBeforePlanning()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = true;
        ansiConsole.Input.PushTextWithEnter("n");
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var sourceDirectory = Path.Combine(workspace.Path, "source");
        var rootDirectory = Path.Combine(sourceDirectory, "root");
        var dependencyDirectory = Path.Combine(sourceDirectory, "dependency");
        Directory.CreateDirectory(rootDirectory);
        Directory.CreateDirectory(dependencyDirectory);
        File.WriteAllText(
            Path.Combine(rootDirectory, "pack.yml"),
            "id: root\nversion: 1.0.0\nlicense: MIT\nauthor: Example Author\nparameters:\n  includeDependency:\n    type: bool\n    default: true\n    displayName: Include dependency\npacks:\n  - id: dependency\n    version: 1.0.0\n    condition: includeDependency\n"
        );
        File.WriteAllText(
            Path.Combine(dependencyDirectory, "pack.yml"),
            "id: dependency\nversion: 1.0.0\nlicense: MIT\nauthor: Example Author\nparameters:\n  branchDetail:\n    type: string\n    required: true\n    displayName: Branch detail\nmanagedFiles:\n  - source: dependency.txt\n    target: dependency.txt\n"
        );
        File.WriteAllText(Path.Combine(dependencyDirectory, "dependency.txt"), "dependency");
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["install", "root", "--dry-run"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("Include dependency");
        await Assert.That(ansiConsole.Output).DoesNotContain("Branch detail");
        await Assert.That(ansiConsole.Output).DoesNotContain("dependency.txt");
        var skippedOutputStart = ansiConsole.Output.Length;

        var skippedExitCode = await workspace.Application.RunAsync(
            [
                "install",
                "root",
                "--dry-run",
                "--skip-parameters",
                "--parameter",
                "branchDetail=provided",
            ],
            workspace.Path
        );
        var skippedOutput = ansiConsole.Output[skippedOutputStart..];

        await Assert.That(skippedExitCode).IsEqualTo(0);
        await Assert.That(skippedOutput).DoesNotContain("Include dependency");
        await Assert.That(skippedOutput).DoesNotContain("Branch detail");
        await Assert.That(skippedOutput).Contains("dependency.txt");
    }

    [Test]
    public async Task InstallDryRun_WhenSkipAndPromptParametersSpecified_ReturnsFailure()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "example", "--dry-run", "--skip-parameters", "--prompt-parameters"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(ansiConsole.Output).Contains("--skip-parameters");
        await Assert.That(ansiConsole.Output).Contains("--prompt-parameters");
    }

    [Test]
    public async Task Install_WhenPackHasNoParameters_PersistsRequestedRoot()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        var packDirectory = Path.Combine(workspace.Path, "source", "example");
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);
        File.WriteAllText(
            Path.Combine(packDirectory, "pack.yml"),
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: example.txt\n"
        );
        File.WriteAllText(Path.Combine(templatesDirectory, "content.txt"), "example");
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(["install", "example"], workspace.Path);
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).DoesNotContain("error:");
        await Assert
            .That(state.RequireValue().Configuration.Packs.Single().Id)
            .IsEqualTo("example");
        await Assert.That(state.RequireValue().LockFile.Packs.Single().Id).IsEqualTo("example");
    }

    [Test]
    public async Task Install_WhenExistingRootHasRequiredParameter_DoesNotPromptForNewUnrelatedRoot()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        CreatePack(
            workspace.Path,
            "license",
            "id: license\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nparameters:\n  companyName:\n    type: string\n    required: true\nmanagedFiles:\n  - source: templates/content.txt\n    target: LICENSE.md\n    template: true\n",
            "{{ companyName }}"
        );
        CreatePack(
            workspace.Path,
            "sdk",
            "id: sdk\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: sdk.txt\n",
            "sdk"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        await workspace.Application.RunAsync(
            ["install", "license", "--parameter", "companyName=Lunaris"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(["install", "sdk"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).DoesNotContain("Company name");
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "sdk.txt")))
            .IsEqualTo("sdk");
    }

    [Test]
    public async Task Install_WhenSourceContainsUnrelatedInvalidPack_WarnsAndContinues()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        CreatePack(
            workspace.Path,
            "example",
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: example.txt\n",
            "example"
        );
        var invalidPackDirectory = Path.Combine(workspace.Path, "source", "invalid");
        Directory.CreateDirectory(invalidPackDirectory);
        File.WriteAllText(
            Path.Combine(invalidPackDirectory, "pack.yml"),
            "id: invalid\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/missing.txt\n    target: missing.txt\n"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(["install", "example"], workspace.Path);
        var output = Regex.Replace(
            ansiConsole.Output,
            @"\x1B\[[0-?]*[ -/]*[@-~]",
            "",
            RegexOptions.NonBacktracking
        );
        output = Regex.Replace(output, @"\s+", " ", RegexOptions.NonBacktracking);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(output).Contains("warning:");
        await Assert
            .That(output)
            .Contains("Ignoring invalid pack manifest (pack directory invalid)");
        await Assert.That(output).Contains("Referenced pack files are missing.");
        await Assert.That(output).DoesNotContain(workspace.Path);
        await Assert
            .That(File.ReadAllText(Path.Combine(workspace.Path, "example.txt")))
            .IsEqualTo("example");
    }

    [Test]
    public async Task Init_WhenManifestMissing_CreatesSchemaValidManifest()
    {
        using var workspace = new TestWorkspace();

        var exitCode = await workspace.Application.RunAsync(["init"], workspace.Path);
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(state.IsSuccess).IsTrue();
        var projectState = state.RequireValue();
        await Assert.That(projectState.Configuration.SchemaVersion).IsEqualTo(1);
        await Assert.That(projectState.Configuration.Sources).IsEmpty();
        await Assert.That(projectState.Configuration.Packs).IsEmpty();
        await Assert.That(projectState.LockFile.SchemaVersion).IsEqualTo(1);
        await Assert.That(projectState.LockFile.Packs).IsEmpty();
    }

    [Test]
    public async Task Init_WhenManifestExists_PreservesExistingContent()
    {
        using var workspace = new TestWorkspace();
        var manifestPath = Path.Combine(workspace.Path, ProjectManifestStore.FileName);
        const string existingManifest =
            "schemaVersion: 1\nsources: []\npacks: []\ntrust:\n  sources: []\n  packs: []\n";
        File.WriteAllText(manifestPath, existingManifest);

        var exitCode = await workspace.Application.RunAsync(["init"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(existingManifest);
    }

    [Test]
    public async Task Init_WhenLockFileExists_PreservesExistingContent()
    {
        using var workspace = new TestWorkspace();
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        const string existingLockFile = "schemaVersion: 1\npacks: []\n";
        File.WriteAllText(lockFilePath, existingLockFile);

        var exitCode = await workspace.Application.RunAsync(["init"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(lockFilePath)).IsEqualTo(existingLockFile);
        await Assert
            .That(
                File.Exists(Path.Combine(workspace.Path, ProjectStateStore.ConfigurationFileName))
            )
            .IsFalse();
    }

    [Test]
    public async Task Inspect_WhenGlobalRemappingMatches_DisplaysEffectiveManagedTarget()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        CreatePack(
            workspace.Path,
            "inspectable",
            "id: inspectable\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: docs/adr/template.md\n",
            "content"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        state.Configuration.Remap = new ProjectConfiguration.Remapping
        {
            Directories = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["docs/adr"] = "docs/architecture/adr",
            },
        };
        await workspace.StateStore.SaveAsync(workspace.Path, state);

        var exitCode = await workspace.Application.RunAsync(
            ["inspect", "inspectable"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0).Because(ansiConsole.Output);
        await Assert
            .That(ansiConsole.Output)
            .Contains("docs/adr/template.md -> docs/architecture/adr/template.md");
        await Assert.That(ansiConsole.Output).DoesNotContain("templates/template.md");
    }

    [Test]
    public async Task Command_WhenArgumentsUnsupported_ReturnsFailure()
    {
        using var workspace = new TestWorkspace();

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
    }

    [Test]
    public async Task Help_WhenRequested_ReturnsSuccess()
    {
        using var workspace = new TestWorkspace();

        var exitCode = await workspace.Application.RunAsync(["--help"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
    }

    [Test]
    public async Task Variables_SetThenList_PersistsAndRendersVariable()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);

        var setExitCode = await workspace.Application.RunAsync(
            ["variables", "set", "companyName", "Lunaris"],
            workspace.Path
        );
        var listExitCode = await workspace.Application.RunAsync(
            ["variables", "list"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(setExitCode).IsEqualTo(0);
        await Assert.That(listExitCode).IsEqualTo(0);
        await Assert
            .That(state.RequireValue().Configuration.Variables["companyName"])
            .IsEqualTo("Lunaris");
        await Assert.That(ansiConsole.Output).Contains("Project variables");
        await Assert.That(ansiConsole.Output).Contains("companyName");
        await Assert.That(ansiConsole.Output).Contains("Lunaris");
    }

    [Test]
    public async Task Variables_Remove_WhenVariableConfigured_RemovesVariable()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["variables", "set", "companyName", "Lunaris"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["variables", "rm", "companyName"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(state.RequireValue().Configuration.Variables)
            .DoesNotContainKey("companyName");
    }

    [Test]
    public async Task Remap_WhenDirectoryProvided_PersistsNormalizedMapping()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["remap", "set", "directory", "docs\\adr", "docs/internal/decisions/"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert
            .That(state.RequireValue().Configuration.Remap.RequireNotNull().Directories["docs/adr"])
            .IsEqualTo("docs/internal/decisions");
        await Assert
            .That(
                File.ReadAllText(
                    Path.Combine(workspace.Path, ProjectStateStore.ConfigurationFileName)
                )
            )
            .DoesNotContain("\\");
    }

    [Test]
    public async Task Remap_WhenFileProvided_PreservesExistingDirectoryMapping()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["remap", "set", "directory", "docs/adr", "docs/internal/decisions"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["remap", "set", "file", "docs/adr/template.md", "docs/adr/_template.md"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);
        var remapping = state.RequireValue().Configuration.Remap.RequireNotNull();

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(remapping.Directories["docs/adr"]).IsEqualTo("docs/internal/decisions");
        await Assert
            .That(remapping.Files["docs/adr/template.md"])
            .IsEqualTo("docs/adr/_template.md");
    }

    [Test]
    public async Task Remap_ListAndRemove_WhenMappingConfigured_RendersThenRemovesMapping()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["remap", "set", "directory", "docs/adr", "docs/architecture/adr"],
            workspace.Path
        );

        var listExitCode = await workspace.Application.RunAsync(["remap", "list"], workspace.Path);
        var removeExitCode = await workspace.Application.RunAsync(
            ["remap", "rm", "directory", ".\\docs\\adr"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(listExitCode).IsEqualTo(0);
        await Assert.That(removeExitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("Managed target remappings");
        await Assert.That(ansiConsole.Output).Contains("docs/adr");
        await Assert.That(state.RequireValue().Configuration.Remap).IsNull();
    }

    [Test]
    public async Task Remap_WhenTargetAlreadyMapped_ReplacesDestination()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["remap", "set", "directory", "docs/adr", "docs/internal/decisions"],
            workspace.Path
        );

        var exitCode = await workspace.Application.RunAsync(
            ["remap", "set", "directory", "docs/adr", "docs/architecture/adr"],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);
        var mappings = state.RequireValue().Configuration.Remap.RequireNotNull().Directories;

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(mappings).Count().IsEqualTo(1);
        await Assert.That(mappings["docs/adr"]).IsEqualTo("docs/architecture/adr");
    }

    [Test]
    public async Task Remap_WhenKindOrPathInvalid_LeavesConfigurationUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var configurationPath = Path.Combine(
            workspace.Path,
            ProjectStateStore.ConfigurationFileName
        );
        var initialConfiguration = File.ReadAllText(configurationPath);

        var invalidKindExitCode = await workspace.Application.RunAsync(
            ["remap", "set", "folder", "docs/adr", "docs/internal/decisions"],
            workspace.Path
        );
        var escapingPathExitCode = await workspace.Application.RunAsync(
            ["remap", "set", "directory", "docs/adr", "../outside"],
            workspace.Path
        );

        await Assert.That(invalidKindExitCode).IsEqualTo(1);
        await Assert.That(escapingPathExitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
    }

    [Test]
    public async Task Discover_WhenVersionsOmitted_RendersLatestReleaseInVersionColumn()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureVersionedPackCatalogAsync(workspace);

        var exitCode = await workspace.Application.RunAsync(["discover"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("Version");
        await Assert.That(ansiConsole.Output).Contains("2.0.0");
        await Assert.That(ansiConsole.Output).DoesNotContain("1.0.0");
    }

    [Test]
    public async Task Discover_WhenVersionsSpecified_RendersRequestedRecentReleases()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureVersionedPackCatalogAsync(workspace);

        var exitCode = await workspace.Application.RunAsync(
            ["discover", "--versions", "2"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("2.0.0");
        await Assert.That(ansiConsole.Output).Contains("1.0.0");
    }

    [Test]
    public async Task Search_WhenVersionsOmitted_RendersLatestRelease()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureVersionedPackCatalogAsync(workspace);

        var exitCode = await workspace.Application.RunAsync(["search", "example"], workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("2.0.0");
        await Assert.That(ansiConsole.Output).DoesNotContain("1.0.0");
    }

    [Test]
    public async Task Search_WhenVersionsSpecified_RendersRequestedRecentReleases()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureVersionedPackCatalogAsync(workspace);

        var exitCode = await workspace.Application.RunAsync(
            ["search", "example", "--versions", "2"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("2.0.0");
        await Assert.That(ansiConsole.Output).Contains("1.0.0");
    }

    [Test]
    [Arguments("discover")]
    [Arguments("search")]
    public async Task CatalogCommand_WhenPackIsDraft_HidesItByDefault(string command)
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureDraftPackCatalogAsync(workspace);
        var arguments = string.Equals(command, "search", StringComparison.Ordinal)
            ? new[] { command, "example" }
            : [command];

        var exitCode = await workspace.Application.RunAsync(arguments, workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("public-example");
        await Assert.That(ansiConsole.Output).DoesNotContain("draft-example");
    }

    [Test]
    [Arguments("discover")]
    [Arguments("search")]
    public async Task CatalogCommand_WhenAllowDraftSpecified_IncludesDraftPack(string command)
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureDraftPackCatalogAsync(workspace);
        var arguments = string.Equals(command, "search", StringComparison.Ordinal)
            ? new[] { command, "example", "--allow-draft" }
            : [command, "--allow-draft"];

        var exitCode = await workspace.Application.RunAsync(arguments, workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("public-example");
        await Assert.That(ansiConsole.Output).Contains("draft-example");
    }

    [Test]
    public async Task Install_WhenPackIsDraftAndSpecifiedDirectly_InstallsPack()
    {
        using var workspace = new TestWorkspace();
        await ConfigureDraftPackCatalogAsync(workspace);

        var exitCode = await workspace.Application.RunAsync(
            ["install", "draft-example@1.0.0", "--scripts", "skip"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(workspace.Path, "draft-example.txt"))).IsTrue();
    }

    [Test]
    public async Task CatalogCommands_WhenVersionLimitExceedsTen_ReturnFailure()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await ConfigureVersionedPackCatalogAsync(workspace);

        var discoverExitCode = await workspace.Application.RunAsync(
            ["discover", "--versions", "11"],
            workspace.Path
        );
        var searchExitCode = await workspace.Application.RunAsync(
            ["search", "example", "--versions", "11"],
            workspace.Path
        );

        await Assert.That(discoverExitCode).IsEqualTo(1);
        await Assert.That(searchExitCode).IsEqualTo(1);
        await Assert.That(ansiConsole.Output).Contains("between 1 and 10");
    }

    [Test]
    public async Task PackCommandHelp_ReturnsSuccess()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);

        foreach (var command in new[] { "install", "validate", "inspect", "uninstall", "update" })
        {
            var exitCode = await workspace.Application.RunAsync(
                [command, "--help"],
                workspace.Path
            );

            await Assert.That(exitCode).IsEqualTo(0);
        }
    }

    [Test]
    public async Task SourceAddLocal_WhenDirectoryExists_RecordsSuppliedPath()
    {
        using var workspace = new TestWorkspace();
        const string sourcePath = "source";
        Directory.CreateDirectory(Path.Combine(workspace.Path, sourcePath));
        await workspace.Application.RunAsync(["init"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", sourcePath],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        var projectState = state.RequireValue();
        await Assert.That(projectState.Configuration.Sources).Count().IsEqualTo(1);
        await Assert
            .That(projectState.Configuration.Sources[0])
            .IsTypeOf<ProjectConfiguration.LocalSource>();
        var configuredSource = (ProjectConfiguration.LocalSource)
            projectState.Configuration.Sources[0];
        await Assert.That(configuredSource.Name).IsEqualTo("local");
        await Assert.That(configuredSource.Path).IsEqualTo(sourcePath);
        await Assert.That(configuredSource.Type).IsEqualTo("local");
    }

    private static async Task<string> GetCompletionsAsync(
        CliApplication application,
        string projectDirectory,
        string commandLine
    )
    {
        await using var output = new StringWriter();
        var exitCode = await application.RunAsync(
            [$"[suggest:{commandLine.Length}]", commandLine],
            projectDirectory,
            output
        );

        await Assert.That(exitCode).IsEqualTo(0);
        return output.ToString();
    }

    private static void CreatePack(
        string projectDirectory,
        string id,
        string manifest,
        string contents
    )
    {
        var templatesDirectory = Path.Combine(projectDirectory, "source", id, "templates");
        Directory.CreateDirectory(templatesDirectory);
        File.WriteAllText(Path.Combine(templatesDirectory, "..", "pack.yml"), manifest);
        File.WriteAllText(Path.Combine(templatesDirectory, "content.txt"), contents);
    }

    private static async Task ConfigureVersionedPackCatalogAsync(TestWorkspace workspace)
    {
        CreatePack(
            workspace.Path,
            "example-v1",
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: example.txt\n",
            "example"
        );
        CreatePack(
            workspace.Path,
            "example-v2",
            "id: example\nversion: 2.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: example.txt\n",
            "example"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
    }

    private static async Task ConfigureDraftPackCatalogAsync(TestWorkspace workspace)
    {
        CreatePack(
            workspace.Path,
            "public-example",
            "id: public-example\nversion: 1.0.0\nlicense: MIT\nauthor: Example Author\nmanagedFiles:\n  - source: templates/content.txt\n    target: public-example.txt\n",
            "public"
        );
        CreatePack(
            workspace.Path,
            "draft-example",
            "id: draft-example\nversion: 1.0.0\ndraft: true\nlicense: MIT\nauthor: Example Author\nmanagedFiles:\n  - source: templates/content.txt\n    target: draft-example.txt\n",
            "draft"
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
    }

    [Test]
    public async Task SourceAddGit_WhenValid_RecordsConfiguredValues()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init", "-w", workspace.Path], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            [
                "sources",
                "add",
                "git",
                "git",
                "https://example.test/packs.git",
                "-r",
                "main",
                "-p",
                "packs/platform",
            ],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        var source = state.RequireValue().Configuration.Sources.Single();
        await Assert.That(source).IsTypeOf<ProjectConfiguration.GitSource>();
        var gitSource = (ProjectConfiguration.GitSource)source;
        await Assert.That(gitSource.Name).IsEqualTo("git");
        await Assert.That(gitSource.Url).IsEqualTo("https://example.test/packs.git");
        await Assert.That(gitSource.Ref).IsEqualTo("refs/heads/main");
        await Assert.That(gitSource.Path).IsEqualTo("packs/platform");
    }

    [Test]
    public async Task SourceAddGitHub_WhenValid_RecordsEquivalentGitSource()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);

        var exitCode = await workspace.Application.RunAsync(
            [
                "sources",
                "add",
                "github",
                "github",
                "acme/engineering-packs",
                "--ref",
                "main",
                "--path",
                "packs/platform",
            ],
            workspace.Path
        );
        var state = await workspace.StateStore.LoadAsync(workspace.Path);

        await Assert.That(exitCode).IsEqualTo(0);
        var source = state.RequireValue().Configuration.Sources.Single();
        await Assert.That(source).IsTypeOf<ProjectConfiguration.GitSource>();
        var gitSource = (ProjectConfiguration.GitSource)source;
        await Assert.That(gitSource.Name).IsEqualTo("github");
        await Assert.That(gitSource.Url).IsEqualTo("https://github.com/acme/engineering-packs.git");
        await Assert.That(gitSource.Ref).IsEqualTo("refs/heads/main");
        await Assert.That(gitSource.Path).IsEqualTo("packs/platform");
    }

    [Test]
    public async Task SourceAddGitHub_WhenRepositoryIsMalformed_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var configurationPath = Path.Combine(
            workspace.Path,
            ProjectStateStore.ConfigurationFileName
        );
        var initialConfiguration = File.ReadAllText(configurationPath);

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "github", "github", "acme/engineering/packs"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
    }

    [Test]
    public async Task SourceAddGit_WhenDuplicate_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var sourceArguments = new[]
        {
            "sources",
            "add",
            "git",
            "git",
            "https://example.test/packs.git",
            "--ref",
            "main",
        };
        await workspace.Application.RunAsync(sourceArguments, workspace.Path);
        var configurationPath = Path.Combine(
            workspace.Path,
            ProjectStateStore.ConfigurationFileName
        );
        var initialConfiguration = File.ReadAllText(configurationPath);

        var exitCode = await workspace.Application.RunAsync(sourceArguments, workspace.Path);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
    }

    [Test]
    public async Task SourceAddGit_WhenNameUsedByLocalSource_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.Path, "source"));
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "shared", "source"],
            workspace.Path
        );
        var configurationPath = Path.Combine(
            workspace.Path,
            ProjectStateStore.ConfigurationFileName
        );
        var initialConfiguration = File.ReadAllText(configurationPath);

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "git", "shared", "https://example.test/packs.git"],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
    }

    [Test]
    public async Task SourceAddGit_WhenPathEscapesRepository_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var configurationPath = Path.Combine(
            workspace.Path,
            ProjectStateStore.ConfigurationFileName
        );
        var initialConfiguration = File.ReadAllText(configurationPath);

        var exitCode = await workspace.Application.RunAsync(
            [
                "sources",
                "add",
                "git",
                "git",
                "https://example.test/packs.git",
                "--path",
                "../packs",
            ],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
    }

    [Test]
    public async Task SourceAddLocal_WhenManifestMissing_LeavesProjectUnchanged()
    {
        using var workspace = new TestWorkspace();
        var sourcePath = Directory.CreateDirectory(Path.Combine(workspace.Path, "source")).FullName;

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", sourcePath],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(File.Exists(Path.Combine(workspace.Path, ProjectManifestStore.FileName)))
            .IsFalse();
    }

    [Test]
    public async Task SourceAddLocal_WhenDirectoryMissing_LeavesManifestUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var manifestPath = Path.Combine(workspace.Path, ProjectManifestStore.FileName);
        var initialManifest = File.ReadAllText(manifestPath);
        const string unavailablePath = "missing";

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", unavailablePath],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(initialManifest);
    }

    [Test]
    public async Task SourceAddLocal_WhenPathDuplicated_LeavesManifestUnchanged()
    {
        using var workspace = new TestWorkspace();
        const string sourcePath = "source";
        Directory.CreateDirectory(Path.Combine(workspace.Path, sourcePath));
        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "first", sourcePath],
            workspace.Path
        );
        var manifestPath = Path.Combine(workspace.Path, ProjectManifestStore.FileName);
        var initialManifest = File.ReadAllText(manifestPath);

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local", "second", sourcePath],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(initialManifest);
    }

    [Test]
    public async Task SourceAddLocal_WhenManifestInvalid_LeavesManifestUnchanged()
    {
        using var workspace = new TestWorkspace();
        const string sourcePath = "source";
        Directory.CreateDirectory(Path.Combine(workspace.Path, sourcePath));
        var manifestPath = Path.Combine(workspace.Path, ProjectManifestStore.FileName);
        const string invalidManifest = "schemaVersion: 3\nsources: []\npacks: []\n";
        File.WriteAllText(manifestPath, invalidManifest);
        File.WriteAllText(
            Path.Combine(workspace.Path, ProjectStateStore.LockFileName),
            "schemaVersion: 1\npacks: []\n"
        );

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", sourcePath],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(manifestPath)).IsEqualTo(invalidManifest);
    }

    [Test]
    public async Task SourceAddLocal_WhenPathAbsolute_LeavesProjectStateUnchanged()
    {
        using var workspace = new TestWorkspace();
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var configurationPath = Path.Combine(
            workspace.Path,
            ProjectStateStore.ConfigurationFileName
        );
        var lockFilePath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var initialConfiguration = File.ReadAllText(configurationPath);
        var initialLockFile = File.ReadAllText(lockFilePath);

        var exitCode = await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", workspace.Path],
            workspace.Path
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(File.ReadAllText(configurationPath)).IsEqualTo(initialConfiguration);
        await Assert.That(File.ReadAllText(lockFilePath)).IsEqualTo(initialLockFile);
    }

    [Test]
    public async Task SourceAddLocal_WhenMockFilesystemDirectoryMissing_ReturnsFailure()
    {
        var fileSystem = new MockFileSystem();
        var application = new CliApplication(fileSystem, TestConsole.CreateAnsiConsole());

        var exitCode = await application.RunAsync(
            ["sources", "add", "local", "local", @"C:\packs"],
            @"C:\project"
        );

        await Assert.That(exitCode).IsEqualTo(1);
    }

    private sealed class RecordingDoctorService(
        bool hasFailure = false,
        string name = "Environment",
        string message = "Checked."
    ) : IDoctorService
    {
        public bool CheckNetwork { get; private set; }

        public string? ProjectDirectory { get; private set; }

        public Task<DoctorReport> InspectAsync(
            string projectDirectory,
            bool checkNetwork,
            CancellationToken cancellationToken = default
        )
        {
            ProjectDirectory = projectDirectory;
            CheckNetwork = checkNetwork;
            return Task.FromResult(
                new DoctorReport([
                    new DoctorCheckResult(
                        name,
                        hasFailure ? DoctorCheckStatus.Fail : DoctorCheckStatus.Pass,
                        message
                    ),
                ])
            );
        }
    }
}
