using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Local;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourceSerializationProviders
{
    private static readonly LocalProjectSourceCodec _local = new();
    private static readonly GitProjectSourceCodec _git = new();
    private static readonly OciProjectSourceCodec _oci = new();

    public static ProjectSourceRegistry<IProjectSourceJsonCodec> Json { get; } =
        new([_local, _git, _oci]);

    public static ProjectSourceRegistry<IProjectSourceYamlCodec> Yaml { get; } =
        new([_local, _git, _oci]);
}
