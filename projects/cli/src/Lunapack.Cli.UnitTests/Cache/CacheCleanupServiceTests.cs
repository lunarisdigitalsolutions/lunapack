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
        var entry = CreateEntry(location, entryPath);
        using var producerLease = CacheEntryLease.Acquire(fileSystem, location, entryPath);
        var service = CreateService(fileSystem);

        var active = service.Remove(new([entry], 0));

        await Assert.That(active.ActiveEntries).IsEquivalentTo([entry]);
        await Assert.That(active.Failures).IsEmpty();
        await Assert.That(fileSystem.Directory.Exists(entryPath)).IsTrue();

        producerLease.Dispose();
        var removed = service.Remove(new([entry], 0));
        await Assert.That(removed.RemovedEntries).IsEquivalentTo([entry]);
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
        var first = CreateEntry(location, firstPath);
        var second = CreateEntry(location, secondPath);
        var remover = new FailingRemover(fileSystem, firstPath);
        var service = new CacheCleanupService(fileSystem, remover);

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
        var entry = CreateEntry(location, entryPath);
        var service = CreateService(fileSystem);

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

        var result = service.Remove(new([CreateEntry(location, entryPath)], 0));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(Directory.Exists(entryPath)).IsFalse();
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
        new(fileSystem, new CacheEntryRemover(fileSystem, new OperationSnapshotSecurity()));

    private static CacheEntry CreateEntry(CacheLocation location, string path) =>
        new(
            location,
            path,
            SizeBytes: 1,
            LastWriteTimeUtc: DateTimeOffset.UtcNow,
            Age: TimeSpan.Zero,
            IsActive: false
        );

    private string CreateRealRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-cache-cleanup-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(root);
        _realRoots.Add(root);
        return root;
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
}
