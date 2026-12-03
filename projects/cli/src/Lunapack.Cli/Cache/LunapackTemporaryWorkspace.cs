using System.IO.Abstractions;
using Lunapack.Cli.Trust;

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
        try
        {
            if (location.CoordinationSecurityRoot is not { } securityRoot)
            {
                throw new IOException("The temporary cache location has no private security root.");
            }

            var error = UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
                fileSystem,
                securityRoot,
                path
            );
            if (error is not null)
            {
                throw new IOException(error);
            }

            return new(path, lease, cleanup);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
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
