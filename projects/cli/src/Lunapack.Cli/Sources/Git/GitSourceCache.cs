using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;
using NuGet.Versioning;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitSourceCache
{
    public const int CacheVersion = 1;

    private static readonly JsonSerializerOptions _serializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly IFileSystem _fileSystem;
    private readonly UserProjectCacheRoot _userCacheRoot;

    public GitSourceCache(IFileSystem fileSystem)
        : this(fileSystem, new UserSettingsStore(fileSystem).SettingsDirectory) { }

    public GitSourceCache(IFileSystem fileSystem, UserSettingsStore userSettingsStore)
        : this(fileSystem, userSettingsStore.SettingsDirectory) { }

    public GitSourceCache(IFileSystem fileSystem, string settingsDirectory)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        _fileSystem = fileSystem;
        _userCacheRoot = new UserProjectCacheRoot(fileSystem, settingsDirectory);
    }

    public ManifestOperationResult<GitSourceCacheEntry?> Load(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        ResourceLimits? resourceLimits = null
    )
    {
        var limits = resourceLimits ?? ResourceLimits.Default;
        var identity = GitSourceCacheIdentity.Create(source);
        var cachePath = GetCachePath(projectDirectory, identity);
        return LoadAtPath(projectDirectory, identity, cachePath, limits);
    }

    public ManifestOperationResult<bool> MigrateLegacy(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        ResourceLimits? resourceLimits = null
    )
    {
        var limits = resourceLimits ?? ResourceLimits.Default;
        var legacyPath = GetLegacyCachePath(projectDirectory, source);
        if (!_fileSystem.File.Exists(legacyPath))
        {
            return ManifestOperationResult<bool>.Success(false);
        }

        var legacyRoot = CachePathGuard.ValidateRoot(
            _fileSystem,
            GetLegacyCacheDirectory(projectDirectory),
            rejectRootAliases: true
        );
        if (!legacyRoot.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                legacyRoot.Error ?? "The legacy Git source cache path is unsafe."
            );
        }

        try
        {
            return MigrateLegacyEntry(projectDirectory, source, legacyPath, limits);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to migrate the legacy Git source cache: {exception.Message}"
            );
        }
    }

    private ManifestOperationResult<bool> MigrateLegacyEntry(
        string projectDirectory,
        ProjectConfiguration.GitSource source,
        string legacyPath,
        ResourceLimits limits
    )
    {
        if (_fileSystem.File.GetAttributes(legacyPath).HasFlag(FileAttributes.ReparsePoint))
        {
            _fileSystem.File.Delete(legacyPath);
            DeleteLegacyDirectoryIfEmpty(projectDirectory);
            return ManifestOperationResult<bool>.Success(true);
        }

        var identity = GitSourceCacheIdentity.Create(source);
        var currentPath = GetCachePath(projectDirectory, identity);
        if (_fileSystem.File.Exists(currentPath))
        {
            var current = LoadAtPath(
                projectDirectory,
                identity,
                currentPath,
                limits,
                propagateReadFailure: true
            );
            if (!current.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(
                    current.Error ?? "Unable to validate the current Git source cache.",
                    current.ErrorKind
                );
            }

            if (current.Value is not null)
            {
                _fileSystem.File.Delete(legacyPath);
                DeleteLegacyDirectoryIfEmpty(projectDirectory);
                return ManifestOperationResult<bool>.Success(true);
            }
        }

        var legacy = LoadAtPath(
            projectDirectory,
            identity,
            legacyPath,
            limits,
            propagateReadFailure: true
        );
        if (!legacy.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                legacy.Error ?? "Unable to read the legacy Git source cache.",
                legacy.ErrorKind
            );
        }

        if (legacy.Value is { } entry)
        {
            var saved = Save(projectDirectory, entry, limits);
            if (!saved.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(
                    saved.Error ?? "Unable to migrate the legacy Git source cache.",
                    saved.ErrorKind
                );
            }
        }

        _fileSystem.File.Delete(legacyPath);
        DeleteLegacyDirectoryIfEmpty(projectDirectory);
        return ManifestOperationResult<bool>.Success(true);
    }

    public ManifestOperationResult<bool> PrepareCache(string projectDirectory)
    {
        try
        {
            var cacheDirectory = GetCacheDirectory(projectDirectory);
            var relative = _fileSystem.Path.GetRelativePath(
                _userCacheRoot.SettingsDirectory,
                cacheDirectory
            );
            var current = _userCacheRoot.SettingsDirectory;
            EnsurePrivateDirectory(current);
            foreach (
                var segment in ProjectPath
                    .Normalize(relative)
                    .Split('/', StringSplitOptions.RemoveEmptyEntries)
            )
            {
                current = _fileSystem.Path.Combine(current, segment);
                EnsurePrivateDirectory(current);
            }

            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to prepare the user Git source cache: {exception.Message}"
            );
        }
    }

    private ManifestOperationResult<GitSourceCacheEntry?> LoadAtPath(
        string projectDirectory,
        GitSourceCacheIdentity identity,
        string cachePath,
        ResourceLimits limits,
        bool propagateReadFailure = false
    )
    {
        if (!_fileSystem.File.Exists(cachePath))
        {
            return ManifestOperationResult<GitSourceCacheEntry?>.Success(null);
        }

        try
        {
            var read = BoundedFileReader.ReadBytes(
                _fileSystem,
                cachePath,
                limits.LockFileBytes,
                "Git source cache"
            );
            if (read.Value is not { } bytes)
            {
                return ManifestOperationResult<GitSourceCacheEntry?>.Failure(
                    read.Error!,
                    read.ErrorKind
                );
            }

            var content = Encoding.UTF8.GetString(bytes);
            var entry = JsonSerializer.Deserialize(
                content,
                LunapackJsonContext.Default.GitSourceCacheEntry
            );
            return entry is null || !IsValidEntry(projectDirectory, identity, entry, limits)
                ? ManifestOperationResult<GitSourceCacheEntry?>.Success(null)
                : ManifestOperationResult<GitSourceCacheEntry?>.Success(entry);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return propagateReadFailure
                ? ManifestOperationResult<GitSourceCacheEntry?>.Failure(
                    $"Unable to read Git source cache '{cachePath}': {exception.Message}"
                )
                : ManifestOperationResult<GitSourceCacheEntry?>.Success(null);
        }
        catch (JsonException)
        {
            return ManifestOperationResult<GitSourceCacheEntry?>.Success(null);
        }
    }

    public ManifestOperationResult<bool> Save(
        string projectDirectory,
        GitSourceCacheEntry entry,
        ResourceLimits? resourceLimits = null
    )
    {
        var limits = resourceLimits ?? ResourceLimits.Default;
        var accountedEntry = AccountEntry(entry);
        if (accountedEntry.Packs.Count > limits.FilesPerGraph)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Git source cache contains at least {accountedEntry.Packs.Count} packs, exceeding its {limits.FilesPerGraph} pack-record limit.",
                ManifestOperationErrorKind.ResourceLimitExceeded
            );
        }

        var manifestBudget = new CatalogManifestBudget(limits);
        foreach (var pack in accountedEntry.Packs)
        {
            if (pack.ManifestByteCount > limits.PackManifestBytes)
            {
                return ManifestOperationResult<bool>.Failure(
                    $"Git source cache manifest '{pack.PackPath}' exceeds its {limits.PackManifestBytes} byte limit (at least {pack.ManifestByteCount} bytes measured).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            var observed = manifestBudget.Observe(pack.ManifestByteCount);
            if (!observed.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(observed.Error!, observed.ErrorKind);
            }
        }

        string? temporaryPath = null;
        try
        {
            var prepared = PrepareCache(projectDirectory);
            if (!prepared.IsSuccess)
            {
                return prepared;
            }

            var cacheDirectory = GetCacheDirectory(projectDirectory);
            var cachePath = GetCachePath(projectDirectory, accountedEntry.Source);
            temporaryPath = $"{cachePath}.{Guid.NewGuid():N}.tmp";
            var content = JsonSerializer.Serialize(
                accountedEntry,
                LunapackJsonContext.Default.GitSourceCacheEntry
            );
            var byteCount = Encoding.UTF8.GetByteCount(content);
            if (byteCount > limits.LockFileBytes)
            {
                return ManifestOperationResult<bool>.Failure(
                    $"Git source cache exceeds its {limits.LockFileBytes} byte limit (at least {byteCount} bytes produced).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            _fileSystem.Directory.CreateDirectory(cacheDirectory);
            _fileSystem.File.WriteAllText(temporaryPath, content);
            _fileSystem.File.Move(temporaryPath, cachePath, overwrite: true);
            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Unable to persist Git source cache: {exception.Message}"
            );
        }
        finally
        {
            if (temporaryPath is not null && _fileSystem.File.Exists(temporaryPath))
            {
                _fileSystem.File.Delete(temporaryPath);
            }
        }
    }

    public static bool AreEquivalent(GitSourceCacheEntry left, GitSourceCacheEntry right)
    {
        var leftNode = JsonNode.Parse(
            JsonSerializer.Serialize(
                AccountEntry(left),
                LunapackJsonContext.Default.GitSourceCacheEntry
            )
        );
        var rightNode = JsonNode.Parse(
            JsonSerializer.Serialize(
                AccountEntry(right),
                LunapackJsonContext.Default.GitSourceCacheEntry
            )
        );
        return JsonNode.DeepEquals(leftNode, rightNode);
    }

    internal string GetCacheDirectory(string projectDirectory) =>
        _userCacheRoot.Resolve(projectDirectory, "git-sources");

    internal string SettingsDirectory => _userCacheRoot.SettingsDirectory;

    internal string GetCacheCollectionDirectory() =>
        _fileSystem.Path.Combine(SettingsDirectory, "cache", "git-sources");

    internal string GetLegacyCachePath(
        string projectDirectory,
        ProjectConfiguration.GitSource source
    ) =>
        _fileSystem.Path.Combine(
            GetLegacyCacheDirectory(projectDirectory),
            $"{GetFileName(GitSourceCacheIdentity.Create(source))}.json"
        );

    internal string GetLegacyCacheDirectory(string projectDirectory) =>
        GetLegacyCacheDirectory(_fileSystem, projectDirectory);

    internal static string GetLegacyCacheDirectory(
        IFileSystem fileSystem,
        string projectDirectory
    ) => fileSystem.Path.Combine(projectDirectory, ".lunapack", "git-sources");

    private bool IsValidEntry(
        string projectDirectory,
        GitSourceCacheIdentity identity,
        GitSourceCacheEntry entry,
        ResourceLimits resourceLimits
    ) =>
        entry.Version == CacheVersion
        && entry.Source is not null
        && entry.Packs is not null
        && entry.Packs.Count <= resourceLimits.FilesPerGraph
        && GitRefResolver.IsCommit(entry.ResolvedCommit)
        && string.Equals(entry.Source.Fingerprint, identity.Fingerprint, StringComparison.Ordinal)
        && ArePacksValid(projectDirectory, entry.Packs, resourceLimits);

    private bool ArePacksValid(
        string projectDirectory,
        IReadOnlyList<GitCachedPack> packs,
        ResourceLimits resourceLimits
    )
    {
        var manifestBudget = new CatalogManifestBudget(resourceLimits);
        foreach (var pack in packs)
        {
            if (!IsValidPack(projectDirectory, pack, resourceLimits))
            {
                return false;
            }

            if (!manifestBudget.Observe(pack.ManifestByteCount).IsSuccess)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsValidPack(
        string projectDirectory,
        GitCachedPack? pack,
        ResourceLimits resourceLimits
    )
    {
        if (
            pack?.Manifest is null
            || string.IsNullOrEmpty(pack.Id)
            || string.IsNullOrEmpty(pack.Version)
            || string.IsNullOrEmpty(pack.Manifest.Id)
            || string.IsNullOrEmpty(pack.Manifest.Version)
            || !string.Equals(pack.Id, pack.Manifest.Id, StringComparison.Ordinal)
            || !string.Equals(pack.Version, pack.Manifest.Version, StringComparison.Ordinal)
            || pack.ManifestByteCount <= 0
            || pack.ManifestByteCount > resourceLimits.PackManifestBytes
            || pack.ManifestByteCount != MeasureManifest(pack.Manifest)
            || !NuGetVersion.TryParse(pack.Version, out _)
            || ManifestModelValidator.Validate(pack.Manifest).Count > 0
        )
        {
            return false;
        }

        var normalizedPath = ProjectPath.NormalizeProjectRelativePath(
            _fileSystem,
            projectDirectory,
            pack.PackPath
        );
        return normalizedPath.IsSuccess
            && string.Equals(normalizedPath.Value, pack.PackPath, StringComparison.Ordinal);
    }

    private static GitSourceCacheEntry AccountEntry(GitSourceCacheEntry entry) =>
        entry with
        {
            Packs =
            [
                .. entry.Packs.Select(pack =>
                    pack with
                    {
                        ManifestByteCount = MeasureManifest(pack.Manifest),
                    }
                ),
            ],
        };

    private static long MeasureManifest(PackManifest manifest) =>
        JsonSerializer
            .SerializeToUtf8Bytes(manifest, LunapackJsonContext.Default.PackManifest)
            .LongLength;

    internal string GetCachePath(string projectDirectory, ProjectConfiguration.GitSource source) =>
        GetCachePath(projectDirectory, GitSourceCacheIdentity.Create(source));

    private string GetCachePath(string projectDirectory, GitSourceCacheIdentity identity) =>
        _fileSystem.Path.Combine(
            GetCacheDirectory(projectDirectory),
            $"{GetFileName(identity)}.json"
        );

    private void DeleteLegacyDirectoryIfEmpty(string projectDirectory)
    {
        var legacyDirectory = GetLegacyCacheDirectory(projectDirectory);
        if (
            _fileSystem.Directory.Exists(legacyDirectory)
            && !_fileSystem
                .Directory.EnumerateFileSystemEntries(
                    legacyDirectory,
                    "*",
                    SearchOption.TopDirectoryOnly
                )
                .Any()
        )
        {
            _fileSystem.Directory.Delete(legacyDirectory);
            var legacyRoot = _fileSystem.Path.GetDirectoryName(legacyDirectory);
            if (
                !string.IsNullOrEmpty(legacyRoot)
                && _fileSystem.Directory.Exists(legacyRoot)
                && !_fileSystem
                    .Directory.EnumerateFileSystemEntries(
                        legacyRoot,
                        "*",
                        SearchOption.TopDirectoryOnly
                    )
                    .Any()
            )
            {
                _fileSystem.Directory.Delete(legacyRoot);
            }
        }
    }

    private void EnsurePrivateDirectory(string directory)
    {
        if (_fileSystem.Directory.Exists(directory))
        {
            if (_fileSystem is FileSystem)
            {
                var error = UserSettingsPathSecurity.ValidateExisting(
                    _fileSystem,
                    directory,
                    directory: true
                );
                if (error is not null)
                {
                    throw new IOException(error);
                }
            }

            return;
        }

        if (!_fileSystem.Directory.Exists(directory))
        {
            _fileSystem.Directory.CreateDirectory(directory);
        }

        if (_fileSystem is FileSystem)
        {
            UserSettingsPathSecurity.Apply(directory, directory: true);
        }
    }

    private static string GetFileName(GitSourceCacheIdentity identity) =>
        Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity.Fingerprint)))
            .ToLowerInvariant();
}
