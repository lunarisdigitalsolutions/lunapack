using System.Globalization;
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

    private static async Task<string> RenderManagedFileAsync(string template)
    {
        using var workspace = new TestWorkspace();
        var pack = Directory.CreateDirectory(Path.Combine(workspace.Path, "source", "example"));
        File.WriteAllText(
            Path.Combine(pack.FullName, "pack.yml"),
            "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: content.txt\n    target: rendered.txt\n    template: true\n"
        );
        File.WriteAllText(Path.Combine(pack.FullName, "content.txt"), template);
        await RunAsync(workspace.Path, "init");
        await RunAsync(workspace.Path, "sources", "add", "local", "local", "source");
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
