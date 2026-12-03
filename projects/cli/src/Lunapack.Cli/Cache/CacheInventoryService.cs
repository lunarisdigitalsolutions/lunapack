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
            var (inspectedEntries, inspectedUnmanagedCount, inspectionErrors) = InspectEntries(
                validatedLocation,
                observedAtUtc
            );
            entries.AddRange(inspectedEntries);
            unmanagedCount += inspectedUnmanagedCount;
            errors.AddRange(inspectionErrors);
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

    private (List<CacheEntry> Entries, int UnmanagedCount, List<string> Errors) InspectEntries(
        CacheLocation location,
        DateTimeOffset observedAtUtc
    )
    {
        var entries = new List<CacheEntry>();
        var errors = new List<string>();
        var candidates = CacheLocationDefinitions
            .Default.Get(location.Kind)
            .Enumerate(_fileSystem, location);
        foreach (var path in candidates.Paths)
        {
            try
            {
                entries.Add(MeasureEntry(location, path, observedAtUtc));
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

        errors.AddRange(candidates.Errors);
        return (entries, candidates.UnmanagedCount, errors);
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

        var coordinatedPath = CacheLocationDefinitions
            .Default.Get(location.Kind)
            .GetCoordinatedPath(_fileSystem, location, entryPath);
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
}
