namespace Lunapack.Cli.Cache;

internal sealed record CacheInventory(
    DateTimeOffset ObservedAtUtc,
    IReadOnlyList<CacheLocationInventory> Locations
);
