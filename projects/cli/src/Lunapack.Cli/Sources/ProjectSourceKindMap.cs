using System.Collections.Frozen;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourceKindMap
{
    private static readonly FrozenDictionary<string, ProjectSourceKind> _byType = new Dictionary<
        string,
        ProjectSourceKind
    >(StringComparer.Ordinal)
    {
        [ProjectConfigurationSourceTypes.Local] = ProjectSourceKind.Local,
        [ProjectConfigurationSourceTypes.Git] = ProjectSourceKind.Git,
        [ProjectConfigurationSourceTypes.Oci] = ProjectSourceKind.Oci,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static string GetType(ProjectSourceKind kind) =>
        kind switch
        {
            ProjectSourceKind.Local => ProjectConfigurationSourceTypes.Local,
            ProjectSourceKind.Git => ProjectConfigurationSourceTypes.Git,
            ProjectSourceKind.Oci => ProjectConfigurationSourceTypes.Oci,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    public static bool TryParse(string? type, out ProjectSourceKind kind)
    {
        if (type is not null && _byType.TryGetValue(type, out kind))
        {
            return true;
        }

        kind = ProjectSourceKind.Unknown;
        return false;
    }
}
