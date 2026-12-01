namespace Lunapack.Cli.Cache;

internal sealed record CacheCleanupFailure(CacheEntry Entry, string Error);
