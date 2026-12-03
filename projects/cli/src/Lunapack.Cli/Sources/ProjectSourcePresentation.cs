using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Local;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourcePresentation
{
    private static readonly ProjectSourceRegistry<IProjectSourcePresenter> _providers = new([
        new LocalProjectSourcePresenter(),
        new GitProjectSourcePresenter(),
        new OciProjectSourcePresenter(),
    ]);

    public static string FormatIdentity(
        ConfiguredSourceIdentity identity,
        Func<string?, string> escape
    )
    {
        return ProjectSourceKindMap.TryParse(identity.Type, out var kind)
            ? _providers.Get(kind).FormatIdentity(identity, escape)
            : throw new ArgumentOutOfRangeException(nameof(identity));
    }

    public static string FormatSource(ProjectConfiguration.Source source) =>
        _providers.Get(source).Format(source);

    public static string FormatSourceDetails(ProjectConfiguration.Source source) =>
        _providers.Get(source).FormatDetails(source);

    public static string GetSourceType(ProjectConfiguration.Source source) =>
        source.Kind switch
        {
            ProjectSourceKind.Local => ProjectConfigurationSourceTypes.Local,
            ProjectSourceKind.Git => ProjectConfigurationSourceTypes.Git,
            ProjectSourceKind.Oci => ProjectConfigurationSourceTypes.Oci,
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
}
