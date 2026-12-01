using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Cache;

internal sealed class CacheInventoryService
{
    private readonly IFileSystem _fileSystem;
    private readonly Func<string, IReadOnlyList<CacheLocation>> _locationResolver;
    private readonly TimeProvider _timeProvider;

    public CacheInventoryService(
        IFileSystem fileSystem,
        TimeProvider? timeProvider = null,
        Func<string, IReadOnlyList<CacheLocation>>? locationResolver = null,
        GitSourceCache? gitSourceCache = null
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        _fileSystem = fileSystem;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _locationResolver =
            locationResolver
            ?? (
                projectDirectory =>
                    CacheLocationCatalog.Resolve(
                        _fileSystem,
                        projectDirectory,
                        gitSourceCache ?? new GitSourceCache(_fileSystem)
                    )
            );
    }

    public CacheInventory Inspect(string projectDirectory) =>
        InspectLocations(_locationResolver(projectDirectory));

    public CacheInventory InspectLocations(IReadOnlyList<CacheLocation> locations)
    {
        ArgumentNullException.ThrowIfNull(locations);
        var observedAtUtc = _timeProvider.GetUtcNow();
        var inventories = new List<CacheLocationInventory>(locations.Count);
        foreach (var location in locations)
        {
            inventories.Add(InspectLocation(location, observedAtUtc));
        }

        return new(observedAtUtc, inventories);
    }

    public static CacheCleanupSelection Select(CacheInventory inventory, int? minimumAgeDays = null)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (minimumAgeDays < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(minimumAgeDays),
                minimumAgeDays,
                "Minimum age must be non-negative."
            );
        }

        var entries = inventory.Locations.SelectMany(location => location.Entries).ToList();
        var activeCount = entries.Count(entry => entry.IsActive);
        var selected = entries
            .Where(entry => !entry.IsActive)
            .Where(entry => minimumAgeDays is not { } days || entry.Age.TotalDays >= days)
            .ToList();
        return new(selected, activeCount, minimumAgeDays);
    }

    public ManifestOperationResult<CacheEntry> RefreshEntry(CacheEntry preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        try
        {
            var validatedEntry = CachePathGuard.ValidateEntry(
                _fileSystem,
                preview.Location.Root,
                preview.Path,
                preview.Location.RejectRootAliases
            );
            if (validatedEntry.Value is not { } entryPath)
            {
                return ManifestOperationResult<CacheEntry>.Failure(
                    validatedEntry.Error ?? "The cache entry is invalid."
                );
            }

            var observedAtUtc = _timeProvider.GetUtcNow();
            var (sizeBytes, lastWriteTimeUtc) = MeasureContents(entryPath);
            var age =
                lastWriteTimeUtc > observedAtUtc ? TimeSpan.Zero : observedAtUtc - lastWriteTimeUtc;
            return ManifestOperationResult<CacheEntry>.Success(
                preview with
                {
                    SizeBytes = sizeBytes,
                    LastWriteTimeUtc = lastWriteTimeUtc,
                    Age = age,
                    IsActive = false,
                }
            );
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
                        or OverflowException
            )
        {
            return ManifestOperationResult<CacheEntry>.Failure(
                $"Unable to re-inspect cache entry '{preview.Path}': {exception.Message}"
            );
        }
    }

    private CacheLocationInventory InspectLocation(
        CacheLocation location,
        DateTimeOffset observedAtUtc
    )
    {
        var validatedRoot = CachePathGuard.ValidateRoot(
            _fileSystem,
            location.Root,
            location.RejectRootAliases
        );
        if (validatedRoot.Value is not { } root)
        {
            return new(
                location,
                Exists: true,
                [],
                0,
                0,
                [validatedRoot.Error ?? "The cache location is invalid."]
            );
        }

        if (_fileSystem.File.Exists(root))
        {
            return new(
                location,
                Exists: true,
                [],
                SizeBytes: 0,
                UnmanagedCount: 0,
                [$"Cache location '{location.Root}' is not a directory."]
            );
        }

        if (!_fileSystem.Directory.Exists(root))
        {
            return new(location, Exists: false, [], 0, 0, []);
        }

        var entries = new List<CacheEntry>();
        var errors = new List<string>();
        var unmanagedCount = 0;
        try
        {
            var validatedLocation = location with { Root = root };
            foreach (var path in EnumerateCandidates(validatedLocation, ref unmanagedCount, errors))
            {
                try
                {
                    var measured = MeasureEntry(validatedLocation, path, observedAtUtc);
                    entries.Add(measured);
                }
                catch (Exception exception)
                    when (exception
                            is IOException
                                or UnauthorizedAccessException
                                or ArgumentException
                                or NotSupportedException
                                or OverflowException
                    )
                {
                    errors.Add($"Unable to inspect cache entry '{path}': {exception.Message}");
                }
            }
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            errors.Add($"Unable to inspect cache location '{location.Root}': {exception.Message}");
        }

        return new(
            location,
            Exists: true,
            entries,
            entries.Sum(entry => entry.SizeBytes),
            unmanagedCount,
            errors
        );
    }

    private List<string> EnumerateCandidates(
        CacheLocation location,
        ref int unmanagedCount,
        List<string> errors
    ) =>
        location.Kind switch
        {
            CacheLocationKind.GitLinkContent => EnumerateGitLinkEntries(
                location.Root,
                ref unmanagedCount,
                errors
            ),
            CacheLocationKind.ProjectGitMetadata or CacheLocationKind.LegacyProjectGitMetadata =>
                EnumerateProjectMetadataEntries(location.Root, ref unmanagedCount, errors),
            CacheLocationKind.GitDiscovery
            or CacheLocationKind.Operations
            or CacheLocationKind.Links
            or CacheLocationKind.Oci => EnumerateGuidDirectories(
                location.Root,
                ref unmanagedCount,
                errors
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(location),
                location.Kind,
                "Unsupported cache location."
            ),
        };

    private List<string> EnumerateGitLinkEntries(
        string root,
        ref int unmanagedCount,
        List<string> errors
    )
    {
        var entries = new List<string>();
        foreach (
            var sourcePath in _fileSystem.Directory.EnumerateDirectories(
                root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            if (!IsLowerHex(_fileSystem.Path.GetFileName(sourcePath), 64))
            {
                unmanagedCount++;
                continue;
            }

            var validatedSource = CachePathGuard.ValidateEntry(_fileSystem, root, sourcePath);
            if (validatedSource.Value is null)
            {
                errors.Add(validatedSource.Error ?? "The cache source directory is invalid.");
                continue;
            }

            AddGitCommitEntries(sourcePath, entries, ref unmanagedCount, errors);
        }

        foreach (
            var file in _fileSystem.Directory.EnumerateFiles(
                root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            unmanagedCount++;
        }

        return entries;
    }

    private void AddGitCommitEntries(
        string sourcePath,
        List<string> entries,
        ref int unmanagedCount,
        List<string> errors
    )
    {
        try
        {
            foreach (
                var commitPath in _fileSystem.Directory.EnumerateDirectories(
                    sourcePath,
                    "*",
                    SearchOption.TopDirectoryOnly
                )
            )
            {
                var commitLength = _fileSystem.Path.GetFileName(commitPath).Length;
                if (
                    commitLength is 40 or 64
                    && IsLowerHex(_fileSystem.Path.GetFileName(commitPath), commitLength)
                )
                {
                    entries.Add(commitPath);
                }
                else
                {
                    unmanagedCount++;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Add($"Unable to enumerate Git cache source '{sourcePath}': {exception.Message}");
        }
    }

    private List<string> EnumerateProjectMetadataEntries(
        string root,
        ref int unmanagedCount,
        List<string> errors
    )
    {
        var entries = new List<string>();
        foreach (
            var path in _fileSystem.Directory.EnumerateFileSystemEntries(
                root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            try
            {
                var attributes = _fileSystem.File.GetAttributes(path);
                var recognized =
                    !attributes.HasFlag(FileAttributes.Directory)
                    && IsProjectMetadataFile(_fileSystem.Path.GetFileName(path));
                if (recognized)
                {
                    entries.Add(path);
                }
                else
                {
                    unmanagedCount++;
                }
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                errors.Add($"Unable to inspect cache candidate '{path}': {exception.Message}");
            }
        }

        return entries;
    }

    private List<string> EnumerateGuidDirectories(
        string root,
        ref int unmanagedCount,
        List<string> errors
    )
    {
        var entries = new List<string>();
        foreach (
            var path in _fileSystem.Directory.EnumerateFileSystemEntries(
                root,
                "*",
                SearchOption.TopDirectoryOnly
            )
        )
        {
            try
            {
                var attributes = _fileSystem.File.GetAttributes(path);
                var name = _fileSystem.Path.GetFileName(path);
                if (
                    attributes.HasFlag(FileAttributes.Directory)
                    && name.Length == 32
                    && IsLowerHex(name, 32)
                )
                {
                    entries.Add(path);
                }
                else
                {
                    unmanagedCount++;
                }
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                errors.Add($"Unable to inspect cache candidate '{path}': {exception.Message}");
            }
        }

        return entries;
    }

    private CacheEntry MeasureEntry(
        CacheLocation location,
        string path,
        DateTimeOffset observedAtUtc
    )
    {
        var validatedEntry = CachePathGuard.ValidateEntry(
            _fileSystem,
            location.Root,
            path,
            location.RejectRootAliases
        );
        if (validatedEntry.Value is not { } entryPath)
        {
            throw new IOException(validatedEntry.Error ?? "The cache entry is invalid.");
        }

        var coordinatedPath = GetLeasePath(location, entryPath);
        var probe = CacheEntryLease.Probe(_fileSystem, location, coordinatedPath);
        if (probe.Status is CacheEntryLeaseStatus.Failed)
        {
            throw new IOException(probe.Error ?? "Unable to determine cache entry activity.");
        }

        var (sizeBytes, lastWriteTimeUtc) = MeasureContents(entryPath);
        var age =
            lastWriteTimeUtc > observedAtUtc ? TimeSpan.Zero : observedAtUtc - lastWriteTimeUtc;
        return new(
            location,
            entryPath,
            sizeBytes,
            lastWriteTimeUtc,
            age,
            probe.Status is CacheEntryLeaseStatus.Active,
            coordinatedPath
        );
    }

    private (long SizeBytes, DateTimeOffset LastWriteTimeUtc) MeasureContents(string entryPath)
    {
        var attributes = _fileSystem.File.GetAttributes(entryPath);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("Cache entry is a link or reparse point.");
        }

        if (!attributes.HasFlag(FileAttributes.Directory))
        {
            var length = _fileSystem.FileInfo.New(entryPath).Length;
            return (checked(length), new(_fileSystem.File.GetLastWriteTimeUtc(entryPath)));
        }

        var rootTimestamp = new DateTimeOffset(
            _fileSystem.Directory.GetLastWriteTimeUtc(entryPath)
        );
        var lastWriteTimeUtc = rootTimestamp;
        long sizeBytes = 0;
        long entryCount = 0;
        var pending = new Stack<string>();
        pending.Push(entryPath);
        while (pending.TryPop(out var directory))
        {
            foreach (
                var child in _fileSystem.Directory.EnumerateFileSystemEntries(
                    directory,
                    "*",
                    SearchOption.TopDirectoryOnly
                )
            )
            {
                entryCount++;
                if (entryCount > ResourceLimits.Default.FilesPerGraph)
                {
                    throw new IOException(
                        $"Cache entry contains more than {ResourceLimits.Default.FilesPerGraph} filesystem entries."
                    );
                }

                var childAttributes = _fileSystem.File.GetAttributes(child);
                if (childAttributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new IOException($"Cache entry contains link or reparse point '{child}'.");
                }

                if (childAttributes.HasFlag(FileAttributes.Directory))
                {
                    var timestamp = new DateTimeOffset(
                        _fileSystem.Directory.GetLastWriteTimeUtc(child)
                    );
                    if (timestamp > lastWriteTimeUtc)
                    {
                        lastWriteTimeUtc = timestamp;
                    }

                    pending.Push(child);
                    continue;
                }

                var length = _fileSystem.FileInfo.New(child).Length;
                sizeBytes = checked(sizeBytes + length);
                if (sizeBytes > ResourceLimits.Default.OciExpandedBytes)
                {
                    throw new IOException(
                        $"Cache entry exceeds the {ResourceLimits.Default.OciExpandedBytes} byte inventory bound."
                    );
                }

                var fileTimestamp = new DateTimeOffset(_fileSystem.File.GetLastWriteTimeUtc(child));
                if (fileTimestamp > lastWriteTimeUtc)
                {
                    lastWriteTimeUtc = fileTimestamp;
                }
            }
        }

        return (sizeBytes, lastWriteTimeUtc);
    }

    private static bool IsProjectMetadataFile(string fileName)
    {
        const string extension = ".json";
        if (
            fileName.Length == 64 + extension.Length
            && fileName.EndsWith(extension, StringComparison.Ordinal)
        )
        {
            return IsLowerHex(fileName.AsSpan(0, 64));
        }

        const string temporarySeparator = ".json.";
        const string temporaryExtension = ".tmp";
        if (
            fileName.Length != 64 + temporarySeparator.Length + 32 + temporaryExtension.Length
            || !fileName.AsSpan(64).StartsWith(temporarySeparator, StringComparison.Ordinal)
            || !fileName.EndsWith(temporaryExtension, StringComparison.Ordinal)
        )
        {
            return false;
        }

        return IsLowerHex(fileName.AsSpan(0, 64))
            && IsLowerHex(fileName.AsSpan(64 + temporarySeparator.Length, 32));
    }

    private string GetLeasePath(CacheLocation location, string entryPath)
    {
        if (
            location.Kind
                is not CacheLocationKind.ProjectGitMetadata
                    and not CacheLocationKind.LegacyProjectGitMetadata
            || _fileSystem.Path.GetExtension(entryPath).Equals(".json", StringComparison.Ordinal)
        )
        {
            return entryPath;
        }

        const int finalMetadataNameLength = 64 + 5;
        var fileName = _fileSystem.Path.GetFileName(entryPath);
        var directory = _fileSystem.Path.GetDirectoryName(entryPath);
        if (string.IsNullOrEmpty(directory) || fileName.Length <= finalMetadataNameLength)
        {
            return entryPath;
        }

        return _fileSystem.Path.Combine(
            directory,
            fileName.AsSpan(0, finalMetadataNameLength).ToString()
        );
    }

    private static bool IsLowerHex(string value, int expectedLength) =>
        value.Length == expectedLength && IsLowerHex(value.AsSpan());

    private static bool IsLowerHex(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
        {
            if (!char.IsAsciiDigit(character) && character is < 'a' or > 'f')
            {
                return false;
            }
        }

        return value.Length > 0;
    }
}
