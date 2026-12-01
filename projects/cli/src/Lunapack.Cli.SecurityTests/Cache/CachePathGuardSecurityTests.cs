using System.IO.Abstractions;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.SecurityTests.Cache;

public sealed class CachePathGuardSecurityTests
{
    [Test]
    public async Task ValidateEntry_WhenPathCrossesDirectoryLink_RejectsAlias()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var cacheRoot = Path.Combine(temporaryRoot, "cache");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var alias = Path.Combine(cacheRoot, "0123456789abcdef0123456789abcdef");
        Directory.CreateDirectory(cacheRoot);
        Directory.CreateDirectory(outsideRoot);
        File.WriteAllText(Path.Combine(outsideRoot, "secret.txt"), "secret");

        try
        {
            try
            {
                Directory.CreateSymbolicLink(alias, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var result = CachePathGuard.ValidateEntry(new FileSystem(), cacheRoot, alias);

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error).Contains("link or reparse point");
            await Assert
                .That(File.ReadAllText(Path.Combine(outsideRoot, "secret.txt")))
                .IsEqualTo("secret");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task ValidateLegacyRoot_WhenProjectLunaStateIsLinked_RejectsAlias()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var projectRoot = Path.Combine(temporaryRoot, "project");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var legacyLunaRoot = Path.Combine(projectRoot, ".lunapack");
        Directory.CreateDirectory(projectRoot);
        Directory.CreateDirectory(outsideRoot);

        try
        {
            try
            {
                Directory.CreateSymbolicLink(legacyLunaRoot, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var result = CachePathGuard.ValidateRoot(
                new FileSystem(),
                Path.Combine(legacyLunaRoot, "git-sources"),
                rejectRootAliases: true
            );

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error).Contains("link or reparse point");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task ResolveRoot_WhenRootHasAlias_UsesOnePhysicalLeaseIdentity()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var physicalParent = Path.Combine(temporaryRoot, "physical");
        var physicalRoot = Path.Combine(physicalParent, "cache");
        var parentAlias = Path.Combine(temporaryRoot, "parent-alias");
        var aliasRoot = Path.Combine(temporaryRoot, "cache-alias");
        var entryName = "0123456789abcdef0123456789abcdef";
        Directory.CreateDirectory(Path.Combine(physicalRoot, entryName));

        try
        {
            try
            {
                Directory.CreateSymbolicLink(parentAlias, physicalParent);
                Directory.CreateSymbolicLink(
                    aliasRoot,
                    Path.Combine(parentAlias, Path.GetFileName(physicalRoot))
                );
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var fileSystem = new FileSystem();
            var physicalLocation = new CacheLocation(CacheLocationKind.Operations, physicalRoot);
            var aliasLocation = new CacheLocation(CacheLocationKind.Operations, aliasRoot);
            using var lease = CacheEntryLease.Acquire(
                fileSystem,
                aliasLocation,
                Path.Combine(aliasRoot, entryName)
            );
            using var physicalAttempt = CacheEntryLease.TryAcquire(
                fileSystem,
                physicalLocation,
                Path.Combine(physicalRoot, entryName),
                createIfMissing: true
            );

            await Assert.That(physicalAttempt.Status).IsEqualTo(CacheEntryLeaseStatus.Active);
            await Assert
                .That(CacheEntryLease.GetCoordinationDirectory(fileSystem, aliasLocation))
                .IsEqualTo(CacheEntryLease.GetCoordinationDirectory(fileSystem, physicalLocation));
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task Inspect_WhenRecognizedEntryIsLinked_DoesNotMeasureOutsideContent()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var cacheRoot = Path.Combine(temporaryRoot, "cache");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var alias = Path.Combine(cacheRoot, "0123456789abcdef0123456789abcdef");
        Directory.CreateDirectory(cacheRoot);
        Directory.CreateDirectory(outsideRoot);
        File.WriteAllText(Path.Combine(outsideRoot, "secret.txt"), "secret");

        try
        {
            try
            {
                Directory.CreateSymbolicLink(alias, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var inventory = new CacheInventoryService(new FileSystem()).InspectLocations([
                new(CacheLocationKind.Operations, cacheRoot),
            ]);
            var location = inventory.Locations.Single();

            await Assert.That(location.Entries).IsEmpty();
            await Assert.That(location.Errors.Count).IsEqualTo(1);
            await Assert.That(location.Errors.Single()).Contains("link or reparse point");
            await Assert
                .That(File.ReadAllText(Path.Combine(outsideRoot, "secret.txt")))
                .IsEqualTo("secret");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task Remove_WhenEntryBecomesLinkedAfterPreview_RejectsTarget()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var cacheRoot = Path.Combine(temporaryRoot, "cache");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var entryPath = Path.Combine(cacheRoot, "0123456789abcdef0123456789abcdef");
        Directory.CreateDirectory(entryPath);
        Directory.CreateDirectory(outsideRoot);
        File.WriteAllText(Path.Combine(outsideRoot, "secret.txt"), "secret");
        var location = new CacheLocation(CacheLocationKind.Operations, cacheRoot);
        var entry = new CacheEntry(
            location,
            entryPath,
            SizeBytes: 0,
            LastWriteTimeUtc: DateTimeOffset.UtcNow,
            Age: TimeSpan.Zero,
            IsActive: false
        );

        try
        {
            Directory.Delete(entryPath);
            try
            {
                Directory.CreateSymbolicLink(entryPath, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var fileSystem = new FileSystem();
            var service = new CacheCleanupService(
                fileSystem,
                new CacheInventoryService(fileSystem),
                new CacheEntryRemover(fileSystem, new OperationSnapshotSecurity())
            );

            var result = service.Remove(new([entry], 0));

            await Assert.That(result.RemovedEntries).IsEmpty();
            await Assert.That(result.Failures.Count).IsEqualTo(1);
            await Assert.That(result.Failures.Single().Error).Contains("link or reparse point");
            await Assert
                .That(File.ReadAllText(Path.Combine(outsideRoot, "secret.txt")))
                .IsEqualTo("secret");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    private static string CreateTemporaryRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-cache-security-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteTemporaryRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
