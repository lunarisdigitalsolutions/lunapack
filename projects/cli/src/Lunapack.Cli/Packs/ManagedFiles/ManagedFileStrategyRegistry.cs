using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles;

internal sealed class ManagedFileStrategyRegistry
{
    private readonly FrozenDictionary<(string Type, string Method), IManagedFileStrategy> _byKey;

    public ManagedFileStrategyRegistry(IEnumerable<IManagedFileStrategy> strategies)
    {
        var registrations = new Dictionary<(string, string), IManagedFileStrategy>();
        foreach (var strategy in strategies)
        {
            var key = (strategy.Type, strategy.Method);
            if (!registrations.TryAdd(key, strategy))
            {
                throw new InvalidOperationException(
                    $"A managed-file strategy is already registered for '{strategy.Type}/{strategy.Method}'."
                );
            }
        }

        _byKey = registrations.ToFrozenDictionary();
    }

    public IManagedFileStrategy Get(PackManifest.PackManagedFileStrategy strategy) =>
        Get(strategy.Type, strategy.Method);

    public IManagedFileStrategy Get(ProjectLockFile.ManagedFileStrategy strategy) =>
        Get(strategy.Type, strategy.Method);

    public IManagedFileStrategy Get(string type, string method) =>
        TryGet(type, method, out var strategy)
            ? strategy
            : throw new InvalidOperationException(
                $"No managed-file strategy is registered for '{type}/{method}'."
            );

    public bool TryGet(
        string type,
        string method,
        [NotNullWhen(true)] out IManagedFileStrategy? strategy
    ) => _byKey.TryGetValue((type, method), out strategy);
}
