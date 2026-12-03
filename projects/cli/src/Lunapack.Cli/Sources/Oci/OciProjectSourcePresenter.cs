using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Spectre.Console;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciProjectSourcePresenter : IProjectSourcePresenter
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public string Format(ProjectConfiguration.Source source)
    {
        var oci = RequireOci(source);
        var properties = new List<string> { $"url: {oci.Url}" };
        if (oci.Path is not null)
        {
            properties.Add($"path: {oci.Path}");
        }

        properties.Add(
            $"identity: {FormatIdentity(ConfiguredSourceIdentity.Create(oci), Identity)}"
        );
        return $"{oci.Name} - oci - {string.Join(" - ", properties)}";
    }

    public string FormatDetails(ProjectConfiguration.Source source)
    {
        var oci = RequireOci(source);
        var details = new List<string> { $"[bold]URL:[/] {Markup.Escape(oci.Url)}" };
        if (oci.Path is not null)
        {
            details.Add($"[bold]Path:[/] {Markup.Escape(oci.Path)}");
        }

        details.Add(
            $"[bold]Identity:[/] {Markup.Escape(FormatIdentity(ConfiguredSourceIdentity.Create(oci), Identity))}"
        );
        return string.Join('\n', details);
    }

    public string FormatIdentity(ConfiguredSourceIdentity identity, Func<string?, string> escape) =>
        $"oci(url={escape(identity.Url)}, path={escape(identity.Path ?? "<root>")})";

    private static ProjectConfiguration.OciSource RequireOci(ProjectConfiguration.Source source) =>
        source as ProjectConfiguration.OciSource
        ?? throw new ArgumentException("An OCI source is required.", nameof(source));

    private static string Identity(string? value) => value ?? string.Empty;
}
