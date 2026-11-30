using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CachePathGuardTests
{
    [Test]
    public async Task ValidateRoot_WhenPathIsRelative_RejectsRoot()
    {
        var result = CachePathGuard.ValidateRoot(new MockFileSystem(), "relative/cache");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("not an absolute path");
    }

    [Test]
    public async Task ValidateEntry_WhenPathEscapesRoot_RejectsEntry()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache-root");
        var outside = fileSystem.Path.GetFullPath(fileSystem.Path.Combine(root, "..", "outside"));

        var result = CachePathGuard.ValidateEntry(fileSystem, root, outside);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("outside");
    }

    [Test]
    public async Task ValidateEntry_WhenPathIsRootedElsewhere_RejectsEntry()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache-root");
        var outside = fileSystem.Path.Combine(
            fileSystem.Path.GetPathRoot(root)
                ?? throw new InvalidOperationException("The test root has no drive."),
            "outside"
        );

        var result = CachePathGuard.ValidateEntry(fileSystem, root, outside);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("outside");
    }

    [Test]
    public async Task Inspect_WhenRootContainsForeignChildren_LeavesThemUnmanaged()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache-root");
        var recognized = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        fileSystem.Directory.CreateDirectory(recognized);
        fileSystem.AddFile(fileSystem.Path.Combine(recognized, "content"), "content");
        fileSystem.Directory.CreateDirectory(
            fileSystem.Path.Combine(root, CacheEntryLease.CoordinationDirectoryName)
        );
        fileSystem.AddFile(fileSystem.Path.Combine(root, "keep.txt"), "keep");
        var inventoryService = new CacheInventoryService(fileSystem);

        var inventory = inventoryService.InspectLocations([
            new(CacheLocationKind.Operations, root),
        ]);

        var location = inventory.Locations.Single();
        await Assert.That(location.Entries.Count).IsEqualTo(1);
        await Assert.That(location.UnmanagedCount).IsEqualTo(2);
        await Assert
            .That(fileSystem.File.Exists(fileSystem.Path.Combine(root, "keep.txt")))
            .IsTrue();
    }
}
