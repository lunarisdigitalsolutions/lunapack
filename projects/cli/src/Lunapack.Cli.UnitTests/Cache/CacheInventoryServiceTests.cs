using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CacheInventoryServiceTests
{
    [Test]
    public async Task Inspect_WhenEntryContainsFiles_ReportsNestedSizeAndNewestAge()
    {
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "lunapack", "operations");
        var entryPath = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        var firstPath = fileSystem.Path.Combine(entryPath, "first.bin");
        var secondPath = fileSystem.Path.Combine(entryPath, "nested", "second.bin");
        fileSystem.AddFile(firstPath, new MockFileData([1, 2, 3]));
        fileSystem.AddFile(secondPath, new MockFileData([4, 5]));
        fileSystem.File.SetLastWriteTimeUtc(firstPath, now.AddDays(-5).UtcDateTime);
        fileSystem.File.SetLastWriteTimeUtc(secondPath, now.AddDays(-2).UtcDateTime);
        fileSystem.Directory.SetLastWriteTimeUtc(entryPath, now.AddDays(-10).UtcDateTime);
        fileSystem.Directory.SetLastWriteTimeUtc(
            fileSystem.Path.Combine(entryPath, "nested"),
            now.AddDays(-3).UtcDateTime
        );
        var service = new CacheInventoryService(fileSystem, new FixedTimeProvider(now));

        var inventory = service.InspectLocations([new(CacheLocationKind.Operations, root)]);

        var entry = inventory.Locations.Single().Entries.Single();
        await Assert.That(entry.SizeBytes).IsEqualTo(5);
        await Assert.That(entry.LastWriteTimeUtc).IsEqualTo(now.AddDays(-2));
        await Assert.That(entry.Age).IsEqualTo(TimeSpan.FromDays(2));
        await Assert.That(entry.IsActive).IsFalse();
    }

    [Test]
    public async Task Inspect_WhenNewestTimestampIsFuture_ClampsAgeToZero()
    {
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "lunapack", "links");
        var entryPath = fileSystem.Path.Combine(root, "0123456789abcdef0123456789abcdef");
        var filePath = fileSystem.Path.Combine(entryPath, "content.bin");
        fileSystem.AddFile(filePath, new MockFileData([1]));
        fileSystem.Directory.SetLastWriteTimeUtc(entryPath, now.AddDays(1).UtcDateTime);
        fileSystem.File.SetLastWriteTimeUtc(filePath, now.AddDays(2).UtcDateTime);
        var service = new CacheInventoryService(fileSystem, new FixedTimeProvider(now));

        var entry = service
            .InspectLocations([new(CacheLocationKind.Links, root)])
            .Locations.Single()
            .Entries.Single();

        await Assert.That(entry.Age).IsEqualTo(TimeSpan.Zero);
    }

    [Test]
    public async Task Select_WhenMinimumAgeIsInclusive_SkipsActiveAndNewerEntries()
    {
        var location = new CacheLocation(CacheLocationKind.Operations, @"C:\cache");
        var inventory = new CacheInventory(
            DateTimeOffset.UtcNow,
            [
                new(
                    location,
                    Exists: true,
                    [
                        CreateEntry(location, "exact", TimeSpan.FromDays(7)),
                        CreateEntry(location, "new", TimeSpan.FromDays(6)),
                        CreateEntry(location, "active", TimeSpan.FromDays(20), isActive: true),
                    ],
                    SizeBytes: 3,
                    UnmanagedCount: 0,
                    []
                ),
            ]
        );

        var selection = CacheInventoryService.Select(inventory, minimumAgeDays: 7);

        await Assert.That(selection.Entries.Select(entry => entry.Path)).IsEquivalentTo(["exact"]);
        await Assert.That(selection.ActiveEntryCount).IsEqualTo(1);
    }

    [Test]
    public void Select_WhenMinimumAgeIsNegative_Throws()
    {
        var inventory = new CacheInventory(DateTimeOffset.UtcNow, []);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CacheInventoryService.Select(inventory, minimumAgeDays: -1)
        );
    }

    [Test]
    public async Task Select_WhenMinimumAgeIsZero_SelectsEveryInactiveEntry()
    {
        var location = new CacheLocation(CacheLocationKind.Operations, @"C:\cache");
        var inventory = new CacheInventory(
            DateTimeOffset.UtcNow,
            [
                new(
                    location,
                    Exists: true,
                    [
                        CreateEntry(location, "first", TimeSpan.Zero),
                        CreateEntry(location, "second", TimeSpan.FromDays(3)),
                        CreateEntry(location, "active", TimeSpan.FromDays(30), isActive: true),
                    ],
                    SizeBytes: 3,
                    UnmanagedCount: 0,
                    []
                ),
            ]
        );

        var selection = CacheInventoryService.Select(inventory, minimumAgeDays: 0);

        await Assert
            .That(selection.Entries.Select(entry => entry.Path))
            .IsEquivalentTo(["first", "second"]);
    }

    [Test]
    public async Task Inspect_WhenRootIsMissing_ReportsAbsentWithoutCreatingIt()
    {
        var fileSystem = new MockFileSystem();
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "missing", "cache");
        var service = new CacheInventoryService(
            fileSystem,
            new FixedTimeProvider(DateTimeOffset.UtcNow)
        );

        var inventory = service.InspectLocations([new(CacheLocationKind.Operations, root)]);

        var location = inventory.Locations.Single();
        await Assert.That(location.Exists).IsFalse();
        await Assert.That(location.Entries).IsEmpty();
        await Assert.That(fileSystem.Directory.Exists(root)).IsFalse();
    }

    [Test]
    public async Task Inspect_WhenMetadataTemporaryFileExists_UsesFinalFileLease()
    {
        var fileSystem = new FileSystem();
        var requestedRoot = Path.Combine(
            Path.GetTempPath(),
            "lunapack-metadata-inventory-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(requestedRoot);
        var validatedRoot = CachePathGuard.ValidateRoot(fileSystem, requestedRoot);
        var root = validatedRoot.Value ?? throw new InvalidOperationException(validatedRoot.Error);
        var finalPath = Path.Combine(
            root,
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef.json"
        );
        var temporaryPath = $"{finalPath}.{Guid.NewGuid():N}.tmp";
        var location = new CacheLocation(CacheLocationKind.ProjectGitMetadata, root);
        using var lease = CacheEntryLease.Acquire(fileSystem, location, finalPath);
        try
        {
            await File.WriteAllTextAsync(temporaryPath, "{}");
            var service = new CacheInventoryService(fileSystem);

            var entry = service.InspectLocations([location]).Locations.Single().Entries.Single();

            await Assert.That(entry.Path).IsEqualTo(temporaryPath);
            await Assert.That(entry.CoordinatedPath).IsEqualTo(finalPath);
            await Assert.That(entry.IsActive).IsTrue();
        }
        finally
        {
            lease.Dispose();
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static CacheEntry CreateEntry(
        CacheLocation location,
        string path,
        TimeSpan age,
        bool isActive = false
    ) =>
        new(
            location,
            path,
            SizeBytes: 1,
            LastWriteTimeUtc: DateTimeOffset.UtcNow - age,
            age,
            isActive
        );

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
