using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Sources.Oci;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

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
    public async Task PublishAndRestore_WhenDestinationIsPrivateOperationWorkspace_RoundTrips()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var nestedFile = Path.Combine(source, "templates", "snippets", "nested", "hello.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(nestedFile)!);
        await File.WriteAllTextAsync(nestedFile, "hello");
        var cache = CreateCache(workspace);
        var identity = CreateOciIdentity();
        var published = cache.Publish(identity, source);

        await Assert.That(published.IsSuccess).IsTrue();
        for (var attempt = 0; attempt < 16; attempt++)
        {
            using var operation = OciTemporaryWorkspace
                .Create(workspace.FileSystem, new OperationSnapshotSecurity())
                .RequireValue();
            var restored = cache.Restore(identity, operation.Path);

            await Assert
                .That(restored.IsSuccess)
                .IsTrue()
                .Because(restored.Error ?? "restore should succeed");
            await Assert.That(restored.Value).IsNotNull();
            await Assert
                .That(File.ReadAllText(Path.Combine(restored.Value!, "pack.yml")))
                .Contains("safe");
            await Assert
                .That(
                    File.ReadAllText(
                        Path.Combine(
                            restored.Value!,
                            "templates",
                            "snippets",
                            "nested",
                            "hello.txt"
                        )
                    )
                )
                .IsEqualTo("hello");
        }
    }

    [Test]
    public async Task TransientCacheIoFailure_WhenWin32AccessDenied_ReturnsTrue()
    {
        var exception = new IOException(
            "simulated Windows access denial",
            unchecked((int)0x80070005)
        );

        await Assert.That(FileMoveRetry.IsTransient(exception)).IsTrue();
    }

    [Test]
    public async Task PublishAndRestore_WhenProviderIsOci_RoundTripsDigestEntry()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateOciIdentity();

        var published = cache.Publish(identity, source);
        var restored = cache.Restore(identity, Path.Combine(workspace.Path, "restore-oci"));
        var inventory = new CacheInventoryService(workspace.FileSystem)
            .InspectLocations([cache.GetLocation(PackContentCacheProvider.Oci)])
            .Locations.Single()
            .Entries.Single();

        await Assert.That(published.IsSuccess).IsTrue();
        await Assert.That(restored.Value).IsNotNull();
        await Assert
            .That(inventory.PackContentInspection!.Provider)
            .IsEqualTo(PackContentCacheProvider.Oci);
        await Assert.That(inventory.PackContentInspection.Identity).StartsWith("digest:");
    }

    [Test]
    public async Task Restore_WhenCachedFileIsSubstituted_ReturnsMissAndLeavesNoPartialRestore()
    {
        using var workspace = new TestWorkspace();
        var source = Path.Combine(workspace.Path, "source");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "pack.yml"), "safe");
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        await File.WriteAllTextAsync(
            Path.Combine(cache.GetEntryPath(identity), "content", "pack.yml"),
            "changed"
        );
        var destination = Path.Combine(workspace.Path, "restore");

        var restored = cache.Restore(identity, destination);

        await Assert.That(restored.IsSuccess).IsTrue();
        await Assert.That(restored.Value).IsNull();
        await Assert.That(Directory.Exists(Path.Combine(destination, "content"))).IsFalse();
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
    public async Task Restore_WhenEntryHasExtraTopLevelFile_ReturnsMiss()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        await File.WriteAllTextAsync(
            Path.Combine(cache.GetEntryPath(identity), "unexpected.txt"),
            "unsafe"
        );
        var destination = Path.Combine(workspace.Path, "restore");

        var restored = cache.Restore(identity, destination);

        await Assert.That(restored.IsSuccess).IsTrue();
        await Assert.That(restored.Value).IsNull();
        await Assert.That(Directory.Exists(destination)).IsFalse();
    }

    [Test]
    public async Task Parser_WhenMetadataContainsNullRequiredField_ReturnsOperationFailure()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var entry = cache.GetEntryPath(identity);
        await File.WriteAllTextAsync(
            Path.Combine(entry, PackContentCache.MetadataFileName),
            $$"""
            {
              "version": 1,
              "provider": 0,
              "normalizedIdentity": null,
              "immutableRevision": "{{new string('a', 40)}}",
              "selectedPackRoot": ".",
              "packManifestIdentity": "{{new string('b', 64)}}",
              "integrityManifestPath": "integrity.json"
            }
            """
        );

        var parsed = PackContentCacheMetadataParser.Parse(
            workspace.FileSystem,
            entry,
            ResourceLimits.Default
        );
        var restored = cache.Restore(identity, Path.Combine(workspace.Path, "restore"));

        await Assert.That(parsed.IsSuccess).IsFalse();
        await Assert.That(restored.IsSuccess).IsTrue();
        await Assert.That(restored.Value).IsNull();
    }

    [Test]
    public async Task Parser_WhenVersionIsMissingOrPropertyIsDuplicated_ReturnsOperationFailure()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var entry = cache.GetEntryPath(identity);
        var metadataPath = Path.Combine(entry, PackContentCache.MetadataFileName);
        var valid = await File.ReadAllTextAsync(metadataPath);
        var malformed = new[]
        {
            valid.Replace("\"version\":1,", string.Empty, StringComparison.Ordinal),
            valid.Replace(
                "\"provider\":0,",
                "\"provider\":0,\"provider\":0,",
                StringComparison.Ordinal
            ),
        };

        foreach (var contents in malformed)
        {
            await File.WriteAllTextAsync(metadataPath, contents);
            var parsed = PackContentCacheMetadataParser.Parse(
                workspace.FileSystem,
                entry,
                ResourceLimits.Default
            );
            await Assert.That(parsed.IsSuccess).IsFalse();
        }
    }

    [Test]
    public async Task Parser_WhenIntegrityRecordContainsNullPath_ReturnsOperationFailure()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var entry = cache.GetEntryPath(identity);
        await File.WriteAllTextAsync(
            Path.Combine(entry, PackContentCache.IntegrityFileName),
            """
            {
              "version": 1,
              "files": [
                { "path": null, "sizeBytes": 1, "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" }
              ]
            }
            """
        );

        var parsed = PackContentCacheMetadataParser.Parse(
            workspace.FileSystem,
            entry,
            ResourceLimits.Default
        );

        await Assert.That(parsed.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Parser_WhenMetadataUsesEmbeddedCredentials_ReturnsOperationFailure()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);
        var identity = CreateIdentity("git:https://user:secret@example.test/repo");
        var source = await CreateValidSourceAsync(workspace);

        var published = cache.Publish(identity, source);

        await Assert.That(published.IsSuccess).IsFalse();
        await Assert.That(Directory.Exists(cache.GetEntryPath(identity))).IsFalse();
    }

    [Test]
    public async Task Publish_WhenSourceExceedsByteLimit_FailsAndLeavesNoCompletedEntry()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace, "four");
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();

        var published = cache.Publish(
            identity,
            source,
            ResourceLimits.Default with
            {
                PackSnapshotBytes = 3,
            }
        );

        await Assert.That(published.IsSuccess).IsFalse();
        await Assert
            .That(published.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(Directory.Exists(cache.GetEntryPath(identity))).IsFalse();
        await Assert
            .That(Directory.EnumerateDirectories(cache.GetRoot(PackContentCacheProvider.Git)))
            .IsEmpty();
    }

    [Test]
    public async Task PublishAndRestore_WhenCancelled_ThrowWithoutPublishing()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            cache.Publish(identity, source, cancellationToken: cancelled.Token)
        );
        await Assert.That(Directory.Exists(cache.GetEntryPath(identity))).IsFalse();

        var republished = cache.Publish(identity, source);
        await Assert
            .That(republished.IsSuccess)
            .IsTrue()
            .Because(republished.Error ?? "publish should succeed after cancellation");
        Assert.Throws<OperationCanceledException>(() =>
            cache.Restore(
                identity,
                Path.Combine(workspace.Path, "restore"),
                cancellationToken: cancelled.Token
            )
        );
    }

    [Test]
    public async Task Publish_WhenSourceContainsLink_RejectsEntryWithoutFollowingTarget()
    {
        var fileSystem = new MockFileSystem();
        var settings = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "settings");
        var source = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "source");
        var sourceFile = fileSystem.Path.Combine(source, "pack.yml");
        fileSystem.AddFile(sourceFile, "safe");
        fileSystem.File.SetAttributes(sourceFile, FileAttributes.ReparsePoint);
        var cache = new PackContentCache(fileSystem, settings);
        var identity = CreateIdentity();

        var published = cache.Publish(identity, source);

        await Assert.That(published.IsSuccess).IsFalse();
        await Assert.That(fileSystem.File.Exists(sourceFile)).IsTrue();
        await Assert.That(fileSystem.Directory.Exists(cache.GetEntryPath(identity))).IsFalse();
    }

    [Test]
    public async Task Restore_WhenCachedFileIsLink_ReturnsMissWithoutFollowingTarget()
    {
        var fileSystem = new MockFileSystem();
        var settings = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "settings");
        var source = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "source");
        var destination = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "restore");
        fileSystem.AddFile(fileSystem.Path.Combine(source, "pack.yml"), "safe");
        var cache = new PackContentCache(fileSystem, settings);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var cachedFile = fileSystem.Path.Combine(
            cache.GetEntryPath(identity),
            PackContentCache.ContentDirectoryName,
            "pack.yml"
        );
        fileSystem.File.SetAttributes(cachedFile, FileAttributes.ReparsePoint);

        var restored = cache.Restore(identity, destination);

        await Assert.That(restored.IsSuccess).IsTrue();
        await Assert.That(restored.Value).IsNull();
        await Assert.That(fileSystem.Directory.Exists(destination)).IsFalse();
    }

    [Test]
    public async Task Publish_WhenExistingEntryIsCorrupt_QuarantinesAndRebuildsIt()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        var entry = cache.GetEntryPath(identity);
        EnsurePrivateRoot(cache, workspace);
        Directory.CreateDirectory(entry);
        await File.WriteAllTextAsync(Path.Combine(entry, "broken"), "bad");
        var unrelated = Path.Combine(cache.GetRoot(PackContentCacheProvider.Git), "keep.txt");
        await File.WriteAllTextAsync(unrelated, "keep");

        var published = cache.Publish(identity, source);
        var restored = cache.Restore(identity, Path.Combine(workspace.Path, "restore"));

        await Assert
            .That(published.IsSuccess)
            .IsTrue()
            .Because(published.Error ?? "publish should rebuild");
        await Assert.That(restored.Value).IsNotNull();
        await Assert.That(File.Exists(unrelated)).IsTrue();
        await Assert
            .That(
                Directory
                    .EnumerateDirectories(
                        cache.GetRoot(PackContentCacheProvider.Git),
                        ".quarantine-*"
                    )
                    .Count()
            )
            .IsEqualTo(1);
    }

    [Test]
    public async Task PublishReplacing_WhenEntryPassesIntegrityButIsSemanticallyRejected_ReplacesIt()
    {
        using var workspace = new TestWorkspace();
        var oldSource = await CreateValidSourceAsync(workspace, "old");
        var replacement = await CreateValidSourceAsync(workspace, "new");
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, oldSource).IsSuccess).IsTrue();

        var normalPublish = cache.Publish(identity, replacement);
        var normalHit = cache.Restore(identity, Path.Combine(workspace.Path, "normal"));
        var replace = cache.PublishReplacing(identity, replacement);
        var repairedHit = cache.Restore(identity, Path.Combine(workspace.Path, "repaired"));

        await Assert.That(normalPublish.IsSuccess).IsTrue();
        await Assert
            .That(File.ReadAllText(Path.Combine(normalHit.Value!, "pack.yml")))
            .IsEqualTo("old");
        await Assert.That(replace.IsSuccess).IsTrue();
        await Assert
            .That(File.ReadAllText(Path.Combine(repairedHit.Value!, "pack.yml")))
            .IsEqualTo("new");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PublishReplacing_WhenNewLeaseBucketIsBusy_SelectsAnotherBucket(
        bool blockQuarantine
    )
    {
        using var workspace = new TestWorkspace();
        var oldSource = await CreateValidSourceAsync(workspace, "old");
        var replacement = await CreateValidSourceAsync(workspace, "new");
        var fileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        var cache = new PackContentCache(fileSystem, workspace.UserSettingsStore.SettingsDirectory);
        var identity = CreateIdentity();
        var location = cache.GetLocation(identity.Provider);
        var coordinationDirectory = CacheEntryLease.GetCoordinationDirectory(fileSystem, location);
        var entryBucket = CacheEntryLease.GetBucketPath(
            fileSystem,
            location,
            cache.GetEntryPath(identity)
        );
        await Assert.That(cache.Publish(identity, oldSource).IsSuccess).IsTrue();

        string? stageBucket = null;
        string? busyBucket = null;
        fileSystem.BeforeOpen = path =>
        {
            if (
                !string.Equals(
                    Path.GetDirectoryName(path),
                    coordinationDirectory,
                    StringComparison.Ordinal
                ) || string.Equals(path, entryBucket, StringComparison.Ordinal)
            )
            {
                return;
            }

            if (blockQuarantine)
            {
                stageBucket ??= path;
                if (string.Equals(path, stageBucket, StringComparison.Ordinal))
                {
                    return;
                }
            }

            busyBucket ??= path;
            if (string.Equals(path, busyBucket, StringComparison.Ordinal))
            {
                throw new IOException("The generated entry's lease bucket is held.")
                {
                    HResult = 32,
                };
            }
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var replaced = cache.PublishReplacing(
            identity,
            replacement,
            cancellationToken: deadline.Token
        );

        await Assert.That(busyBucket).IsNotNull();
        await Assert
            .That(replaced.IsSuccess)
            .IsTrue()
            .Because(replaced.Error ?? "publish should succeed");
        var restored = cache.Restore(identity, Path.Combine(workspace.Path, "restore"));
        await Assert.That(restored.Value).IsNotNull();
        await Assert
            .That(File.ReadAllText(Path.Combine(restored.Value!, "pack.yml")))
            .IsEqualTo("new");
    }

    [Test]
    public async Task PublishReplacing_WhenExistingEntryIsLink_FailsWithoutTouchingTarget()
    {
        var fileSystem = new MockFileSystem();
        var settings = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "settings");
        var source = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "source");
        fileSystem.AddFile(fileSystem.Path.Combine(source, "pack.yml"), "safe");
        var cache = new PackContentCache(fileSystem, settings);
        var identity = CreateIdentity();
        var entry = cache.GetEntryPath(identity);
        fileSystem.AddDirectory(entry);
        fileSystem.File.SetAttributes(
            entry,
            FileAttributes.Directory | FileAttributes.ReparsePoint
        );

        var replaced = cache.PublishReplacing(identity, source);

        await Assert.That(replaced.IsSuccess).IsFalse();
        await Assert.That(fileSystem.Directory.Exists(entry)).IsTrue();
    }

    [Test]
    public async Task Invalidate_WhenEntryIsOwned_MovesItToRecognizedQuarantine()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var entry = cache.GetEntryPath(identity);
        var unrelated = Path.Combine(cache.GetRoot(PackContentCacheProvider.Git), "keep.txt");
        await File.WriteAllTextAsync(unrelated, "keep");

        var invalidated = cache.Invalidate(identity);

        await Assert.That(invalidated.IsSuccess).IsTrue();
        await Assert.That(invalidated.Value).IsTrue();
        await Assert.That(Directory.Exists(entry)).IsFalse();
        await Assert.That(File.Exists(unrelated)).IsTrue();
        await Assert
            .That(
                Directory
                    .EnumerateDirectories(cache.GetRoot(PackContentCacheProvider.Git))
                    .Count(path =>
                        Path.GetFileName(path).StartsWith(".quarantine-", StringComparison.Ordinal)
                    )
            )
            .IsEqualTo(1);
    }

    [Test]
    public async Task Invalidate_WhenEntryIsActiveAndOperationIsCancelled_LeavesEntryUntouched()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        var published = cache.Publish(identity, source);
        await Assert
            .That(published.IsSuccess)
            .IsTrue()
            .Because(published.Error ?? "publish should succeed");
        var entry = cache.GetEntryPath(identity);
        using var active = CacheEntryLease.Acquire(
            workspace.FileSystem,
            cache.GetLocation(PackContentCacheProvider.Git),
            entry
        );
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            cache.Invalidate(identity, cancellationToken: cancelled.Token)
        );

        await Assert.That(Directory.Exists(entry)).IsTrue();
    }

    [Test]
    public async Task Invalidate_WhenIdentityMetadataDoesNotMatch_LeavesEntryUntouched()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var stored = CreateIdentity();
        await Assert.That(cache.Publish(stored, source).IsSuccess).IsTrue();
        var other = stored with { ImmutableRevision = new string('f', 40) };

        var invalidated = cache.Invalidate(other);

        await Assert.That(invalidated.IsSuccess).IsTrue();
        await Assert.That(invalidated.Value).IsFalse();
        await Assert.That(Directory.Exists(cache.GetEntryPath(stored))).IsTrue();
    }

    [Test]
    public async Task Publish_WhenExistingEntryIsLink_FailsWithoutTouchingTarget()
    {
        var fileSystem = new MockFileSystem();
        var settings = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "settings");
        var source = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "source");
        fileSystem.AddFile(fileSystem.Path.Combine(source, "pack.yml"), "safe");
        var cache = new PackContentCache(fileSystem, settings);
        var identity = CreateIdentity();
        var entry = cache.GetEntryPath(identity);
        fileSystem.AddDirectory(entry);
        fileSystem.File.SetAttributes(
            entry,
            FileAttributes.Directory | FileAttributes.ReparsePoint
        );

        var published = cache.Publish(identity, source);

        await Assert.That(published.IsSuccess).IsFalse();
        await Assert.That(fileSystem.Directory.Exists(entry)).IsTrue();
    }

    [Test]
    public async Task Cleanup_WhenPublishedEntryIsInactive_RemovesOwnedEntryOnly()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var unrelated = Path.Combine(cache.GetRoot(PackContentCacheProvider.Git), "keep.txt");
        await File.WriteAllTextAsync(unrelated, "keep");
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        var inventoryService = new CacheInventoryService(workspace.FileSystem);
        var inventory = inventoryService.InspectLocations([location]);
        var cleanup = CreateCleanup(workspace.FileSystem, inventoryService);

        var result = cleanup.Remove(CacheInventoryService.Select(inventory));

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
        EnsurePrivateRoot(cache, workspace);
        Directory.CreateDirectory(entry);
        await File.WriteAllTextAsync(Path.Combine(entry, "unexpected.txt"), "corrupt");
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        var inventoryService = new CacheInventoryService(workspace.FileSystem);
        var inventory = inventoryService.InspectLocations([location]);

        var result = CreateCleanup(workspace.FileSystem, inventoryService)
            .Remove(CacheInventoryService.Select(inventory));

        await Assert.That(result.RemovedEntries).HasSingleItem();
        await Assert.That(Directory.Exists(entry)).IsFalse();
    }

    [Test]
    public async Task Cleanup_WhenRecognizedEntryExceedsInventoryLimit_KeepsTombstoneAndRemovesIt()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);
        var entry = cache.GetEntryPath(CreateIdentity());
        EnsurePrivateRoot(cache, workspace);
        Directory.CreateDirectory(entry);
        await File.WriteAllTextAsync(Path.Combine(entry, "oversized.bin"), "123");
        var limits = ResourceLimits.Default with { OciExpandedBytes = 2, PackSnapshotBytes = 2 };
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        var inventoryService = new CacheInventoryService(
            workspace.FileSystem,
            resourceLimits: limits
        );
        var inventory = inventoryService.InspectLocations([location]);
        var inspected = inventory.Locations.Single().Entries.Single();

        var result = CreateCleanup(workspace.FileSystem, inventoryService)
            .Remove(CacheInventoryService.Select(inventory));

        await Assert
            .That(inspected.PackContentInspection!.ValidationState)
            .IsEqualTo(PackContentCacheValidationState.ResourceLimit);
        await Assert.That(result.RemovedEntries).HasSingleItem();
        await Assert.That(result.Failures).IsEmpty();
    }

    [Test]
    public async Task Cleanup_WhenPublishedEntryIsActive_SkipsIt()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        using var lease = CacheEntryLease.Acquire(
            workspace.FileSystem,
            location,
            cache.GetEntryPath(identity)
        );

        var inventory = new CacheInventoryService(workspace.FileSystem).InspectLocations([
            location,
        ]);
        var selection = CacheInventoryService.Select(inventory);

        await Assert.That(selection.ActiveEntryCount).IsEqualTo(1);
        await Assert.That(selection.Entries).IsEmpty();
        await Assert.That(Directory.Exists(cache.GetEntryPath(identity))).IsTrue();
    }

    [Test]
    public async Task Cleanup_WhenStageIsActive_SkipsItUntilLeaseIsReleased()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);
        var location = cache.GetLocation(PackContentCacheProvider.Git);
        EnsurePrivateRoot(cache, workspace);
        var stage = Path.Combine(location.Root, $".stage-{new string('a', 32)}");
        Directory.CreateDirectory(stage);
        using var lease = CacheEntryLease.Acquire(workspace.FileSystem, location, stage);
        var inventory = new CacheInventoryService(workspace.FileSystem).InspectLocations([
            location,
        ]);
        var entry = inventory.Locations.Single().Entries.Single();

        var selection = CacheInventoryService.Select(inventory);

        await Assert.That(entry.IsActive).IsTrue();
        await Assert
            .That(entry.PackContentInspection!.ValidationState)
            .IsEqualTo(PackContentCacheValidationState.Stage);
        await Assert.That(selection.ActiveEntryCount).IsEqualTo(1);
        await Assert.That(selection.Entries).IsEmpty();
        await Assert.That(Directory.Exists(stage)).IsTrue();
    }

    [Test]
    public async Task Cleanup_WhenCandidateBelongsToAnotherRoot_RefusesDeletion()
    {
        using var workspace = new TestWorkspace();
        var cache = CreateCache(workspace);
        var gitLocation = cache.GetLocation(PackContentCacheProvider.Git);
        var ociLocation = cache.GetLocation(PackContentCacheProvider.Oci);
        EnsurePrivateRoot(cache, workspace, PackContentCacheProvider.Git);
        EnsurePrivateRoot(cache, workspace, PackContentCacheProvider.Oci);
        var outside = Path.Combine(ociLocation.Root, new string('c', 64));
        Directory.CreateDirectory(outside);
        var inventoryService = new CacheInventoryService(workspace.FileSystem);
        var preview = new CacheEntry(
            gitLocation,
            outside,
            SizeBytes: 0,
            DateTimeOffset.UtcNow,
            TimeSpan.Zero,
            IsActive: false
        );

        var result = CreateCleanup(workspace.FileSystem, inventoryService)
            .Remove(new([preview], 0));

        await Assert.That(result.Failures).HasSingleItem();
        await Assert.That(Directory.Exists(outside)).IsTrue();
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
        EnsurePrivateRoot(cache, workspace);
        Directory.CreateDirectory(cache.GetEntryPath(CreateIdentity()));
        Directory.CreateDirectory(Path.Combine(location.Root, $".stage-{new string('a', 32)}"));

        var inventory = inventoryService.InspectLocations([location]);

        await Assert.That(inventory.Locations.Single().Entries.Count).IsEqualTo(2);
        await Assert.That(inventory.Locations.Single().UnmanagedCount).IsEqualTo(0);
        await Assert
            .That(
                inventory
                    .Locations.Single()
                    .Entries.All(entry => entry.PackContentInspection is not null)
            )
            .IsTrue();
    }

    [Test]
    public async Task InventoryAndOutput_ReportPackStateWithoutExposingNormalizedIdentity()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();
        var metadataPath = Path.Combine(
            cache.GetEntryPath(identity),
            PackContentCache.MetadataFileName
        );
        var metadata = await File.ReadAllTextAsync(metadataPath);
        await File.WriteAllTextAsync(
            metadataPath,
            metadata.Replace(
                identity.NormalizedIdentity,
                "git:https://user:secret@example.test/private",
                StringComparison.Ordinal
            )
        );
        var inventory = new CacheInventoryService(workspace.FileSystem).InspectLocations([
            cache.GetLocation(PackContentCacheProvider.Git),
        ]);
        var console = new SpectreTestConsole();
        console.Profile.Width = 500;

        new CacheCommandOutput(new CliConsole(console, CliLogLevel.Info)).WriteInventory(inventory);

        var entry = inventory.Locations.Single().Entries.Single();
        await Assert
            .That(entry.PackContentInspection!.Provider)
            .IsEqualTo(PackContentCacheProvider.Git);
        await Assert
            .That(entry.PackContentInspection.ValidationState)
            .IsEqualTo(PackContentCacheValidationState.Corrupt);
        await Assert.That(console.Output).Contains("provider=Git");
        await Assert.That(console.Output).Contains("validation=corrupt");
        await Assert.That(console.Output).DoesNotContain("secret");
    }

    [Test]
    public async Task Inventory_WhenEntryIsValid_ReportsFormatAndImmutableIdentityClass()
    {
        using var workspace = new TestWorkspace();
        var source = await CreateValidSourceAsync(workspace);
        var cache = CreateCache(workspace);
        var identity = CreateIdentity();
        await Assert.That(cache.Publish(identity, source).IsSuccess).IsTrue();

        var entry = new CacheInventoryService(workspace.FileSystem)
            .InspectLocations([cache.GetLocation(PackContentCacheProvider.Git)])
            .Locations.Single()
            .Entries.Single();

        await Assert.That(entry.PackContentInspection!.FormatVersion).IsEqualTo(1);
        await Assert.That(entry.PackContentInspection.Identity).StartsWith("commit:");
        await Assert
            .That(entry.PackContentInspection.ValidationState)
            .IsEqualTo(PackContentCacheValidationState.Valid);
    }

    private static PackContentCache CreateCache(TestWorkspace workspace) =>
        new(workspace.FileSystem, workspace.UserSettingsStore.SettingsDirectory);

    private static CacheCleanupService CreateCleanup(
        System.IO.Abstractions.IFileSystem fileSystem,
        CacheInventoryService inventoryService
    ) =>
        new(
            fileSystem,
            inventoryService,
            new CacheEntryRemover(fileSystem, new OperationSnapshotSecurity())
        );

    private static PackContentCacheIdentity CreateIdentity(string? normalizedIdentity = null) =>
        new(
            PackContentCacheProvider.Git,
            normalizedIdentity ?? "git:https://example.test/repo",
            new string('a', 40),
            ".",
            new string('b', 64)
        );

    private static PackContentCacheIdentity CreateOciIdentity()
    {
        var manifest = $"sha256:{new string('c', 64)}";
        return new(
            PackContentCacheProvider.Oci,
            "https://registry.example.test/team/repository",
            manifest,
            "demo",
            OciManifestDigest: manifest,
            OciMetadataDigest: $"sha256:{new string('d', 64)}",
            OciContentLayerDigest: $"sha256:{new string('e', 64)}"
        );
    }

    private static async Task<string> CreateValidSourceAsync(
        TestWorkspace workspace,
        string contents = "safe"
    )
    {
        var source = Path.Combine(workspace.Path, $"source-{Guid.NewGuid():N}");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "pack.yml"), contents);
        return source;
    }

    private static void EnsurePrivateRoot(
        PackContentCache cache,
        TestWorkspace workspace,
        PackContentCacheProvider provider = PackContentCacheProvider.Git
    )
    {
        var error = UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory,
            cache.GetRoot(provider)
        );
        if (error is not null)
        {
            throw new InvalidOperationException(error);
        }
    }
}
