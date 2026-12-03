using System.Collections.Frozen;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourceKindMap
{
    private static readonly (ProjectSourceKind Kind, string Type)[] _mappings =
    [
        (ProjectSourceKind.Local, ProjectConfigurationSourceTypes.Local),
        (ProjectSourceKind.Git, ProjectConfigurationSourceTypes.Git),
        (ProjectSourceKind.Oci, ProjectConfigurationSourceTypes.Oci),
    ];

    private static readonly FrozenDictionary<string, ProjectSourceKind> _byType =
        _mappings.ToFrozenDictionary(
            mapping => mapping.Type,
            mapping => mapping.Kind,
            StringComparer.Ordinal
        );

    private static readonly FrozenDictionary<ProjectSourceKind, string> _byKind =
        _mappings.ToFrozenDictionary(mapping => mapping.Kind, mapping => mapping.Type);

    public static IReadOnlyList<ProjectSourceKind> SupportedKinds { get; } =
    [.. _mappings.Select(mapping => mapping.Kind)];

    public static string GetType(ProjectSourceKind kind) =>
        _byKind.TryGetValue(kind, out var type)
            ? type
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, null);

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
