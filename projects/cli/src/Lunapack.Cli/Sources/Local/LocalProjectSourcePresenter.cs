using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Spectre.Console;

namespace Lunapack.Cli.Sources.Local;

internal sealed class LocalProjectSourcePresenter : IProjectSourcePresenter
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

    public string Format(ProjectConfiguration.Source source)
    {
        var local = RequireLocal(source);
        return $"{local.Name} - local - path: {local.Path} - identity: {FormatIdentity(ConfiguredSourceIdentity.Create(local), Identity)}";
    }

    public string FormatDetails(ProjectConfiguration.Source source)
    {
        var local = RequireLocal(source);
        return $"[bold]Path:[/] {Markup.Escape(local.Path)}\n[bold]Identity:[/] {Markup.Escape(FormatIdentity(ConfiguredSourceIdentity.Create(local), Identity))}";
    }

    public string FormatIdentity(ConfiguredSourceIdentity identity, Func<string?, string> escape) =>
        $"local(path={escape(identity.Path)})";

    private static ProjectConfiguration.LocalSource RequireLocal(
        ProjectConfiguration.Source source
    ) =>
        source as ProjectConfiguration.LocalSource
        ?? throw new ArgumentException("A local source is required.", nameof(source));

    private static string Identity(string? value) => value ?? string.Empty;
}
