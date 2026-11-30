namespace Lunapack.Cli.Cache;

internal sealed record CacheEntryLeaseAttempt(
    CacheEntryLeaseStatus Status,
    CacheEntryLease? Lease = null,
    string? Error = null
) : IDisposable
{
    public void Dispose() => Lease?.Dispose();
}
