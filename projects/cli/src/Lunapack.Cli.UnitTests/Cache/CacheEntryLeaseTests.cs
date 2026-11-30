using System.IO.Abstractions;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CacheEntryLeaseTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "lunapack-cache-lease-tests",
        Guid.NewGuid().ToString("N")
    );

    [Test]
    public async Task TryAcquire_WhenAnotherLeaseIsHeld_ReportsActive()
    {
        var fileSystem = new FileSystem();
        var location = CreateLocation(fileSystem);
        var entryPath = fileSystem.Path.Combine(location.Root, "entry");

        using var first = CacheEntryLease.TryAcquire(
            fileSystem,
            location,
            entryPath,
            createIfMissing: true
        );
        using var second = CacheEntryLease.TryAcquire(
            fileSystem,
            location,
            entryPath,
            createIfMissing: true
        );

        await Assert.That(first.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
        await Assert.That(second.Status).IsEqualTo(CacheEntryLeaseStatus.Active);
    }

    [Test]
    public async Task Dispose_WhenLeaseIsReleased_AllowsReuse()
    {
        var fileSystem = new FileSystem();
        var location = CreateLocation(fileSystem);
        var entryPath = fileSystem.Path.Combine(location.Root, "entry");
        using (
            var first = CacheEntryLease.TryAcquire(
                fileSystem,
                location,
                entryPath,
                createIfMissing: true
            )
        )
        {
            await Assert.That(first.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
        }

        using var second = CacheEntryLease.TryAcquire(
            fileSystem,
            location,
            entryPath,
            createIfMissing: true
        );

        await Assert.That(second.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
    }

    [Test]
    public async Task Probe_WhenCoordinationFileIsMissing_IsInactiveWithoutCreatingIt()
    {
        var fileSystem = new FileSystem();
        var location = CreateLocation(fileSystem, createRoot: false);
        var entryPath = fileSystem.Path.Combine(location.Root, "entry");

        var probe = CacheEntryLease.Probe(fileSystem, location, entryPath);

        await Assert.That(probe.Status).IsEqualTo(CacheEntryLeaseStatus.Inactive);
        await Assert
            .That(
                fileSystem.Directory.Exists(
                    fileSystem.Path.Combine(
                        location.Root,
                        CacheEntryLease.CoordinationDirectoryName
                    )
                )
            )
            .IsFalse();
    }

    [Test]
    public async Task GetBucketPath_WhenEntryIsStable_UsesOneBoundedCoordinationPath()
    {
        var fileSystem = new FileSystem();
        var location = CreateLocation(fileSystem);
        var entryPath = fileSystem.Path.Combine(location.Root, "nested", "entry");

        var first = CacheEntryLease.GetBucketPath(fileSystem, location, entryPath);
        var second = CacheEntryLease.GetBucketPath(fileSystem, location, entryPath);

        await Assert.That(second).IsEqualTo(first);
        await Assert.That(fileSystem.Path.GetFileName(first).Length).IsEqualTo(3);
        await Assert
            .That(fileSystem.Path.GetDirectoryName(first))
            .IsEqualTo(
                fileSystem.Path.Combine(location.Root, CacheEntryLease.CoordinationDirectoryName)
            );
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private CacheLocation CreateLocation(IFileSystem fileSystem, bool createRoot = true)
    {
        if (createRoot)
        {
            fileSystem.Directory.CreateDirectory(_root);
        }

        return new(CacheLocationKind.Operations, _root);
    }
}
