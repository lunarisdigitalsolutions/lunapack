using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Scriban;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

/// <summary>
/// Compares the built-in template surface of the CLI with Scriban in the managed test process.
/// </summary>
/// <remarks>
/// The native build has no metadata for members that Scriban finds by reflection, and nothing
/// warns about it. Only a run against the published binary proves that they work, so CI runs the
/// tests of this category against it on every platform.
/// </remarks>
[Property("FileSystem", "Real")]
[Category("NativeBuild")]
public sealed class TemplateSurfaceProcessTests
{
    private const string Surface = """
        {{ for builtin in [array, date, html, math, object, regex, string, timespan] ~}}
        {{ object.keys builtin | array.sort | array.join ',' }}
        {{ end ~}}
        {{ moment = date.parse '2024-02-29 13:14:15.678' ~}}
        {{ duration = timespan.from_seconds 93784.5678 ~}}
        {{ for value in [moment, duration] ~}}
        {{ value }}
        {{ object.keys value | array.join ',' }}
        {{ object.values value | array.join ',' }}
        {{ end ~}}
        {{ moment.year }}-{{ moment.month }}-{{ moment.day }} {{ moment.time_of_day.hours }}
        {{ (moment - (date.parse '2024-02-27')).total_hours }} {{ timespan.zero.ticks }}
        {{ for pair in {name: 'value', count: 2} ~}}
        {{ pair.key }}={{ pair.value }} {{ pair }}
        {{ end ~}}
        {{ date.parse '29--02--2024' '%d--%m--%Y' | date.add_days 1 | date.to_string '%d %B %Y' 'fr-FR' }}
        {{ 'template' | string.slice 4 length: 2 }} {{ 'template' | string.index_of 'late' }}
        {{ {a: null} | object.has_key 'a' }} {{ {a: null} | object.has_value 'a' }}
        {{ [{n: 2}, {n: 1}] | array.sort 'n' | array.map 'n' | array.join ',' }}
        {{ 'a1b2' | regex.matches `\d` }} {{ 1234.5 | math.format 'N2' 'de-DE' }}
        {{ '<b>' | html.escape }} {{ `{"a": [1, {"b": true}]}` | object.from_json }}
        """;

    [Test]
    public async Task ManagedFile_WhenTemplateUsesBuiltins_RendersSameAsScriban()
    {
        var expected = await Template
            .Parse(Surface)
            .RenderAsync(new TemplateContext(StringComparer.Ordinal));

        var rendered = await RenderManagedFileAsync(Surface);

        await Assert.That(rendered).IsEqualTo(expected);
        await Assert.That(rendered).Contains("2024-2-29 13").And.Contains("name=value");
    }

    [Test]
    public async Task ManagedFile_WhenTemplateUsesCurrentDate_RendersIt()
    {
        var before = DateTime.Now;

        var rendered = await RenderManagedFileAsync("{{ date.now.year }} {{ date.utc_now.ticks }}");

        var values = rendered.Split(' ');
        await Assert
            .That(int.Parse(values[0], CultureInfo.InvariantCulture))
            .IsBetween(before.Year, DateTime.Now.Year);
        await Assert
            .That(long.Parse(values[1], CultureInfo.InvariantCulture))
            .IsBetween(before.ToUniversalTime().Ticks, DateTime.UtcNow.Ticks);
    }

    [Test]
    public async Task ManagedFile_WhenJsonEncodingEnabled_RoundTripsAString()
    {
        const string value = "\"quoted\"\\n\r\n雪🙂\t";
        var rendered = await RenderManagedFileAsync(
            """{"message": {{ json.string `"quoted"\n"""
                + "\r\n雪🙂\t"
                + """` }}, "enabled": true}""",
            "    templateFormat: json\n"
        );

        using var document = JsonDocument.Parse(rendered);
        await Assert.That(document.RootElement.GetProperty("message").GetString()).IsEqualTo(value);
        await Assert.That(document.RootElement.GetProperty("enabled").GetBoolean()).IsTrue();
    }

    [Test]
    [Arguments("install", false)]
    [Arguments("install", true)]
    [Arguments("update", false)]
    [Arguments("update", true)]
    public async Task Lifecycle_WhenRenderedJsonIsInvalid_LeavesProjectUnchanged(
        string command,
        bool dryRun
    )
    {
        const string input = "secret-parameter";
        const string manifest = """
            id: example
            version: {0}
            license: MIT
            author: LunaPack Tests
            parameters:
              token:
                type: string
            managedFiles:
              - source: first.txt
                target: first.txt
              - source: configuration.sbn
                target: configuration.json
                template: true
                templateFormat: json
            """;
        using var workspace = await ProjectTemplates
            .WithLocalSource("local", "source")
            .CreateWorkspaceAsync();
        var pack = Directory.CreateDirectory(Path.Combine(workspace.Path, "source", "example"));
        var manifestPath = Path.Combine(pack.FullName, "pack.yml");
        var sourceTemplate = Path.Combine(pack.FullName, "configuration.sbn");
        var sourceFile = Path.Combine(pack.FullName, "first.txt");
        if (command is "update")
        {
            File.WriteAllText(
                manifestPath,
                string.Format(CultureInfo.InvariantCulture, manifest, "1.0.0")
            );
            File.WriteAllText(sourceTemplate, """{"valid": true}""");
            File.WriteAllText(sourceFile, "original content");
            await RunAsync(workspace.Path, "install", "example");
        }

        File.WriteAllText(
            manifestPath,
            string.Format(CultureInfo.InvariantCulture, manifest, "2.0.0")
        );
        File.WriteAllText(sourceTemplate, """{"invalid": {{ token }}}""");
        File.WriteAllText(sourceFile, "new content");
        string[] projectFiles =
        [
            "first.txt",
            "configuration.json",
            "lunapack.yml",
            "lunapack-lock.yml",
        ];
        var before = projectFiles.Select(ReadProjectFile).ToArray();

        string[] options = dryRun ? ["--dry-run", "--format", "json"] : [];
        var result = await CliProcess.InvokeAsync(
            workspace.Path,
            [command, "example", "--parameter", $"token={input}", .. options]
        );

        var diagnostics = $"{result.StandardOutput}{result.StandardError}";
        await Assert.That(result.ExitCode).IsNotEqualTo(0).Because(diagnostics);
        var unwrappedDiagnostics = NormalizeDiagnostics(diagnostics);
        await Assert
            .That(unwrappedDiagnostics)
            .Contains("configuration.sbn")
            .And.Contains("invalidJSON");
        await Assert.That(diagnostics).DoesNotContain(input);
        await Assert.That(unwrappedDiagnostics).DoesNotContain(input);
        for (var index = 0; index < projectFiles.Length; index++)
        {
            await Assert.That(ReadProjectFile(projectFiles[index])).IsEqualTo(before[index]);
        }

        string? ReadProjectFile(string name)
        {
            var path = Path.Combine(workspace.Path, name);
            return File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : null;
        }
    }

    [Test]
    public async Task NormalizeDiagnostics_WhenAnsiOutputWrapsWithinPath_PreservesDiagnostic()
    {
        var normalized = NormalizeDiagnostics(
            "\u001b[31mconfiguration\n.sbn: invalid \nJSON\u001b[0m"
        );

        await Assert.That(normalized).Contains("configuration.sbn").And.Contains("invalidJSON");
    }

    private static string NormalizeDiagnostics(string diagnostics)
    {
        var plain = Regex.Replace(
            diagnostics,
            "\u001b\\[[0-9;]*m",
            string.Empty,
            RegexOptions.NonBacktracking
        );
        return string.Concat(plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    [Test]
    [Arguments("install")]
    [Arguments("update")]
    public async Task Lifecycle_WhenTemplateFormatIsNull_LeavesProjectUnchanged(string command)
    {
        using var workspace = await ProjectTemplates
            .WithLocalSource("local", "source")
            .CreateWorkspaceAsync();
        var pack = Directory.CreateDirectory(Path.Combine(workspace.Path, "source", "example"));
        var manifestPath = Path.Combine(pack.FullName, "pack.yml");
        const string prefix =
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: Tests\nmanagedFiles:\n- source: content.txt\n  target: rendered.txt\n  template: true\n";
        File.WriteAllText(Path.Combine(pack.FullName, "content.txt"), "original");
        if (command is "update")
        {
            File.WriteAllText(manifestPath, prefix);
            await RunAsync(workspace.Path, "install", "example");
        }

        File.WriteAllText(
            manifestPath,
            prefix.Replace("1.0.0", "2.0.0") + "  templateFormat: null\n"
        );
        File.WriteAllText(Path.Combine(pack.FullName, "content.txt"), "changed");
        string[] names = ["rendered.txt", "lunapack.yml", "lunapack-lock.yml"];
        var before = names.Select(ReadFile).ToArray();

        var result = await CliProcess.InvokeAsync(workspace.Path, [command, "example"]);

        var diagnostics = $"{result.StandardOutput}{result.StandardError}";
        await Assert.That(result.ExitCode).IsNotEqualTo(0).Because(diagnostics);
        await Assert.That(diagnostics).Contains("Ignoring invalid pack manifest");
        for (var index = 0; index < names.Length; index++)
        {
            await Assert.That(ReadFile(names[index])).IsEqualTo(before[index]);
        }

        string? ReadFile(string name)
        {
            var path = Path.Combine(workspace.Path, name);
            return File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : null;
        }
    }

    private static async Task<string> RenderManagedFileAsync(
        string template,
        string manifestOptions = ""
    )
    {
        using var workspace = await ProjectTemplates
            .WithLocalSource("local", "source")
            .CreateWorkspaceAsync();
        var pack = Directory.CreateDirectory(Path.Combine(workspace.Path, "source", "example"));
        File.WriteAllText(
            Path.Combine(pack.FullName, "pack.yml"),
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: content.txt\n    target: rendered.txt\n    template: true\n"
                + manifestOptions
        );
        File.WriteAllText(Path.Combine(pack.FullName, "content.txt"), template);
        await RunAsync(workspace.Path, "install", "example");
        return await File.ReadAllTextAsync(Path.Combine(workspace.Path, "rendered.txt"));
    }

    private static async Task RunAsync(string workspacePath, params string[] arguments)
    {
        var result = await CliProcess.InvokeAsync(workspacePath, arguments);
        await Assert
            .That(result.ExitCode)
            .IsEqualTo(0)
            .Because($"{result.StandardOutput}{result.StandardError}");
    }
}
