using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal interface IProjectSourceCapability
{
    ProjectSourceKind Kind { get; }
}
