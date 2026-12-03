using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Local;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourceIdentityProviders
{
    public static ProjectSourceRegistry<IProjectSourceIdentityProvider> Default { get; } =
        new([
            new LocalProjectSourceIdentityProvider(),
            new GitProjectSourceIdentityProvider(),
            new OciProjectSourceIdentityProvider(),
        ]);
}
