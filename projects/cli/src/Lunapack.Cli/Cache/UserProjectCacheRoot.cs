using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Lunapack.Cli.Application.Paths;

namespace Lunapack.Cli.Cache;

internal sealed class UserProjectCacheRoot
{
    private readonly IFileSystem _fileSystem;
    private readonly string _settingsDirectory;

    public UserProjectCacheRoot(IFileSystem fileSystem, string settingsDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);
        _fileSystem = fileSystem;
        _settingsDirectory = fileSystem.Path.GetFullPath(settingsDirectory);
    }

    public string SettingsDirectory => _settingsDirectory;

    public string Resolve(string projectDirectory, string cacheKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKind);

        var projectKey = _fileSystem.Path.GetFullPath(projectDirectory);
        if (_fileSystem.Directory.Exists(projectDirectory))
        {
            if (OperatingSystem.IsWindows())
            {
                var canonical = CanonicalProjectPath.Resolve(_fileSystem, projectDirectory);
                if (canonical.Value is not { } canonicalProjectDirectory)
                {
                    throw new IOException(
                        canonical.Error ?? "Unable to identify the project cache namespace."
                    );
                }

                projectKey = canonicalProjectDirectory;
            }
            else
            {
                projectKey = ResolveUnixLinks(projectDirectory);
            }
        }

        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            projectKey = projectKey.ToUpperInvariant();
        }

        var projectHash = Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(projectKey)))
            .ToLowerInvariant();
        return _fileSystem.Path.Combine(_settingsDirectory, "cache", cacheKind, projectHash);
    }

    private string ResolveUnixLinks(string projectDirectory)
    {
        var fullPath = _fileSystem.Path.GetFullPath(projectDirectory);
        if (_fileSystem is not FileSystem)
        {
            return fullPath;
        }

        var root =
            _fileSystem.Path.GetPathRoot(fullPath)
            ?? throw new IOException("Project directory has no filesystem root.");
        var current = root;
        var relative = _fileSystem.Path.GetRelativePath(root, fullPath);
        foreach (
            var segment in relative.Split(
                _fileSystem.Path.DirectorySeparatorChar,
                StringSplitOptions.RemoveEmptyEntries
            )
        )
        {
            current = _fileSystem.Path.Combine(current, segment);
            if (
                !_fileSystem.Directory.Exists(current)
                || !_fileSystem.File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)
            )
            {
                continue;
            }

            var target =
                Directory.ResolveLinkTarget(current, returnFinalTarget: true)
                ?? throw new IOException($"Unable to resolve project directory link '{current}'.");
            current = target.FullName;
        }

        return _fileSystem.Path.GetFullPath(current);
    }
}
