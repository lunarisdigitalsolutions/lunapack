using System.Globalization;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Spectre.Console;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitProjectSourcePresenter : IProjectSourcePresenter
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public string Format(ProjectConfiguration.Source source)
    {
        var git = RequireGit(source);
        var properties = new List<string> { $"url: {git.Url}" };
        if (git.Ref is not null)
        {
            properties.Add($"ref: {git.Ref}");
        }

        if (git.Path is not null)
        {
            properties.Add($"path: {git.Path}");
        }

        if (git.TimeoutSeconds is { } timeoutSeconds)
        {
            properties.Add($"timeoutSeconds: {timeoutSeconds}");
        }

        properties.Add(
            $"identity: {FormatIdentity(ConfiguredSourceIdentity.Create(git), Identity)}"
        );
        return $"{git.Name} - git - {string.Join(" - ", properties)}";
    }

    public string FormatDetails(ProjectConfiguration.Source source)
    {
        var git = RequireGit(source);
        var details = new List<string> { $"[bold]URL:[/] {Markup.Escape(git.Url)}" };
        if (git.Ref is not null)
        {
            details.Add($"[bold]Ref:[/] {Markup.Escape(git.Ref)}");
        }

        if (git.Path is not null)
        {
            details.Add($"[bold]Path:[/] {Markup.Escape(git.Path)}");
        }

        if (git.TimeoutSeconds is { } timeoutSeconds)
        {
            details.Add(
                $"[bold]Timeout:[/] {timeoutSeconds.ToString(CultureInfo.InvariantCulture)}s"
            );
        }

        details.Add(
            $"[bold]Identity:[/] {Markup.Escape(FormatIdentity(ConfiguredSourceIdentity.Create(git), Identity))}"
        );
        return string.Join('\n', details);
    }

    public string FormatIdentity(ConfiguredSourceIdentity identity, Func<string?, string> escape) =>
        $"git(url={escape(identity.Url)}, ref={escape(identity.Ref ?? "<default>")}, path={escape(identity.Path ?? "<root>")})";

    private static ProjectConfiguration.GitSource RequireGit(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.GitSource
        ?? throw new ArgumentException("A Git source is required.", nameof(source));

    private static string Identity(string? value) => value ?? string.Empty;
}
