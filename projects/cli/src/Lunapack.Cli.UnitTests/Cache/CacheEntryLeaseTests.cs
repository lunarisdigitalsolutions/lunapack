using System.Collections.Concurrent;
using System.IO.Abstractions;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CacheEntryLeaseTests : IDisposable
{
    private readonly ConcurrentBag<string> _roots = [];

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
                    CacheEntryLease.GetCoordinationDirectory(fileSystem, location)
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
            .IsEqualTo(CacheEntryLease.GetCoordinationDirectory(fileSystem, location));
    }

    [Test]
    [Arguments(11)]
    [Arguments(32)]
    [Arguments(33)]
    [Arguments(35)]
    public async Task IsSharingViolation_WhenPlatformErrorIsContention_ReturnsTrue(int hResult)
    {
        var exception = new IOException("contended") { HResult = hResult };

        await Assert.That(CacheEntryLease.IsSharingViolation(exception)).IsTrue();
    }

    [Test]
    public async Task TemporaryWorkspace_WhenCreated_HoldsLeaseUntilDisposal()
    {
        var fileSystem = new FileSystem();
        var path = LunapackTemporaryPaths.CreateOperationsWorkspace(fileSystem);
        var location = CacheLocationCatalog.ResolveTemporary(
            fileSystem,
            CacheLocationKind.Operations
        );
        using var workspace = LunapackTemporaryWorkspace.Create(
            fileSystem,
            CacheLocationKind.Operations,
            path,
            cleanupPath =>
            {
                if (fileSystem.Directory.Exists(cleanupPath))
                {
                    fileSystem.Directory.Delete(cleanupPath, recursive: true);
                }
            }
        );

        await Assert.That(fileSystem.Directory.Exists(path)).IsTrue();
        await Assert
            .That(UserSettingsPathSecurity.ValidateExisting(fileSystem, path, directory: true))
            .IsNull();
        using var active = CacheEntryLease.Probe(fileSystem, location, path);
        await Assert.That(active.Status).IsEqualTo(CacheEntryLeaseStatus.Active);

        workspace.Dispose();
        using var inactive = CacheEntryLease.Probe(fileSystem, location, path);
        await Assert.That(inactive.Status).IsEqualTo(CacheEntryLeaseStatus.Inactive);
        await Assert.That(fileSystem.Directory.Exists(path)).IsFalse();
    }

    public void Dispose()
    {
        foreach (var root in _roots)
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private CacheLocation CreateLocation(FileSystem fileSystem, bool createRoot = true)
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-cache-lease-tests",
            Guid.NewGuid().ToString("N")
        );
        _roots.Add(root);
        if (createRoot)
        {
            fileSystem.Directory.CreateDirectory(root);
        }

        return new(CacheLocationKind.Operations, root);
    }
}
