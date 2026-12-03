using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Local;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourcePolicyProviders
{
    public static ProjectSourceRegistry<IProjectSourcePolicyProvider> Default { get; } =
        new([
            new LocalProjectSourcePolicyProvider(),
            new GitProjectSourcePolicyProvider(),
            new OciProjectSourcePolicyProvider(),
        ]);
}
