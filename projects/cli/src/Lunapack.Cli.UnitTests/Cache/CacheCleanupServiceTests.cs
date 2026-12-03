using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CacheCleanupServiceTests : IDisposable
{
    private readonly List<string> _realRoots = [];

    [Test]
    public async Task Remove_WhenEntryBecomesActive_SkipsItUntilLeaseIsReleased()
    {
        var fileSystem = new FileSystem();
        var root = CreateRealRoot();
        var entryPath = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        fileSystem.Directory.CreateDirectory(entryPath);
        var location = new CacheLocation(CacheLocationKind.Operations, root);
        var entry = InspectEntry(fileSystem, location, entryPath);
        using var producerLease = CacheEntryLease.Acquire(fileSystem, location, entryPath);
        var service = CreateService(fileSystem);

        var active = service.Remove(new([entry], 0));

        await Assert.That(active.ActiveEntries).IsEquivalentTo([entry]);
        await Assert.That(active.Failures).IsEmpty();
        await Assert.That(fileSystem.Directory.Exists(entryPath)).IsTrue();

        producerLease.Dispose();
        var refreshedEntry = InspectEntry(fileSystem, location, entryPath);
        var removed = service.Remove(new([refreshedEntry], 0));
        await Assert.That(removed.RemovedEntries).IsEquivalentTo([refreshedEntry]);
        await Assert.That(fileSystem.Directory.Exists(entryPath)).IsFalse();
    }

    [Test]
    public async Task Remove_WhenOneEntryFails_ContinuesWithLaterEntries()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache");
        var firstPath = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        var secondPath = fileSystem.Path.Combine(root, "abcdef0123456789abcdef0123456789");
        fileSystem.Directory.CreateDirectory(firstPath);
        fileSystem.Directory.CreateDirectory(secondPath);
        var location = new CacheLocation(CacheLocationKind.Operations, root);
        var first = InspectEntry(fileSystem, location, firstPath);
        var second = InspectEntry(fileSystem, location, secondPath);
        var remover = new FailingRemover(fileSystem, firstPath);
        var service = new CacheCleanupService(
            fileSystem,
            new CacheInventoryService(fileSystem),
            remover
        );

        var result = service.Remove(new([first, second], 0));

        await Assert.That(remover.Attempts).IsEquivalentTo([firstPath, secondPath]);
        await Assert.That(result.RemovedEntries).IsEquivalentTo([second]);
        await Assert.That(result.Failures.Single().Entry).IsEqualTo(first);
        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Remove_WhenEntryIsRemoved_PreservesRootAndUnrelatedContent()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache");
        var entryPath = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        var unrelatedPath = fileSystem.Path.Combine(root, "keep.txt");
        fileSystem.AddFile(
            fileSystem.Path.Combine(entryPath, "content.bin"),
            new MockFileData([1, 2])
        );
        fileSystem.AddFile(unrelatedPath, "keep");
        var location = new CacheLocation(CacheLocationKind.Operations, root);
        var entry = InspectEntry(fileSystem, location, entryPath);
        var service = CreateService(fileSystem, new NoOpSnapshotSecurity());

        var result = service.Remove(new([entry], 0));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(fileSystem.Directory.Exists(entryPath)).IsFalse();
        await Assert.That(fileSystem.Directory.Exists(root)).IsTrue();
        await Assert.That(fileSystem.File.Exists(unrelatedPath)).IsTrue();
    }

    [Test]
    public async Task Remove_WhenReadOnlyFileExists_RemovesGeneratedEntry()
    {
        var fileSystem = new FileSystem();
        var root = CreateRealRoot();
        var entryPath = Path.Combine(root, "0123456789abcdef0123456789abcdef");
        var filePath = Path.Combine(entryPath, "content.bin");
        Directory.CreateDirectory(entryPath);
        File.WriteAllText(filePath, "content");
        File.SetAttributes(filePath, FileAttributes.ReadOnly);
        var location = new CacheLocation(CacheLocationKind.Operations, root);
        var service = CreateService(fileSystem);

        var entry = InspectEntry(fileSystem, location, entryPath);
        var result = service.Remove(new([entry], 0));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(Directory.Exists(entryPath)).IsFalse();
    }

    [Test]
    public async Task Remove_WhenEntryChangedAfterPreview_SkipsDeletion()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache");
        var entryPath = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        var filePath = fileSystem.Path.Combine(entryPath, "content.bin");
        fileSystem.AddFile(filePath, new MockFileData([1]));
        var location = new CacheLocation(CacheLocationKind.Operations, root);
        var inventoryService = new CacheInventoryService(fileSystem);
        var inventory = inventoryService.InspectLocations([location]);
        var preview = inventory.Locations.Single().Entries.Single();
        fileSystem.AddFile(filePath, new MockFileData([1, 2]));
        fileSystem.File.SetLastWriteTimeUtc(
            filePath,
            preview.LastWriteTimeUtc.AddSeconds(1).UtcDateTime
        );
        fileSystem.Directory.SetLastWriteTimeUtc(
            entryPath,
            preview.LastWriteTimeUtc.AddSeconds(1).UtcDateTime
        );
        var remover = new FailingRemover(fileSystem, "never");
        var service = new CacheCleanupService(fileSystem, inventoryService, remover);

        var result = service.Remove(new([preview], 0));

        await Assert.That(result.ChangedEntries).IsEquivalentTo([preview]);
        await Assert.That(result.RemovedEntries).IsEmpty();
        await Assert.That(remover.Attempts).IsEmpty();
        await Assert.That(fileSystem.File.Exists(filePath)).IsTrue();
    }

    public void Dispose()
    {
        foreach (var root in _realRoots)
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static CacheCleanupService CreateService(IFileSystem fileSystem) =>
        CreateService(fileSystem, new OperationSnapshotSecurity());

    private static CacheCleanupService CreateService(
        IFileSystem fileSystem,
        IOperationSnapshotSecurity snapshotSecurity
    ) =>
        new(
            fileSystem,
            new CacheInventoryService(fileSystem),
            new CacheEntryRemover(fileSystem, snapshotSecurity)
        );

    private static CacheEntry InspectEntry(
        IFileSystem fileSystem,
        CacheLocation location,
        string path
    ) =>
        new CacheInventoryService(fileSystem)
            .InspectLocations([location])
            .Locations.Single()
            .Entries.Single(entry => string.Equals(entry.Path, path, StringComparison.Ordinal));

    private string CreateRealRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-cache-cleanup-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(root);
        var validatedRoot = CachePathGuard.ValidateRoot(new FileSystem(), root);
        var canonicalRoot =
            validatedRoot.Value ?? throw new InvalidOperationException(validatedRoot.Error);
        _realRoots.Add(canonicalRoot);
        return canonicalRoot;
    }

    private sealed class FailingRemover(IFileSystem fileSystem, string failingPath)
        : ICacheEntryRemover
    {
        public List<string> Attempts { get; } = [];

        public ManifestOperationResult<bool> Remove(CacheLocation location, string path)
        {
            Attempts.Add(path);
            if (string.Equals(path, failingPath, StringComparison.Ordinal))
            {
                return ManifestOperationResult<bool>.Failure("simulated removal failure");
            }

            fileSystem.Directory.Delete(path, recursive: true);
            return ManifestOperationResult<bool>.Success(true);
        }
    }

    private sealed class NoOpSnapshotSecurity : IOperationSnapshotSecurity
    {
        public void MakeReadOnly(IFileSystem fileSystem, string root) { }

        public void ApplyDirectory(string path) { }

        public Stream CreateFile(IFileSystem fileSystem, string path) =>
            fileSystem.File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public void PrepareForDelete(IFileSystem fileSystem, string root) { }
    }
}
