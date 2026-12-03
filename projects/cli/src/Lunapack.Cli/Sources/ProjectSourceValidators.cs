using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Local;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourceValidators
{
    public static ProjectSourceRegistry<IProjectSourceValidator> Default { get; } =
        new([
            new LocalProjectSourceValidator(),
            new GitProjectSourceValidator(),
            new OciProjectSourceValidator(),
        ]);
}
