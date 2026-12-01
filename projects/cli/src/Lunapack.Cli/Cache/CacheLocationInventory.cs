namespace Lunapack.Cli.Cache;

internal sealed record CacheLocationInventory(
    CacheLocation Location,
    bool Exists,
    IReadOnlyList<CacheEntry> Entries,
    long SizeBytes,
    int UnmanagedCount,
    IReadOnlyList<string> Errors
);
