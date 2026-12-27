using System.Text.Json;
using Lunapack.Cli.Project;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Application.Diagnostics;

public sealed class CliApplicationJsonOutputTests
{
    [Test]
    public async Task Scenario_AuditJson_PreservesEmptyArraysWithoutTextOutput()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        using var document = JsonDocument.Parse(output.ToString());
        var result = document.RootElement.GetProperty("result");
        await Assert.That(result.GetProperty("packs").GetArrayLength()).IsZero();
        await Assert.That(result.GetProperty("links").GetArrayLength()).IsZero();
        await Assert.That(document.RootElement.GetProperty("findings").GetArrayLength()).IsZero();
        await Assert
            .That(
                document.RootElement.GetProperty("summary").GetProperty("totalFindings").GetInt32()
            )
            .IsZero();
    }

    [Test]
    public async Task Scenario_StrictAuditJson_WritesStrictResultWithoutTextOutput()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--strict", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(error.ToString()).IsEmpty();
        using var document = JsonDocument.Parse(output.ToString());
        var result = document.RootElement.GetProperty("result");
        await Assert.That(result.GetProperty("mode").GetString()).IsEqualTo("strict");
        await Assert.That(result.GetProperty("outcome").GetString()).IsEqualTo("clean");
        await Assert
            .That(result.GetProperty("integrity").GetProperty("targets").GetArrayLength())
            .IsZero();
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
    }

    [Test]
    public async Task Scenario_AuditUnsupportedFormat_WritesOnlyErrorOutput()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "yaml"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(error.ToString()).Contains("Unsupported output format");
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
    }

    [Test]
    public async Task Scenario_AuditMissingFormatValue_WritesOnlyParseErrors()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(error.ToString()).Contains("Unsupported output format");
        await Assert.That(ansiConsole.Output).IsEmpty();
    }

    [Test]
    public async Task Scenario_AuditJsonHelp_WritesHelpToStandardError()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "json", "--help"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(error.ToString()).Contains("Usage:");
        await Assert.That(ansiConsole.Output).IsEmpty();
    }

    [Test]
    public async Task Scenario_AuditInvalidFormatHelp_WritesOnlyFormatError()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "yaml", "--help"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(error.ToString()).Contains("Unsupported output format");
        await Assert.That(error.ToString()).DoesNotContain("Usage:");
        await Assert.That(ansiConsole.Output).IsEmpty();
    }

    [Test]
    public async Task Scenario_AuditTextHelp_RemainsOnStandardOutput()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "text", "--help"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(output.ToString()).Contains("Usage:");
        await Assert.That(error.ToString()).IsEmpty();
        await Assert.That(ansiConsole.Output).IsEmpty();
    }

    [Test]
    public async Task Scenario_MaliciousFormatValue_CannotInjectTerminalControls()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();
        const string malicious = "yaml\u001b]0;forged\u0007\nforged";

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", malicious],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(error.ToString()).DoesNotContain("\u001b");
        await Assert.That(error.ToString()).DoesNotContain("\u0007");
        await Assert.That(error.ToString()).DoesNotContain("\nforged");
        await Assert.That(error.ToString()).Contains("\\u001b");
        await Assert.That(error.ToString()).Contains("\\u000a");
    }

    [Test]
    public async Task Scenario_MaliciousParserToken_CannotInjectTerminalControls()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();
        const string maliciousOption = "--unknown\u001b[2J\nforged";

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "json", maliciousOption],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(error.ToString()).DoesNotContain("\u001b");
        await Assert.That(error.ToString()).DoesNotContain("\nforged");
        await Assert.That(error.ToString()).Contains("\\u001b");
        await Assert.That(error.ToString()).Contains("\\u000a");
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task Scenario_OutdatedJsonOffline_ReportsUncheckedRemoteState()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);
        Directory.CreateDirectory(Path.Combine(workspace.Path, "source"));
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["outdated", "--offline", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        using var document = JsonDocument.Parse(output.ToString());
        var result = document.RootElement.GetProperty("result");
        await Assert.That(result.GetProperty("updates").GetArrayLength()).IsZero();
        await Assert.That(result.GetProperty("remoteRefsChecked").GetBoolean()).IsFalse();
        await Assert.That(error.ToString()).Contains("Remote refs were not checked");
    }

    [Test]
    public async Task Scenario_ValidateJsonValidPack_WritesTrue()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await AddLocalPackAsync(workspace, createSourceFile: true);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["validate", "example", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        await Assert.That(error.ToString()).IsEmpty();
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("result").GetProperty("valid").GetBoolean())
            .IsTrue();
    }

    [Test]
    public async Task Scenario_ValidateJsonInvalidPack_WritesFalseAndIssuesToError()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await AddLocalPackAsync(workspace, createSourceFile: false);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["validate", "example", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        await Assert.That(error.ToString()).Contains("source file");
        await Assert.That(error.ToString()).Contains("unavailable");
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("result").GetProperty("valid").GetBoolean())
            .IsFalse();
    }

    [Test]
    public async Task Scenario_ValidateJsonUnavailablePack_WritesNullResult()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["validate", "missing", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        await Assert.That(error.ToString()).Contains("unavailable");
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task Scenario_JsonParseFailure_RoutesDiagnosticsToErrorAndKeepsStdoutJson()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["audit", "--format", "json", "--log-level", "debug", "--unknown-option"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(ansiConsole.Output).IsEmpty();
        await Assert.That(error.ToString()).Contains("Running CLI command");
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo("audit");
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task Scenario_JsonModeWithInvalidLogLevel_WritesOneFailureEnvelope()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["outdated", "--format", "json", "--log-level", "invalid"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(error.ToString()).Contains("Log level");
        await Assert.That(ansiConsole.Output).IsEmpty();
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo("outdated");
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task Scenario_DiscoverJson_WritesAvailablePacksToOutput()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await AddLocalPackAsync(workspace, createSourceFile: true);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["discover", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo("discover");
        var packs = document.RootElement.GetProperty("result").GetProperty("packs");
        await Assert.That(packs.GetArrayLength()).IsEqualTo(1);
        var pack = packs[0];
        await Assert.That(pack.GetProperty("id").GetString()).IsEqualTo("example");
        await Assert.That(pack.GetProperty("version").GetString()).IsEqualTo("1.0.0");
        await Assert.That(pack.GetProperty("sourceName").GetString()).IsEqualTo("local");
        await Assert.That(pack.GetProperty("composite").GetBoolean()).IsFalse();
        await Assert.That(pack.GetProperty("description").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(output.ToString()).DoesNotContain("Next step");
    }

    [Test]
    public async Task Scenario_DiscoverJsonWithInvalidManifest_WarnsOnErrorAndReturnsValidPack()
    {
        using var workspace = new TestWorkspace();
        await AddLocalPackAsync(workspace, createSourceFile: true);
        var invalid = Path.Combine(workspace.Path, "source", "token=secretvalue");
        Directory.CreateDirectory(invalid);
        await File.WriteAllTextAsync(
            Path.Combine(invalid, "pack.yml"),
            "id: secret-value\nmanagedFiles:\n  - strategy: merge:lines\n"
        );
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["discover", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        using var document = JsonDocument.Parse(output.ToString());
        var packs = document.RootElement.GetProperty("result").GetProperty("packs");
        await Assert.That(packs.GetArrayLength()).IsEqualTo(1);
        await Assert.That(packs[0].GetProperty("id").GetString()).IsEqualTo("example");
        await Assert.That(error.ToString()).Contains("identifier");
        await Assert.That(error.ToString()).Contains("malformed or contains an invalid field type");
        await Assert.That(error.ToString()).DoesNotContain("secret-value");
        await Assert.That(error.ToString()).DoesNotContain("secretvalue");
        await Assert.That(error.ToString()).DoesNotContain(workspace.Path);
    }

    [Test]
    public async Task Scenario_DiscoverJsonWithValidationIssues_ReportsSafeCategories()
    {
        using var workspace = new TestWorkspace();
        await AddLocalPackAsync(workspace, createSourceFile: true);
        var invalid = Path.Combine(workspace.Path, "source", "invalid");
        Directory.CreateDirectory(invalid);
        await File.WriteAllTextAsync(
            Path.Combine(invalid, "pack.yml"),
            """
            id: secret-id
            version: 1.0.0
            managedFiles:
              - source: secret-file
                target: target
                strategy:
                  type: secret-strategy
                  method: secret-method
            """
        );
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["discover", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("result").GetProperty("packs").GetArrayLength())
            .IsEqualTo(1);
        var warning = error.ToString().ReplaceLineEndings("");
        await Assert.That(warning).Contains("fields are missing.");
        await Assert.That(warning).Contains("strategy is unsupported.");
        await Assert.That(warning).Contains("Referenced pack");
        await Assert.That(error.ToString()).DoesNotContain("secret-");
        await Assert.That(error.ToString()).DoesNotContain(workspace.Path);
    }

    [Test]
    public async Task Scenario_DiscoverJsonWithFailingGitSource_KeepsGuidanceOnStandardError()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(
            ansiConsole: ansiConsole,
            gitProcessRunner: new StubGitProcessRunner(lsRemoteOutput: string.Empty)
        );
        await workspace.Application.RunAsync(["init"], workspace.Path);
        var state = (await workspace.StateStore.LoadAsync(workspace.Path)).RequireValue();
        state.Configuration.Sources.Add(
            new ProjectConfiguration.GitSource
            {
                Name = "packs",
                Url = "https://example.test/secret.git",
                Ref = "main",
            }
        );
        await Assert
            .That((await workspace.StateStore.SaveAsync(workspace.Path, state)).IsSuccess)
            .IsTrue();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["discover", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsEqualTo(1);
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
        await Assert
            .That(error.ToString())
            .Contains("Source packs: Resolve Git ref did not complete.");
        await Assert.That(error.ToString()).DoesNotContain("example.test");
    }

    [Test]
    public async Task Scenario_DiscoverJsonWithoutWorkspace_WritesNullResult()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["discover", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(ansiConsole.Output).IsEmpty();
        await Assert.That(error.ToString()).Contains("No LunaPack workspace found.");
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo("discover");
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
    }

    [Test]
    public async Task Scenario_SearchJson_WritesMatchingPacksAndLinks()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await AddLocalPackAsync(workspace, createSourceFile: true);
        var existingOutput = ansiConsole.Output;
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["search", " exam ", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        await Assert.That(ansiConsole.Output).IsEqualTo(existingOutput);
        using var document = JsonDocument.Parse(output.ToString());
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo("search");
        var result = document.RootElement.GetProperty("result");
        await Assert.That(result.GetProperty("term").GetString()).IsEqualTo("exam");
        await Assert.That(result.GetProperty("packs").GetArrayLength()).IsEqualTo(1);
        await Assert
            .That(result.GetProperty("packs")[0].GetProperty("id").GetString())
            .IsEqualTo("example");
        await Assert.That(result.GetProperty("links").GetArrayLength()).IsZero();
    }

    [Test]
    public async Task Scenario_SearchJsonWithoutMatches_WritesEmptyResult()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        await AddLocalPackAsync(workspace, createSourceFile: true);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["search", "missing", "--format", "json"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsZero();
        using var document = JsonDocument.Parse(output.ToString());
        var result = document.RootElement.GetProperty("result");
        await Assert.That(result.GetProperty("packs").GetArrayLength()).IsZero();
        await Assert.That(result.GetProperty("links").GetArrayLength()).IsZero();
    }

    [Test]
    public async Task Scenario_SearchJsonWithUnsupportedFormat_FailsWithoutJson()
    {
        var ansiConsole = new SpectreTestConsole();
        using var workspace = new TestWorkspace(ansiConsole: ansiConsole);
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = await workspace.Application.RunAsync(
            ["search", "example", "--format", "yaml"],
            workspace.Path,
            output,
            error
        );

        await Assert.That(exitCode).IsNotZero();
        await Assert.That(error.ToString()).Contains("Unsupported output format 'yaml'");
    }

    private static async Task AddLocalPackAsync(TestWorkspace workspace, bool createSourceFile)
    {
        var packDirectory = Path.Combine(workspace.Path, "source", "example");
        var templatesDirectory = Path.Combine(packDirectory, "templates");
        Directory.CreateDirectory(templatesDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(packDirectory, "pack.yml"),
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: Lunaris Digital Solutions <info@lunaris.digital>\nmanagedFiles:\n  - source: templates/content.txt\n    target: content.txt\n"
        );
        if (createSourceFile)
        {
            await File.WriteAllTextAsync(
                Path.Combine(templatesDirectory, "content.txt"),
                "content"
            );
        }

        await workspace.Application.RunAsync(["init"], workspace.Path);
        await workspace.Application.RunAsync(
            ["sources", "add", "local", "local", "source"],
            workspace.Path
        );
    }
}
