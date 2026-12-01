using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal sealed class LunapackTemporaryWorkspace : IDisposable
{
    private readonly Action<string> _cleanup;
    private readonly CacheEntryLease _lease;
    private bool _disposed;

    private LunapackTemporaryWorkspace(string path, CacheEntryLease lease, Action<string> cleanup)
    {
        Path = path;
        _lease = lease;
        _cleanup = cleanup;
    }

    public string Path { get; }

    public static LunapackTemporaryWorkspace Create(
        IFileSystem fileSystem,
        CacheLocationKind kind,
        string path,
        Action<string> cleanup,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(cleanup);
        var location = CacheLocationCatalog.ResolveTemporary(fileSystem, kind);
        var lease = CacheEntryLease.Acquire(fileSystem, location, path, cancellationToken);
        return new(path, lease, cleanup);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _cleanup(Path);
        }
        finally
        {
            _lease.Dispose();
        }
    }
}
