using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitSourceCacheSession : IDisposable
{
    private readonly CacheEntryLease _currentLease;
    private readonly CacheEntryLease? _legacyLease;
    private bool _disposed;

    private GitSourceCacheSession(CacheEntryLease currentLease, CacheEntryLease? legacyLease)
    {
        _currentLease = currentLease;
        _legacyLease = legacyLease;
    }

    public static ManifestOperationResult<GitSourceCacheSession> Open(
        IFileSystem fileSystem,
        GitSourceCache cache,
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        ResourceLimits? resourceLimits = null,
        bool migrateLegacy = true,
        CancellationToken cancellationToken = default
    )
    {
        var prepared = cache.PrepareCache(projectDirectory);
        if (!prepared.IsSuccess)
        {
            return ManifestOperationResult<GitSourceCacheSession>.Failure(
                prepared.Error ?? "Unable to prepare the user Git source cache."
            );
        }

        CacheEntryLease? currentLease = null;
        CacheEntryLease? legacyLease = null;
        try
        {
            currentLease = CacheEntryLease.Acquire(
                fileSystem,
                new(
                    CacheLocationKind.ProjectGitMetadata,
                    cache.GetCacheDirectory(projectDirectory),
                    cache.GetCacheCollectionDirectory(),
                    cache.SettingsDirectory
                ),
                cache.GetCachePath(projectDirectory, source),
                cancellationToken
            );
            if (!migrateLegacy)
            {
                return ManifestOperationResult<GitSourceCacheSession>.Success(
                    new(currentLease, legacyLease: null)
                );
            }

            var legacyPath = cache.GetLegacyCachePath(projectDirectory, source);
            if (fileSystem.File.Exists(legacyPath))
            {
                legacyLease = CacheEntryLease.Acquire(
                    fileSystem,
                    new(
                        CacheLocationKind.LegacyProjectGitMetadata,
                        cache.GetLegacyCacheDirectory(projectDirectory),
                        cache.GetCacheCollectionDirectory(),
                        cache.SettingsDirectory,
                        RejectRootAliases: true
                    ),
                    legacyPath,
                    cancellationToken
                );
            }

            var migrated = cache.MigrateLegacy(projectDirectory, source, resourceLimits);
            if (!migrated.IsSuccess)
            {
                currentLease.Dispose();
                legacyLease?.Dispose();
                return ManifestOperationResult<GitSourceCacheSession>.Failure(
                    migrated.Error ?? "Unable to migrate the legacy Git source cache."
                );
            }

            return ManifestOperationResult<GitSourceCacheSession>.Success(
                new(currentLease, legacyLease)
            );
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            currentLease?.Dispose();
            legacyLease?.Dispose();
            return ManifestOperationResult<GitSourceCacheSession>.Failure(
                $"Unable to prepare the Git source cache session: {exception.Message}"
            );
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
            _currentLease.Dispose();
        }
        finally
        {
            _legacyLease?.Dispose();
        }
    }
}
