using Lunapack.Cli.Project;
using Spectre.Console;

namespace Lunapack.Cli.Sources;

internal static class SourceOutputFormatter
{
    public static Table CreateListTable(
        IReadOnlyList<ProjectConfiguration.Source> sources,
        IReadOnlySet<string>? ignoredSourceNames = null
    )
    {
        ArgumentNullException.ThrowIfNull(sources);

        var table = new Table().Title("[bold]Sources[/]").Border(TableBorder.Rounded);
        table.AddColumn("[bold]Name[/]");
        table.AddColumn("[bold]Type[/]");
        table.AddColumn("[bold]Details[/]");

        foreach (var source in sources)
        {
            table.AddRow(
                Markup.Escape(source.Name),
                GetSourceType(source),
                FormatDetails(source, ignoredSourceNames?.Contains(source.Name) ?? false)
            );
        }

        return table;
    }

    public static string Format(ProjectConfiguration.Source source) =>
        ProjectSourcePresentation.FormatSource(source);

    private static string FormatDetails(ProjectConfiguration.Source source, bool isIgnored)
    {
        var details = ProjectSourcePresentation.FormatSourceDetails(source);
        return isIgnored ? $"{details}\n[bold]Status:[/] ignored locally" : details;
    }

    private static string GetSourceType(ProjectConfiguration.Source source) =>
        ProjectSourcePresentation.GetSourceType(source);

    internal static string FormatIdentity(ConfiguredSourceIdentity identity) =>
        ProjectSourcePresentation.FormatIdentity(identity, value => value ?? string.Empty);
}
