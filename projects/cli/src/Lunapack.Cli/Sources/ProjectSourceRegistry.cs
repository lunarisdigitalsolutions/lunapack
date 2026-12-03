using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal sealed class ProjectSourceRegistry<TCapability>
    where TCapability : class, IProjectSourceCapability
{
    private readonly FrozenDictionary<ProjectSourceKind, TCapability> _capabilities;

    public ProjectSourceRegistry(IEnumerable<TCapability> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        var registrations = new Dictionary<ProjectSourceKind, TCapability>();
        foreach (var capability in capabilities)
        {
            if (capability is null)
            {
                throw new ArgumentException(
                    "Source capability registrations cannot be null.",
                    nameof(capabilities)
                );
            }

            if (!registrations.TryAdd(capability.Kind, capability))
            {
                throw new InvalidOperationException(
                    $"A source capability is already registered for '{capability.Kind}'."
                );
            }
        }

        _capabilities = registrations.ToFrozenDictionary();
    }

    public TCapability Get(ProjectConfiguration.Source source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Get(source.Kind);
    }

    public TCapability Get(ProjectSourceKind kind) =>
        TryGet(kind, out var capability)
            ? capability
            : throw new InvalidOperationException(
                $"No source capability is registered for '{kind}'."
            );

    public IReadOnlyList<TCapability> GetRequired(IEnumerable<ProjectSourceKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);

        return [.. kinds.Select(Get)];
    }

    public bool TryGet(ProjectSourceKind kind, [NotNullWhen(true)] out TCapability? capability) =>
        _capabilities.TryGetValue(kind, out capability);
}
