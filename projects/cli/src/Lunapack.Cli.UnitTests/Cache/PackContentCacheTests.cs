using Lunapack.Cli.Cache;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class PackContentCacheTests
{
    [Test]
    public async Task PublishAndRestore_WhenContentIsValid_RoundTripsExactPack()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(workspace.Path, "source");
        var destination = Path.Combine(workspace.Path, "restore");
        Directory.CreateDirectory(Path.Combine(source, "templates"));
        await File.WriteAllTextAsync(
            Path.Combine(source, "pack.yml"),
            "id: demo\nversion: 1.0.0\n"
        );
        await File.WriteAllTextAsync(Path.Combine(source, "templates", "hello.txt"), "hello");
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();

        var published = cache.Publish(identity, source);
        var restored = cache.Restore(identity, destination);

        await Assert.That(published.IsSuccess).IsTrue();
        await Assert
            .That(restored.IsSuccess)
            .IsTrue()
            .Because(restored.Error ?? "restore should succeed");
        await Assert.That(restored.Value).IsNotNull();
        await Assert
            .That(File.ReadAllText(Path.Combine(restored.Value!, "pack.yml")))
            .Contains("demo");
        await Assert
            .That(File.ReadAllText(Path.Combine(restored.Value!, "templates", "hello.txt")))
            .IsEqualTo("hello");
    }

    [Test]
    public async Task Restore_WhenCachedFileIsSubstituted_FailsIntegrityCheck()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(workspace.Path, "source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "pack.yml"), "safe");
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var entry = cache.GetEntryPath(identity);
        await File.WriteAllTextAsync(Path.Combine(entry, "content", "pack.yml"), "changed");

        var restored = cache.Restore(identity, Path.Combine(workspace.Path, "restore"));

        await Assert.That(restored.IsSuccess).IsFalse();
        await Assert.That(restored.Error).Matches("size|hash|integrity");
    }

    [Test]
    public async Task Restore_WhenIdentityDiffers_ReturnsMiss()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);

        var restored = cache.Restore(CreateIdentity(), Path.Combine(workspace.Path, "restore"));

        await Assert.That(restored.IsSuccess).IsTrue();
        await Assert.That(restored.Value).IsNull();
    }

    [Test]
    public async Task Cleanup_WhenPublishedEntryIsInactive_RemovesOwnedEntryOnly()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(workspace.Path, "source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "pack.yml"), "safe");
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var unrelated = Path.Combine(cache.GetRoot(PackContentCacheProvider.Git), "keep.txt");
        await File.WriteAllTextAsync(unrelated, "keep");
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        var inventory = new CacheInventoryService(workspace.FileSystem).InspectLocations([
            location,
        ]);
        var selection = CacheInventoryService.Select(inventory);
        var cleanup = new CacheCleanupService(
            workspace.FileSystem,
            new CacheInventoryService(workspace.FileSystem),
            new CacheEntryRemover(workspace.FileSystem, new OperationSnapshotSecurity())
        );

        var result = cleanup.Remove(selection);

        await Assert.That(result.Failures).IsEmpty();
        await Assert.That(Directory.Exists(cache.GetEntryPath(identity))).IsFalse();
        await Assert.That(File.Exists(unrelated)).IsTrue();
    }

    [Test]
    public async Task Cleanup_WhenEntryIsCorrupt_RemovesRecognizedEntry()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        var entry = cache.GetEntryPath(identity);
        Directory.CreateDirectory(entry);
        await File.WriteAllTextAsync(Path.Combine(entry, "unexpected.txt"), "corrupt");
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        var inventory = new CacheInventoryService(workspace.FileSystem).InspectLocations([
            location,
        ]);
        var cleanup = new CacheCleanupService(
            workspace.FileSystem,
            new CacheInventoryService(workspace.FileSystem),
            new CacheEntryRemover(workspace.FileSystem, new OperationSnapshotSecurity())
        );

        var result = cleanup.Remove(CacheInventoryService.Select(inventory));

        await Assert.That(result.RemovedEntries).HasSingleItem();
        await Assert.That(Directory.Exists(entry)).IsFalse();
    }

    [Test]
    public async Task Inventory_WhenEntryAndStageExist_RecognizesBothWithoutCreatingRoot()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        var inventoryService = new CacheInventoryService(workspace.FileSystem);
        var absent = inventoryService.InspectLocations([location]);
        await Assert.That(absent.Locations.Single().Exists).IsFalse();
        Directory.CreateDirectory(cache.GetEntryPath(CreateIdentity()));
        Directory.CreateDirectory(Path.Combine(location.Root, $".stage-{new string('a', 32)}"));

        var inventory = inventoryService.InspectLocations([location]);

        await Assert.That(inventory.Locations.Single().Entries.Count).IsEqualTo(2);
        await Assert.That(inventory.Locations.Single().UnmanagedCount).IsEqualTo(0);
    }

    private static PackContentCache CreateCache(TestWorkspace workspace) =>
        new(workspace.FileSystem, workspace.UserSettingsStore.SettingsDirectory);

    private static PackContentCacheIdentity CreateIdentity() =>
        new(
            PackContentCacheProvider.Git,
            "git:https://example.test/repo",
            new string('a', 40),
            ".",
            new string('b', 64)
        );
}
