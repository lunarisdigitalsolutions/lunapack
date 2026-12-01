using System.Collections.Frozen;

namespace Lunapack.Cli.Cache;

internal sealed class CacheLocationRegistry
{
    private readonly FrozenDictionary<CacheLocationKind, ICacheLocationDefinition> _byKind;

    public CacheLocationRegistry(IEnumerable<ICacheLocationDefinition> definitions)
    {
        var ordered = definitions.ToArray();
        var byKind = new Dictionary<CacheLocationKind, ICacheLocationDefinition>();
        foreach (var definition in ordered)
        {
            if (!byKind.TryAdd(definition.Kind, definition))
            {
                throw new InvalidOperationException(
                    $"A cache location is already registered for '{definition.Kind}'."
                );
            }
        }

        Definitions = ordered;
        _byKind = byKind.ToFrozenDictionary();
    }

    public IReadOnlyList<ICacheLocationDefinition> Definitions { get; }

    public ICacheLocationDefinition Get(CacheLocationKind kind) =>
        _byKind.TryGetValue(kind, out var definition)
            ? definition
            : throw new InvalidOperationException($"No cache location is registered for '{kind}'.");
}
