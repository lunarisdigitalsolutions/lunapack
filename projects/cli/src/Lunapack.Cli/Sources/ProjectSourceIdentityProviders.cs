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
