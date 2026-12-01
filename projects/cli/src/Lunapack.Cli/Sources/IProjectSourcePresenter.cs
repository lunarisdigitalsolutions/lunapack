using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourcePresenter : IProjectSourceCapability
{
    string Format(ProjectConfiguration.Source source);

    string FormatDetails(ProjectConfiguration.Source source);

    string FormatIdentity(ConfiguredSourceIdentity identity, Func<string?, string> escape);
}
