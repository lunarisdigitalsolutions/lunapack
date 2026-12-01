namespace Lunapack.Cli.Cache;

internal enum CacheEntryLeaseStatus
{
    Acquired,
    Inactive,
    Active,
    Failed,
}
