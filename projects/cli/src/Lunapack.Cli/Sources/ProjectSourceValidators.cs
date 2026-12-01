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
