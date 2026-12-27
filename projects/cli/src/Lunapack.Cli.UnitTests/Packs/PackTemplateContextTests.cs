using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs;
using Scriban;
using Scriban.Runtime;

namespace Lunapack.Cli.UnitTests.Packs;

public sealed class PackTemplateContextTests
{
    // Scriban on its own finds everything by reflection, which works in the managed test run.
    // These comparisons fail when a .NET or Scriban update adds something that the explicit lists
    // in PackTemplateContext do not contain.
    [Test]
    [Arguments("v = date.parse '2024-02-29 13:14:15.678'")]
    [Arguments("v = timespan.from_seconds 93784.5678")]
    [Arguments("for pair in {name: 'value'}; v = pair; end")]
    public async Task Members_WhenValueIsReachableFromTemplate_MatchReflection(string assignment)
    {
        var template = $$$"""
            {{{{{assignment}}}}}
            {{ object.keys v | array.join ',' }}
            {{ object.values v | array.join ',' }}
            {{ v }}
            {{ [v] }}
            """;

        var rendered = Render(template);

        await Assert
            .That(rendered)
            .IsEqualTo(
                await Template
                    .Parse(template)
                    .RenderAsync(new TemplateContext(StringComparer.Ordinal))
            );
        await Assert.That(rendered.Split('\n')[1]).IsNotEmpty();
    }

    [Test]
    public async Task Builtins_WhenListed_MatchScribanDefaults()
    {
        var actual = new PackTemplateContext().BuiltinObject;
        var expected = TemplateContext.GetDefaultBuiltinObject();

        await Assert.That(ListNames(actual)).IsEquivalentTo(ListNames(expected));
    }

    [Test]
    [Arguments("date.parse '2024-02-29' | date.to_string '%F'", "2024-02-29")]
    [Arguments("date.parse '29--02--2024' '%d--%m--%Y' | date.to_string '%F'", "2024-02-29")]
    [Arguments("(date.parse '01/02/2024' culture: 'en-GB').month", "2")]
    [Arguments("date.parse ''", "")]
    [Arguments("'template' | string.slice 4", "late")]
    [Arguments("'template' | string.slice 4 length: 2", "la")]
    [Arguments("'template' | string.index_of 'late'", "4")]
    [Arguments("'template' | string.index_of 'T' 0 8 'OrdinalIgnoreCase'", "0")]
    [Arguments("{a: null} | object.has_key 'a'", "true")]
    [Arguments("{a: null} | object.has_value 'a'", "false")]
    [Arguments("timespan.zero.ticks", "0")]
    public async Task Function_WhenRegisteredExplicitly_KeepsOptionalAndNamedArguments(
        string expression,
        string expected
    ) => await Assert.That(Render($$$"""{{{{{expression}}}}}""")).IsEqualTo(expected);

    [Test]
    public async Task Member_WhenUnknown_RendersEmpty() =>
        await Assert.That(Render("[{{ date.now.unknown }}]")).IsEqualTo("[]");

    [Test]
    public async Task Member_WhenAssigned_Fails()
    {
        var result = RenderText("{{ now = date.now; now.year = 1 }}");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error.RequireNotNull()).Contains("readonly member: now.year");
    }

    private static string Render(string template)
    {
        var result = RenderText(template);
        return result.Value ?? throw new InvalidOperationException(result.Error);
    }

    private static ManifestOperationResult<string> RenderText(string template) =>
        PackTemplateRenderer.RenderText(
            template,
            "template",
            new ResolvedPackParameters(
                new Dictionary<string, PackParameterDefinition>(StringComparer.Ordinal),
                new Dictionary<string, ResolvedPackParameterValue>(StringComparer.Ordinal)
            )
        );

    private static IEnumerable<string> ListNames(ScriptObject builtins) =>
        builtins.SelectMany(builtin =>
            builtin.Value is ScriptObject child
                ? child.Keys.Select(name => $"{builtin.Key}.{name}")
                : [builtin.Key]
        );
}
