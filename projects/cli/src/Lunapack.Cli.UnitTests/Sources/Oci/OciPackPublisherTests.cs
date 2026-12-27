using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text.Json;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Packs.Validation;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Oci;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Sources.Oci;

[NotInParallel]
public sealed partial class OciPackPublisherTests
{
    private static readonly string _projectDirectory = OperatingSystem.IsWindows()
        ? @"C:\project"
        : "/project";
    private static readonly string _packDirectory = OperatingSystem.IsWindows()
        ? @"C:\project\checkout"
        : "/project/checkout";

    [Test]
    [Arguments(false, "List OCI tags")]
    [Arguments(true, "Read OCI manifest")]
    public async Task Discovery_WhenFailurePrecedesSuccessfulRelease_ReportsFailurePhase(
        bool failManifest,
        string expectedPhase
    )
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        var source = CreateSource();
        await PublishPackVersionAsync(fileSystem, registry, source, "1.0.0");
        registry.SeedManifest("team/packs/aaa", "1.0.0", "sha256:missing");
        registry.FindTagListFailure = repository =>
            !failManifest && repository.EndsWith("/aaa", StringComparison.Ordinal)
                ? new(OciRegistryFailureKind.AuthorizationDenied, "denied")
                : null;
        registry.FindFetchFailure = (repository, _) =>
            failManifest && repository.EndsWith("/aaa", StringComparison.Ordinal)
                ? new(OciRegistryFailureKind.AuthorizationDenied, "denied")
                : null;
        using var output = new StringWriter();
        using var progress = new SourceProgressReporter(output, TimeProvider.System);
        var console = new CliConsole(
            TestConsole.CreateAnsiConsole(),
            CliLogLevel.Info,
            sourceProgress: progress
        );
        using var packSource = new OciPackSource(
            fileSystem,
            console,
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );

        var result = await packSource.BrowseForUpdatesAsync(
            _projectDirectory,
            source,
            0,
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["backend"] = null },
            requireComplete: true
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("discovery is incomplete");
        await Assert
            .That(output.ToString())
            .Contains($"Source private: {expectedPhase} did not complete.");
    }

    [Test]
    public async Task Discovery_WhenFailedTagPrecedesSuccessfulTag_ReportsManifestPhase()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        var source = CreateSource();
        await PublishPackVersionAsync(fileSystem, registry, source, "1.0.0");
        registry.SeedManifest("team/packs/backend", "2.0.0", "sha256:missing");
        registry.FindFetchFailure = (_, reference) =>
            string.Equals(reference, "2.0.0", StringComparison.Ordinal)
                ? new(OciRegistryFailureKind.AuthorizationDenied, "denied")
                : null;
        using var output = new StringWriter();
        using var progress = new SourceProgressReporter(output, TimeProvider.System);
        var console = new CliConsole(
            TestConsole.CreateAnsiConsole(),
            CliLogLevel.Info,
            sourceProgress: progress
        );
        using var packSource = new OciPackSource(
            fileSystem,
            console,
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );

        var result = await packSource.BrowseForUpdatesAsync(
            _projectDirectory,
            source,
            0,
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["backend"] = null },
            requireComplete: true
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(output.ToString())
            .Contains("Source private: Read OCI manifest did not complete.");
    }

    [Test]
    public async Task Discovery_WhenCatalogDeniedAndDirectLookupSucceeds_ReportsCatalogPhase()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        var source = CreateSource();
        await PublishPackVersionAsync(fileSystem, registry, source, "1.0.0");
        registry.DenyRepositoryEnumeration = true;
        using var output = new StringWriter();
        using var progress = new SourceProgressReporter(output, TimeProvider.System);
        var console = new CliConsole(
            TestConsole.CreateAnsiConsole(),
            CliLogLevel.Info,
            sourceProgress: progress
        );
        using var packSource = new OciPackSource(
            fileSystem,
            console,
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );

        var result = await packSource.BrowseForUpdatesAsync(
            _projectDirectory,
            source,
            0,
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["backend"] = null },
            requireComplete: true
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(output.ToString())
            .Contains("Source private: List OCI repositories did not complete.");
    }

    [Test]
    public async Task OciSource_WhenProviderIsSlow_ReportsPublishingDiscoveryAndDownload()
    {
        var fileSystem = CreateFileSystem();
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var console = new CliConsole(
            TestConsole.CreateAnsiConsole(),
            CliLogLevel.Info,
            sourceProgress: progress
        );
        var registry = new FakeOciRegistryClient
        {
            ReturnPublishedRepositories = true,
            FindBlobPushFailure = _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(2));
                return null;
            },
            FindTagListFailure = _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(2));
                return null;
            },
            BeforeFetchBlob = () => clock.Advance(TimeSpan.FromSeconds(1)),
        };
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator, console: console);
        var source = CreateSource();
        var published = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        using var packSource = new OciPackSource(
            fileSystem,
            console,
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        var catalog = await packSource.BrowseAsync(_projectDirectory, source, sourceOrder: 0);

        await Assert.That(published.IsSuccess).IsTrue().Because(published.Error ?? string.Empty);
        await Assert.That(catalog.RequireValue().Count).IsEqualTo(1);
        await Assert
            .That(output.ToString())
            .Contains("Source private: Upload OCI publication (2s; 0/3)");
        await Assert
            .That(output.ToString())
            .Contains("Source private: Upload OCI publication (3s; 1/3)");
        await Assert.That(output.ToString()).Contains("Source private: List OCI tags (2s)");
        await Assert
            .That(output.ToString())
            .Contains("Source private: Download OCI content (3s; 0/1)");
        await Assert.That(output.ToString()).DoesNotContain("registry.example.test");
    }

    [Test]
    public async Task FetchReleaseAsync_WhenCacheHits_ReusesValidatedPackContent()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);
        var source = CreateSource();
        var publication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        var artifact = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        var cache = new PackContentCache(
            fileSystem,
            fileSystem.Path.Combine(_projectDirectory, "profile")
        );
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: cache
        );

        var first = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "first"),
            publication.RequireValue().ManifestDigest,
            artifact.Content.Digest
        );
        var firstBlobFetches = registry.FetchedBlobCount;
        var firstManifestRequests = registry.RequestCalls;
        var second = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "second"),
            publication.RequireValue().ManifestDigest,
            artifact.Content.Digest
        );

        await Assert
            .That(publication.IsSuccess)
            .IsTrue()
            .Because(publication.Error ?? string.Empty);
        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        await Assert.That(second.IsSuccess).IsTrue().Because(second.Error ?? string.Empty);
        await Assert.That(firstBlobFetches).IsEqualTo(2);
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(firstBlobFetches);
        await Assert.That(registry.RequestCalls).IsEqualTo(firstManifestRequests + 1);
        await Assert.That(second.Value.RequireNotNull().Manifest.Id).IsEqualTo("backend");
    }

    [Test]
    public async Task FetchReleaseAsync_WhenCachedEntryIsCorrupt_RefetchesAndRepairs()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);
        var source = CreateSource();
        var publication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        await Assert
            .That(publication.IsSuccess)
            .IsTrue()
            .Because(publication.Error ?? string.Empty);
        var artifact = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        var cache = new PackContentCache(
            fileSystem,
            fileSystem.Path.Combine(_projectDirectory, "profile")
        );
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: cache
        );
        var first = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "first-corrupt"),
            publication.RequireValue().ManifestDigest,
            artifact.Content.Digest
        );
        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        var entry = fileSystem
            .Directory.EnumerateDirectories(cache.GetRoot(PackContentCacheProvider.Oci))
            .Single();
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(entry, "content", PackManifestStore.FileName),
            "id: tampered\nversion: 1.0.0\nauthor: Test Author\nlicense: MIT\n"
        );
        var fetchCountBeforeRepair = registry.FetchedBlobCount;

        var repaired = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "second-corrupt"),
            publication.RequireValue().ManifestDigest,
            artifact.Content.Digest
        );

        await Assert.That(repaired.IsSuccess).IsTrue().Because(repaired.Error ?? string.Empty);
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(fetchCountBeforeRepair + 2);
        await Assert.That(repaired.Value.RequireNotNull().Manifest.Id).IsEqualTo("backend");
    }

    [Test]
    public async Task FetchReleaseAsync_WhenSourceAliasIsEquivalent_SharesCachedRelease()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);
        var source = CreateSource();
        var publication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        var cache = new PackContentCache(
            fileSystem,
            fileSystem.Path.Combine(_projectDirectory, "profile")
        );
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: cache
        );
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        var alias = source with { Url = "https://REGISTRY.EXAMPLE.TEST/", Path = "team/packs/" };
        var first = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "canonical-source")
        );
        var fetchCountAfterMiss = registry.FetchedBlobCount;

        var second = await packSource.FetchReleaseAsync(
            _projectDirectory,
            alias,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "aliased-source")
        );

        await Assert.That(publication.IsSuccess).IsTrue();
        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        await Assert.That(second.IsSuccess).IsTrue().Because(second.Error ?? string.Empty);
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(fetchCountAfterMiss);
        await Assert
            .That(second.Value.RequireNotNull().Provenance.RegistryUrl)
            .IsEqualTo("https://registry.example.test");
    }

    [Test]
    public async Task FetchReleaseAsync_WhenTagMoves_DoesNotReuseOldCachedRelease()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);
        var source = CreateSource();
        var firstPublication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        var firstArtifact = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: CreatePackContentCache(fileSystem)
        );
        var first = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "before-move")
        );
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(_packDirectory, "README.md"),
            "Updated backend pack."
        );
        registry.RemoveTag(repository, "1.0.0");
        var movedPublication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        var fetchCountBeforeMove = registry.FetchedBlobCount;

        var moved = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "after-move")
        );
        var fetchCountAfterMove = registry.FetchedBlobCount;
        var pinned = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "pinned-before-move"),
            firstPublication.RequireValue().ManifestDigest,
            firstArtifact.Content.Digest
        );

        await Assert.That(firstPublication.IsSuccess).IsTrue();
        await Assert.That(movedPublication.IsSuccess).IsTrue();
        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        await Assert.That(moved.IsSuccess).IsTrue().Because(moved.Error ?? string.Empty);
        await Assert.That(pinned.IsSuccess).IsTrue().Because(pinned.Error ?? string.Empty);
        await Assert
            .That(movedPublication.RequireValue().ManifestDigest)
            .IsNotEqualTo(firstPublication.RequireValue().ManifestDigest);
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(fetchCountAfterMove);
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(fetchCountBeforeMove + 2);
        await Assert
            .That(ReadReleaseFile(fileSystem, moved.Value.RequireNotNull(), "README.md"))
            .IsEqualTo("Updated backend pack.");
        await Assert
            .That(ReadReleaseFile(fileSystem, pinned.Value.RequireNotNull(), "README.md"))
            .IsEqualTo("Private backend pack.");
    }

    [Test]
    public async Task FetchReleaseAsync_WhenCacheHitIsCanceled_PropagatesCancellation()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publication = await CreatePublisher(fileSystem, registry, coordinator)
            .PublishAsync(
                _projectDirectory,
                _packDirectory,
                CreateSource(),
                CancellationToken.None
            );
        var source = CreateSource();
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        var cache = new PackContentCache(
            fileSystem,
            fileSystem.Path.Combine(_projectDirectory, "profile")
        );
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: cache
        );
        var first = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "before-cancel")
        );
        await Assert.That(publication.IsSuccess).IsTrue();
        await Assert.That(first.IsSuccess).IsTrue();
        var fetchesBeforeCancel = registry.FetchedBlobCount;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceled = false;

        try
        {
            await packSource.FetchReleaseAsync(
                _projectDirectory,
                source,
                repository,
                "backend",
                "1.0.0",
                fileSystem.Path.Combine(_projectDirectory, "cancelled-cache-hit"),
                cancellationToken: cancellation.Token
            );
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        await Assert.That(canceled).IsTrue();
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(fetchesBeforeCancel);
    }

    [Test]
    public async Task FetchReleaseAsync_WhenOnlineDigestIsUnavailable_DoesNotUseCachedRelease()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publication = await CreatePublisher(fileSystem, registry, coordinator)
            .PublishAsync(
                _projectDirectory,
                _packDirectory,
                CreateSource(),
                CancellationToken.None
            );
        var source = CreateSource();
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        var cache = new PackContentCache(
            fileSystem,
            fileSystem.Path.Combine(_projectDirectory, "profile")
        );
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: cache
        );
        var first = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "available-online")
        );
        var fetchesBeforeFailure = registry.FetchedBlobCount;
        var missingDigest = $"sha256:{new string('0', 64)}";

        var unavailable = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "unavailable-online"),
            missingDigest,
            missingDigest
        );

        await Assert.That(publication.IsSuccess).IsTrue();
        await Assert.That(first.IsSuccess).IsTrue();
        await Assert.That(unavailable.IsSuccess).IsFalse();
        await Assert.That(unavailable.Error).Contains("not found");
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(fetchesBeforeFailure);
    }

    [Test]
    [Arguments("metadata")]
    [Arguments("content")]
    public async Task FetchReleaseAsync_WhenBlobIsSubstituted_RejectsDigestMismatch(string blobType)
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publication = await CreatePublisher(fileSystem, registry, coordinator)
            .PublishAsync(
                _projectDirectory,
                _packDirectory,
                CreateSource(),
                CancellationToken.None
            );
        var artifact = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        var source = CreateSource();
        var repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue();
        var cache = new PackContentCache(
            fileSystem,
            fileSystem.Path.Combine(_projectDirectory, "profile")
        );
        var substitutedDigest = string.Equals(blobType, "metadata", StringComparison.Ordinal)
            ? artifact.Config.Digest
            : artifact.Content.Digest;
        registry.SubstituteBlob(repository, substitutedDigest, [1, 2, 3, 4]);
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            packContentCache: cache
        );

        var result = await packSource.FetchReleaseAsync(
            _projectDirectory,
            source,
            repository,
            "backend",
            "1.0.0",
            fileSystem.Path.Combine(_projectDirectory, "substituted-metadata")
        );

        await Assert.That(publication.IsSuccess).IsTrue();
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.Error)
            .Contains(
                string.Equals(blobType, "metadata", StringComparison.Ordinal)
                    ? "metadata digest"
                    : "ZIP digest"
            );
    }

    [Test]
    public async Task ValidateAsync_WhenExactPackExistsInOciSource_ReturnsValidCandidate()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        var source = CreateSource();
        var provenance = await PublishPackVersionAsync(fileSystem, registry, source, "1.0.0");
        var stateStore = new ProjectStateStore(fileSystem);
        var saved = await stateStore.SaveAsync(
            _projectDirectory,
            CreateOciProjectState(source, provenance)
        );
        using var packSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        using var catalog = new PackCatalog(
            fileSystem,
            TestConsole.Create(),
            ociPackSource: packSource,
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        var service = new PackValidationService(
            fileSystem,
            stateStore,
            new LocalPackDiscovery(fileSystem, TestConsole.Create()),
            catalog,
            new PackRenameValidator(new PackReleaseHistory(new StubGitProcessRunner()))
        );

        var result = await service.ValidateAsync(_projectDirectory, "backend", "1.0.0");

        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert.That(result.RequireValue().IsValid).IsTrue();
    }

    [Test]
    public async Task PublishAsync_WhenPackIsValid_PublishesAndVerifiesImmutableRelease()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);
        var source = CreateSource();

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        var publication = result.Value.RequireNotNull();
        await Assert.That(publication.PackId).IsEqualTo("backend");
        await Assert.That(publication.Version).IsEqualTo("1.0.0");
        await Assert
            .That(publication.Reference)
            .IsEqualTo("registry.example.test/team/packs/backend:1.0.0");
        await Assert
            .That(publication.ManifestDigest)
            .IsEqualTo(registry.ManifestDescriptor?.Digest);
        await Assert.That(registry.PushedBlobCount).IsEqualTo(2);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(1);
        await Assert
            .That(
                fileSystem.File.Exists(
                    fileSystem.Path.Combine(
                        _projectDirectory,
                        ProjectStateStore.ConfigurationFileName
                    )
                )
            )
            .IsFalse();
        await Assert.That(GetOciTemporaryDirectories(fileSystem)).IsEmpty();
    }

    [Test]
    public async Task PublishAsync_WhenEffectiveFileLimitIsLower_RejectsBeforeRegistryUpload()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            ResourceLimits.Default with
            {
                FilesPerPack = 1,
            },
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(registry.PushedBlobCount).IsEqualTo(0);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(0);
    }

    [Test]
    public async Task Scenario_Publish_WhenGitMetadataIsAvailable_AddsSanitizedSourceAnnotations()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(
            fileSystem,
            registry,
            coordinator,
            new PackSourceMetadataGitProcessRunner()
        );

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );
        using var manifest = JsonDocument.Parse(registry.ManifestContent!);
        var annotations = manifest.RootElement.GetProperty("annotations");

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert
            .That(annotations.GetProperty("org.opencontainers.image.source").GetString())
            .IsEqualTo("https://github.com/lunarisdigitalsolutions/private-packs.git");
        await Assert
            .That(annotations.GetProperty("org.opencontainers.image.revision").GetString())
            .IsEqualTo("abcdef0123456789abcdef0123456789abcdef01");
        await Assert.That(manifest.RootElement.GetRawText()).DoesNotContain("secret-sentinel");
    }

    [Test]
    public async Task Scenario_ResolveLockedOci_DoesNotReturnDisposedWorkspacePaths()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var publisherCoordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, publisherCoordinator);
        var source = CreateSource();
        var publication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        var manifest = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        var provenance = new OciSourceProvenance
        {
            RegistryUrl = source.Url,
            Repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue(),
            Tag = OciRepositoryTagMapper.CreateTag("1.0.0").RequireValue(),
            ManifestDigest = registry.ManifestDescriptor!.Digest,
            ContentDigest = manifest.Content.Digest,
            ContentSize = manifest.Content.Size,
        };
        using var ociPackSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null)
        );
        using var catalog = new PackCatalog(
            fileSystem,
            TestConsole.Create(),
            ociPackSource: ociPackSource,
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        var lockedPack = new ProjectLockFile.ResolvedPack
        {
            Id = "backend",
            Version = "1.0.0",
            PackPath = "backend",
            SourceIdentity = ConfiguredSourceIdentity.Create(source),
            SourceName = source.Name,
            OciSource = provenance,
        };

        var resolved = await catalog.ResolveLockedOciAsync(
            _projectDirectory,
            new ProjectConfiguration { Sources = [source] },
            lockedPack
        );
        var exhaustedBudget = new CatalogManifestBudget(ResourceLimits.Default);
        exhaustedBudget.Observe(CatalogManifestBudget.MaximumManifestBytes);
        var overBudget = await catalog.ResolveLockedOciAsync(
            _projectDirectory,
            new ProjectConfiguration { Sources = [source] },
            lockedPack,
            workBudget: exhaustedBudget
        );

        await Assert.That(publication.IsSuccess).IsTrue();
        await Assert.That(resolved.IsSuccess).IsTrue().Because(resolved.Error ?? string.Empty);
        await Assert.That(resolved.RequireValue().SourcePath).IsEmpty();
        await Assert.That(resolved.RequireValue().PackDirectory).IsEmpty();
        await Assert.That(overBudget.IsSuccess).IsFalse();
        await Assert
            .That(overBudget.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(GetOciTemporaryDirectories(fileSystem)).IsEmpty();
    }

    [Test]
    public async Task ResolveLockedOci_WhenDownloadExceedsEffectiveLimit_StopsBeforeContentFetch()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var publisherCoordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, publisherCoordinator);
        var source = CreateSource();
        var publication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        var manifest = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        var provenance = new OciSourceProvenance
        {
            RegistryUrl = source.Url,
            Repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue(),
            Tag = OciRepositoryTagMapper.CreateTag("1.0.0").RequireValue(),
            ManifestDigest = registry.ManifestDescriptor!.Digest,
            ContentDigest = manifest.Content.Digest,
            ContentSize = manifest.Content.Size,
        };
        using var ociPackSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null)
        );
        using var catalog = new PackCatalog(
            fileSystem,
            TestConsole.Create(),
            ociPackSource: ociPackSource,
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        var lockedPack = new ProjectLockFile.ResolvedPack
        {
            Id = "backend",
            Version = "1.0.0",
            PackPath = "backend",
            SourceIdentity = ConfiguredSourceIdentity.Create(source),
            SourceName = source.Name,
            OciSource = provenance,
        };
        var resourceLimits = ResourceLimits.Default with
        {
            OciDownloadBytes = manifest.Content.Size - 1,
        };

        var resolved = await catalog.ResolveLockedOciAsync(
            _projectDirectory,
            new ProjectConfiguration { Sources = [source] },
            lockedPack,
            resourceLimits: resourceLimits
        );

        await Assert.That(publication.IsSuccess).IsTrue();
        await Assert.That(resolved.IsSuccess).IsFalse();
        await Assert
            .That(resolved.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert
            .That(resolved.Error)
            .Contains($"at least {manifest.Content.Size} bytes declared");
        await Assert.That(registry.FetchedBlobCount).IsEqualTo(0);
        await Assert.That(GetOciTemporaryDirectories(fileSystem)).IsEmpty();
    }

    [Test]
    public async Task Scenario_BrowseAndResolve_WhenOciSourceIsIgnored_SkipsRegistryAndCredentials()
    {
        using var workspace = new TestWorkspace();
        var fileSystem = workspace.FileSystem;
        var projectDirectory = workspace.Path;
        var source = CreateSource();
        var registry = new FakeOciRegistryClient();
        var store = new FakeCredentialStore();
        var prompt = new FakeCredentialPrompt(null);
        var settingsStore = new UserSettingsStore(
            fileSystem,
            fileSystem.Path.Combine(projectDirectory, "profile")
        );
        var projectKey = settingsStore.GetProjectKey(projectDirectory).RequireValue();
        var sourceIgnoreStore = new SourceIgnoreStore(fileSystem, settingsStore.SettingsDirectory);
        var savedSettings = await sourceIgnoreStore.SaveAsync(
            new SourceIgnoreSettings
            {
                Projects = { [projectKey] = [ConfiguredSourceIdentity.Create(source)] },
            }
        );
        using var ociPackSource = new OciPackSource(
            fileSystem,
            TestConsole.Create(),
            registry,
            store,
            prompt
        );
        using var catalog = new PackCatalog(
            fileSystem,
            TestConsole.Create(),
            ociPackSource: ociPackSource,
            configuredSourceIgnoreService: new ConfiguredSourceIgnoreService(
                fileSystem,
                settingsStore
            ),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        var configuration = new ProjectConfiguration { Sources = [source] };

        var browsed = await catalog.BrowseAsync(projectDirectory, configuration);
        var resolved = await catalog.ResolveAsync(
            projectDirectory,
            configuration,
            "backend",
            requestedVersion: null
        );

        await Assert
            .That(savedSettings.IsSuccess)
            .IsTrue()
            .Because(savedSettings.Error ?? string.Empty);
        await Assert.That(browsed.IsSuccess).IsTrue();
        await Assert.That(browsed.RequireValue()).IsEmpty();
        await Assert.That(resolved.IsSuccess).IsFalse();
        await Assert.That(registry.RequestCalls).IsEqualTo(0);
        await Assert.That(store.GetCalls).IsEqualTo(0);
        await Assert.That(prompt.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task GetAvailableAsync_WhenRepositoryEnumerationIsDenied_FailsClosed()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        var source = CreateSource();
        var currentRelease = await PublishPackVersionAsync(fileSystem, registry, source, "1.0.0");
        await PublishPackVersionAsync(fileSystem, registry, source, "1.1.0");
        registry.DenyRepositoryEnumeration = true;

        var stateStore = new ProjectStateStore(fileSystem);
        var stateSaved = await stateStore.SaveAsync(
            _projectDirectory,
            CreateOciProjectState(source, currentRelease)
        );
        var ansiConsole = new Spectre.Console.Testing.TestConsole();
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        using var ociPackSource = new OciPackSource(
            fileSystem,
            console,
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        using var catalog = new PackCatalog(
            fileSystem,
            console,
            ociPackSource: ociPackSource,
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );
        var lifecycle = CreatePackLifecycleService(fileSystem, catalog, stateStore, console);
        var selectionService = new PackUpdateSelectionService(
            catalog,
            stateStore,
            lifecycle,
            TestConsole.Create()
        );

        var availability = await selectionService.GetAvailableAsync(_projectDirectory);

        await Assert.That(stateSaved.IsSuccess).IsTrue().Because(stateSaved.Error ?? string.Empty);
        await Assert
            .That(availability.IsSuccess)
            .IsFalse()
            .Because(availability.Error ?? string.Empty);
        await Assert.That(availability.Error).Contains("discovery is incomplete");
        await Assert.That(ansiConsole.Output).Contains("catalog enumeration");
        await Assert.That(ansiConsole.Output).Contains("incomplete");
    }

    [Test]
    public async Task PublishAsync_WhenReleaseTagAlreadyExists_DoesNotPushAgain()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        registry.SeedManifest("team/packs/backend", "1.0.0", "sha256:existing");
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("already exists");
        await Assert.That(registry.PushedBlobCount).IsEqualTo(0);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(0);
    }

    [Test]
    public async Task PublishAsync_WhenExistingTagMatchesContent_DoesNotOverwriteIt()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var firstPublication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );
        var pushedBlobCount = registry.PushedBlobCount;
        var pushedManifestCount = registry.PushedManifestCount;
        var duplicatePublication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(firstPublication.IsSuccess).IsTrue();
        await Assert.That(duplicatePublication.IsSuccess).IsFalse();
        await Assert.That(duplicatePublication.Error).Contains("already exists");
        await Assert.That(registry.PushedBlobCount).IsEqualTo(pushedBlobCount);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(pushedManifestCount);
    }

    [Test]
    public async Task PublishAsync_WhenConcurrentPublishersRace_ImmutableRegistryRejectsOne()
    {
        var firstFileSystem = CreateFileSystem();
        var secondFileSystem = CreateFileSystem();
        secondFileSystem.File.WriteAllText(
            secondFileSystem.Path.Combine(_packDirectory, "README.md"),
            "A different release payload."
        );
        var registry = new FakeOciRegistryClient
        {
            EnforceImmutableTags = true,
            SynchronizeInitialTagLookups = true,
        };
        using var firstCoordinator = CreateCoordinator();
        using var secondCoordinator = CreateCoordinator();
        var firstPublisher = CreatePublisher(firstFileSystem, registry, firstCoordinator);
        var secondPublisher = CreatePublisher(secondFileSystem, registry, secondCoordinator);

        var results = await Task.WhenAll(
            firstPublisher.PublishAsync(
                _projectDirectory,
                _packDirectory,
                CreateSource(),
                CancellationToken.None
            ),
            secondPublisher.PublishAsync(
                _projectDirectory,
                _packDirectory,
                CreateSource(),
                CancellationToken.None
            )
        );

        await Assert.That(results.Count(result => result.IsSuccess)).IsEqualTo(1);
        await Assert.That(results.Count(result => !result.IsSuccess)).IsEqualTo(1);
        await Assert
            .That(results.Single(result => !result.IsSuccess).Error)
            .Contains("conflicting update");
        await Assert.That(registry.PushedManifestCount).IsEqualTo(1);
        await Assert.That(GetOciTemporaryDirectories(firstFileSystem)).IsEmpty();
        await Assert.That(GetOciTemporaryDirectories(secondFileSystem)).IsEmpty();
    }

    [Test]
    public async Task PublishAsync_WhenExistingTagHasAnotherArtifact_DoesNotOverwriteIt()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient();
        registry.SeedManifest("team/packs/backend", "1.0.0", "sha256:other-artifact");
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("already exists");
        await Assert.That(registry.PushedBlobCount).IsEqualTo(0);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(0);
    }

    [Test]
    public async Task PublishAsync_WhenCompletionDigestDiffers_FailsWithoutSuccess()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient { CompletionDigestOverride = "sha256:different" };
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("different digest");
        await Assert.That(registry.PushedManifestCount).IsEqualTo(1);
        await Assert.That(GetOciTemporaryDirectories(fileSystem)).IsEmpty();
    }

    [Test]
    public async Task PublishAsync_WhenRegistryRequiresAuthentication_ResumesAndPersistsCredential()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient { RequireAuthentication = true };
        var store = new FakeCredentialStore();
        var prompt = new FakeCredentialPrompt(new OciRegistryCredential("publisher", "secret"));
        var ansiConsole = new Spectre.Console.Testing.TestConsole();
        ansiConsole.Profile.Capabilities.Interactive = true;
        using var coordinator = CreateCoordinator(
            store,
            prompt,
            new CliConsole(ansiConsole, CliLogLevel.Info)
        );
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert.That(prompt.Calls).IsEqualTo(1);
        await Assert.That(store.SaveCalls).IsEqualTo(1);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(1);
    }

    [Test]
    public async Task PublishAsync_WhenRegistryDeniesPush_DoesNotPromptOrReportSuccess()
    {
        var fileSystem = CreateFileSystem();
        var registry = new FakeOciRegistryClient { DenyPush = true };
        var prompt = new FakeCredentialPrompt(new OciRegistryCredential("publisher", "secret"));
        using var coordinator = CreateCoordinator(prompt: prompt);
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("denied");
        await Assert.That(prompt.Calls).IsEqualTo(0);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(0);
    }

    [Test]
    public async Task PublishAsync_WhenManifestIsInvalid_FailsBeforeRegistryAccess()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(_packDirectory, PackManifestStore.FileName),
            "id: invalid id\nversion: 1.0.0\nauthor: Test Author\nlicense: MIT\n"
        );
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(registry.PushedBlobCount).IsEqualTo(0);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(0);
    }

    [Test]
    public async Task PublishAsync_WhenManagedSourceHasHighConfidenceFinding_RequiresOverride()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(_packDirectory, PackManifestStore.FileName),
            "id: backend\nversion: 1.0.0\nauthor: Test Author\nlicense: MIT\nmanagedFiles:\n  - source: README.md\n    target: docs/README.md\n"
        );
        fileSystem.File.WriteAllBytes(
            fileSystem.Path.Combine(_packDirectory, "README.md"),
            [0x73, 0x61, 0x66, 0x65, 0x00, 0xE2, 0x80, 0xAE]
        );
        var registry = new FakeOciRegistryClient();
        var ansiConsole = new Spectre.Console.Testing.TestConsole();
        ansiConsole.Profile.Width = 500;
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(
            fileSystem,
            registry,
            coordinator,
            console: new CliConsole(ansiConsole, CliLogLevel.Info)
        );

        var blocked = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(blocked.IsSuccess).IsFalse();
        await Assert.That(blocked.Error).Contains("--allow-hidden-characters");
        await Assert.That(registry.RequestCalls).IsEqualTo(0);
        await Assert.That(registry.PushedBlobCount).IsEqualTo(0);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(0);
        await Assert.That(ansiConsole.Output).Contains("Hidden Unicode in 'README.md'");
        await Assert.That(ansiConsole.Output).Contains("U+202E (high-confidence)");

        var allowed = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            allowHiddenCharacters: true
        );

        await Assert.That(allowed.IsSuccess).IsTrue().Because(allowed.Error ?? string.Empty);
        await Assert.That(registry.PushedBlobCount).IsEqualTo(2);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(1);
    }

    [Test]
    public async Task PublishAsync_WhenManagedSourceHasWarningFinding_Continues()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(_packDirectory, PackManifestStore.FileName),
            "id: backend\nversion: 1.0.0\nauthor: Test Author\nlicense: MIT\nmanagedFiles:\n  - source: README.md\n    target: docs/README.md\n"
        );
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(_packDirectory, "README.md"),
            "safe\u00ADtext"
        );
        var registry = new FakeOciRegistryClient();
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);

        var result = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            CreateSource(),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert.That(registry.PushedManifestCount).IsEqualTo(1);
    }

    private static string ReadReleaseFile(
        MockFileSystem fileSystem,
        OciPackRelease release,
        string relativePath
    ) => fileSystem.File.ReadAllText(fileSystem.Path.Combine(release.PackDirectory, relativePath));

    private static PackContentCache CreatePackContentCache(MockFileSystem fileSystem) =>
        new(fileSystem, fileSystem.Path.Combine(_projectDirectory, "profile"));

    private static OciPackPublisher CreatePublisher(
        MockFileSystem fileSystem,
        FakeOciRegistryClient registry,
        OciSourceCredentialCoordinator coordinator,
        IGitProcessRunner? sourceMetadataRunner = null,
        CliConsole? console = null
    )
    {
        var gitRunner = new StubGitProcessRunner();
        var gitRefResolver = new GitRefResolver(gitRunner);
        var transportPolicy = TestGitTransportPolicy.Create(fileSystem);
        var authoringValidationService = new PackAuthoringValidationService(
            fileSystem,
            new ExternalSourceRequirementPlanner(gitRefResolver, transportPolicy),
            new ExternalSourceMaterializer(
                fileSystem,
                gitRunner,
                gitRefResolver,
                transportPolicy,
                console ?? TestConsole.Create(),
                new NoOpOperationSnapshotSecurity()
            ),
            new PackInstallationPlanner(fileSystem, new PackTemplateRenderer(fileSystem)),
            console ?? TestConsole.Create()
        );
        return new OciPackPublisher(
            fileSystem,
            registry,
            coordinator,
            new PackManifestStore(fileSystem),
            authoringValidationService,
            sourceMetadataRunner ?? new StubGitProcessRunner(),
            new NoOpOperationSnapshotSecurity(),
            console?.SourceProgress
        );
    }

    private static async Task<OciSourceProvenance> PublishPackVersionAsync(
        MockFileSystem fileSystem,
        FakeOciRegistryClient registry,
        ProjectConfiguration.OciSource source,
        string version
    )
    {
        var manifestPath = fileSystem.Path.Combine(_packDirectory, PackManifestStore.FileName);
        fileSystem.File.WriteAllText(
            manifestPath,
            fileSystem
                .File.ReadAllText(manifestPath)
                .Replace("version: 1.0.0", $"version: {version}", StringComparison.Ordinal)
        );
        using var coordinator = CreateCoordinator();
        var publisher = CreatePublisher(fileSystem, registry, coordinator);
        var publication = await publisher.PublishAsync(
            _projectDirectory,
            _packDirectory,
            source,
            CancellationToken.None
        );
        await Assert
            .That(publication.IsSuccess)
            .IsTrue()
            .Because(publication.Error ?? string.Empty);

        var publishedPack = publication.Value.RequireNotNull();
        var artifact = OciPackArtifact.ReadManifest(registry.ManifestContent!).RequireValue();
        return new OciSourceProvenance
        {
            RegistryUrl = source.Url,
            Repository = OciRepositoryTagMapper.CreateRepository(source, "backend").RequireValue(),
            Tag = OciRepositoryTagMapper.CreateTag(version).RequireValue(),
            ManifestDigest = publishedPack.ManifestDigest,
            ContentDigest = artifact.Content.Digest,
            ContentSize = artifact.Content.Size,
        };
    }

    private static ProjectState CreateOciProjectState(
        ProjectConfiguration.OciSource source,
        OciSourceProvenance lockedRelease
    ) =>
        new()
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 1,
                Sources = [source],
                Packs = [new ProjectConfiguration.RequestedPack { Id = "backend" }],
            },
            LockFile = new ProjectLockFile
            {
                SchemaVersion = 1,
                Packs =
                [
                    new ProjectLockFile.ResolvedPack
                    {
                        Id = "backend",
                        Version = "1.0.0",
                        PackPath = ".",
                        SourceName = source.Name,
                        SourceIdentity = ConfiguredSourceIdentity.Create(source),
                        OciSource = lockedRelease,
                    },
                ],
            },
        };

    private static PackLifecycleService CreatePackLifecycleService(
        MockFileSystem fileSystem,
        PackCatalog catalog,
        ProjectStateStore stateStore,
        CliConsole console
    ) =>
        new(
            fileSystem,
            new CompositePackGraphResolver(catalog),
            new PackInstallationPlanner(fileSystem, new PackTemplateRenderer(fileSystem)),
            new PackUpdatePlanner(fileSystem),
            new PackUpdateTransaction(fileSystem, console),
            stateStore,
            console,
            TestGitTransportPolicy.Create(fileSystem),
            new LifecycleHookPolicyStore(fileSystem, @"C:\profile\.lunapack")
        );

    private static OciSourceCredentialCoordinator CreateCoordinator(
        FakeCredentialStore? store = null,
        FakeCredentialPrompt? prompt = null,
        CliConsole? console = null
    )
    {
        var fileSystem = CreateFileSystem();
        return new OciSourceCredentialCoordinator(
            fileSystem,
            store ?? new FakeCredentialStore(),
            prompt ?? new FakeCredentialPrompt(null),
            console ?? TestConsole.Create()
        );
    }

    private static MockFileSystem CreateFileSystem()
    {
        var fileSystem = new MockFileSystem();
        fileSystem.AddDirectory(_projectDirectory);
        fileSystem.AddDirectory(fileSystem.Path.GetTempPath());
        fileSystem.AddDirectory(
            fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "lunapack", "oci")
        );
        fileSystem.AddDirectory(Path.GetTempPath());
        fileSystem.AddFile(
            fileSystem.Path.Combine(_packDirectory, PackManifestStore.FileName),
            new MockFileData("id: backend\nversion: 1.0.0\nauthor: Test Author\nlicense: MIT\n")
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(_packDirectory, "README.md"),
            new MockFileData("Private backend pack.")
        );
        return fileSystem;
    }

    private static ProjectConfiguration.OciSource CreateSource() =>
        new()
        {
            Name = "private",
            Url = "https://registry.example.test",
            Path = "team/packs",
        };

    private static IEnumerable<string> GetOciTemporaryDirectories(MockFileSystem fileSystem)
    {
        var temporaryRoot = fileSystem.Path.Combine(
            fileSystem.Path.GetTempPath(),
            "lunapack",
            "oci"
        );
        return fileSystem.Directory.Exists(temporaryRoot)
            ? fileSystem.Directory.EnumerateDirectories(temporaryRoot)
            : [];
    }

    private sealed class NoOpOperationSnapshotSecurity : IOperationSnapshotSecurity
    {
        public void ApplyDirectory(string path) { }

        public Stream CreateFile(IFileSystem fileSystem, string path) =>
            fileSystem.File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public void MakeReadOnly(IFileSystem fileSystem, string root) { }

        public void PrepareForDelete(IFileSystem fileSystem, string root) { }
    }

    private sealed class FakeCredentialStore : ISourceCredentialStore
    {
        public int GetCalls { get; private set; }

        public int SaveCalls { get; private set; }

        public ManifestOperationResult<OciRegistryCredential?> Get(string key)
        {
            GetCalls++;
            return ManifestOperationResult<OciRegistryCredential?>.Success(null);
        }

        public ManifestOperationResult<bool> Remove(string key) =>
            ManifestOperationResult<bool>.Success(true);

        public ManifestOperationResult<bool> Save(string key, OciRegistryCredential credential)
        {
            SaveCalls++;
            return ManifestOperationResult<bool>.Success(true);
        }
    }

    private sealed class FakeCredentialPrompt(OciRegistryCredential? credential)
        : IOciCredentialPrompt
    {
        public int Calls { get; private set; }

        public ManifestOperationResult<OciRegistryCredential?> Prompt(
            ProjectConfiguration.OciSource source
        )
        {
            Calls++;
            return ManifestOperationResult<OciRegistryCredential?>.Success(credential);
        }
    }

    private sealed class PackSourceMetadataGitProcessRunner : IGitProcessRunner
    {
        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            var output = arguments.Contains("remote", StringComparer.Ordinal)
                ? "https://publisher:secret-sentinel@github.com/lunarisdigitalsolutions/private-packs.git?token=secret-sentinel"
                : "ABCDEF0123456789ABCDEF0123456789ABCDEF01";
            return Task.FromResult(
                ManifestOperationResult<GitProcessOutput>.Success(
                    new GitProcessOutput(output, string.Empty)
                )
            );
        }
    }

    private sealed class FakeOciRegistryClient : IOciRegistryClient
    {
        private readonly Lock _stateLock = new();
        private readonly TaskCompletionSource<bool> _initialTagLookups = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private readonly TaskCompletionSource<bool> _initialTagLookupReads = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        private int _initialTagLookupCount;
        private int _initialTagLookupReadCount;
        private readonly Dictionary<string, OciRegistryDescriptor> _manifests = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, OciRegistryManifest> _publishedManifests = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, OciRegistryManifest> _publishedManifestsByDigest = new(
            StringComparer.Ordinal
        );
        private readonly string _tag = "1.0.0";

        public bool RequireAuthentication { get; init; }

        public bool DenyRepositoryEnumeration { get; set; }

        public bool ReturnPublishedRepositories { get; init; }

        public bool DenyPush { get; init; }

        public bool EnforceImmutableTags { get; init; }

        public bool SynchronizeInitialTagLookups { get; init; }

        public string? CompletionDigestOverride { get; init; }

        public Func<string, string, OciRegistryFailure?>? FindFetchFailure { get; set; }

        public Func<string, string, OciRegistryFailure?>? FindPushFailure { get; set; }

        public Func<string, OciRegistryFailure?>? FindBlobPushFailure { get; set; }

        public Func<string, OciRegistryFailure?>? FindBlobFetchFailure { get; set; }

        public Func<string, OciRegistryFailure?>? FindTagListFailure { get; set; }

        public Action? BeforeFetchBlob { get; set; }

        public Action? BeforeFetchManifest { get; set; }

        public int RequestCalls { get; private set; }

        public int PushedBlobCount { get; private set; }

        public int PushedManifestCount { get; private set; }

        public int FetchedBlobCount { get; private set; }

        public OciRegistryDescriptor? ManifestDescriptor { get; private set; }

        public byte[]? ManifestContent { get; private set; }

        public void SeedManifest(string repository, string tag, string digest)
        {
            lock (_stateLock)
            {
                _manifests[$"{repository}:{tag}"] = new OciRegistryDescriptor(
                    OciPackMediaTypes.Manifest,
                    digest,
                    1
                );
            }
        }

        public void SubstituteBlob(string repository, string digest, byte[] bytes)
        {
            lock (_stateLock)
            {
                _blobs[$"{repository}:{digest}"] = bytes;
            }
        }

        public OciRegistryManifest? FindManifest(string repository, string tag)
        {
            lock (_stateLock)
            {
                return _publishedManifests.GetValueOrDefault($"{repository}:{tag}");
            }
        }

        public void RemoveTag(string repository, string tag)
        {
            lock (_stateLock)
            {
                var key = $"{repository}:{tag}";
                _manifests.Remove(key);
                _publishedManifests.Remove(key);
            }
        }

        public Task<OciRegistryResult<IReadOnlyList<string>>> ListRepositoriesAsync(
            Uri registry,
            OciRegistryCredential? credential,
            string credentialPartition,
            long maximumRecords,
            long maximumBytes,
            CancellationToken cancellationToken
        )
        {
            RequestCalls++;
            if (DenyRepositoryEnumeration)
            {
                return Task.FromResult(
                    OciRegistryResult<IReadOnlyList<string>>.Failed(
                        new(OciRegistryFailureKind.AuthorizationDenied, "catalog access denied")
                    )
                );
            }

            IReadOnlyList<string> repositories = [];
            if (ReturnPublishedRepositories)
            {
                lock (_stateLock)
                {
                    repositories =
                    [
                        .. _manifests
                            .Keys.Select(key => key[..key.LastIndexOf(':')])
                            .Distinct(StringComparer.Ordinal)
                            .OrderBy(repositoryName => repositoryName, StringComparer.Ordinal),
                    ];
                }
            }

            return Task.FromResult(
                OciRegistryResult<IReadOnlyList<string>>.Succeeded(repositories)
            );
        }

        public Task<OciRegistryResult<IReadOnlyList<string>>> ListTagsAsync(
            Uri registry,
            string repository,
            OciRegistryCredential? credential,
            string credentialPartition,
            long maximumRecords,
            long maximumBytes,
            CancellationToken cancellationToken
        )
        {
            RequestCalls++;
            if (FindTagListFailure?.Invoke(repository) is { } tagListFailure)
            {
                return Task.FromResult(
                    OciRegistryResult<IReadOnlyList<string>>.Failed(tagListFailure)
                );
            }

            var prefix = $"{repository}:";
            IReadOnlyList<string> tags;
            lock (_stateLock)
            {
                tags =
                [
                    .. _manifests
                        .Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                        .Select(key => key[prefix.Length..])
                        .OrderBy(tag => tag, StringComparer.Ordinal),
                ];
            }

            return Task.FromResult(OciRegistryResult<IReadOnlyList<string>>.Succeeded(tags));
        }

        public Task<OciRegistryResult<OciRegistryManifest>> FetchManifestAsync(
            Uri registry,
            string repository,
            string reference,
            OciRegistryCredential? credential,
            string credentialPartition,
            CancellationToken cancellationToken
        )
        {
            BeforeFetchManifest?.Invoke();
            RequestCalls++;
            if (FindFetchFailure?.Invoke(repository, reference) is { } fetchFailure)
            {
                return Task.FromResult(OciRegistryResult<OciRegistryManifest>.Failed(fetchFailure));
            }

            lock (_stateLock)
            {
                if (!_publishedManifests.TryGetValue($"{repository}:{reference}", out var manifest))
                {
                    _publishedManifestsByDigest.TryGetValue(
                        $"{repository}:{reference}",
                        out manifest
                    );
                }

                return Task.FromResult(
                    manifest is null
                        ? OciRegistryResult<OciRegistryManifest>.Failed(
                            new(OciRegistryFailureKind.NotFound, "not found")
                        )
                        : OciRegistryResult<OciRegistryManifest>.Succeeded(manifest)
                );
            }
        }

        public Task<OciRegistryResult<OciBlobTransfer>> FetchBlobAsync(
            Uri registry,
            string repository,
            OciRegistryDescriptor descriptor,
            Stream destination,
            long maximumBytes,
            OciRegistryCredential? credential,
            string credentialPartition,
            CancellationToken cancellationToken
        )
        {
            BeforeFetchBlob?.Invoke();
            RequestCalls++;
            FetchedBlobCount++;
            if (FindBlobFetchFailure?.Invoke(repository) is { } fetchFailure)
            {
                return Task.FromResult(OciRegistryResult<OciBlobTransfer>.Failed(fetchFailure));
            }

            if (
                !_blobs.TryGetValue($"{repository}:{descriptor.Digest}", out var bytes)
                || bytes.LongLength > maximumBytes
            )
            {
                return Task.FromResult(
                    OciRegistryResult<OciBlobTransfer>.Failed(
                        new(OciRegistryFailureKind.NotFound, "not found")
                    )
                );
            }

            return CopyBlobAsync(bytes, destination, cancellationToken);
        }

        public async Task<OciRegistryResult<OciRegistryUnit>> PushBlobAsync(
            Uri registry,
            string repository,
            OciRegistryDescriptor descriptor,
            Stream content,
            OciRegistryCredential? credential,
            string credentialPartition,
            CancellationToken cancellationToken
        )
        {
            RequestCalls++;
            var failure = GetPushFailure(credential) ?? FindBlobPushFailure?.Invoke(repository);
            if (failure is not null)
            {
                return OciRegistryResult<OciRegistryUnit>.Failed(failure);
            }

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            var bytes = buffer.ToArray();
            if (!OciPackArtifact.MatchesDescriptor(bytes, descriptor))
            {
                return OciRegistryResult<OciRegistryUnit>.Failed(
                    new(OciRegistryFailureKind.InvalidResponse, "blob descriptor mismatch")
                );
            }

            lock (_stateLock)
            {
                _blobs[$"{repository}:{descriptor.Digest}"] = bytes;
                PushedBlobCount++;
            }

            return OciRegistryResult<OciRegistryUnit>.Succeeded(new());
        }

        public async Task<OciRegistryResult<OciRegistryUnit>> PushManifestAsync(
            Uri registry,
            string repository,
            OciRegistryDescriptor descriptor,
            Stream content,
            string tag,
            OciRegistryCredential? credential,
            string credentialPartition,
            CancellationToken cancellationToken
        )
        {
            RequestCalls++;
            var failure = GetPushFailure(credential) ?? FindPushFailure?.Invoke(repository, tag);
            if (failure is not null)
            {
                return OciRegistryResult<OciRegistryUnit>.Failed(failure);
            }

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            if (!OciPackArtifact.MatchesDescriptor(buffer.ToArray(), descriptor))
            {
                return OciRegistryResult<OciRegistryUnit>.Failed(
                    new(OciRegistryFailureKind.InvalidResponse, "manifest descriptor mismatch")
                );
            }

            var manifestContent = buffer.ToArray();
            lock (_stateLock)
            {
                var tagKey = $"{repository}:{tag}";
                if (EnforceImmutableTags && _manifests.ContainsKey(tagKey))
                {
                    return OciRegistryResult<OciRegistryUnit>.Failed(
                        new(
                            OciRegistryFailureKind.Conflict,
                            "The registry rejected a conflicting update."
                        )
                    );
                }

                ManifestDescriptor = descriptor;
                ManifestContent = manifestContent;
                PushedManifestCount++;
                _manifests[tagKey] = descriptor;
                var publishedManifest = new OciRegistryManifest(descriptor, manifestContent);
                _publishedManifests[tagKey] = publishedManifest;
                _publishedManifestsByDigest[$"{repository}:{descriptor.Digest}"] =
                    publishedManifest;
            }

            return OciRegistryResult<OciRegistryUnit>.Succeeded(new());
        }

        public async Task<OciRegistryResult<OciRegistryDescriptor>> ResolveManifestAsync(
            Uri registry,
            string repository,
            string reference,
            OciRegistryCredential? credential,
            string credentialPartition,
            CancellationToken cancellationToken
        )
        {
            RequestCalls++;
            if (RequireAuthentication && credential is null)
            {
                return OciRegistryResult<OciRegistryDescriptor>.Failed(
                    new(OciRegistryFailureKind.AuthenticationRequired, "authentication required")
                );
            }

            var initialTagLookup = 0;
            if (
                SynchronizeInitialTagLookups
                && string.Equals(reference, _tag, StringComparison.Ordinal)
            )
            {
                initialTagLookup = Interlocked.Increment(ref _initialTagLookupCount);
                if (initialTagLookup <= 2)
                {
                    if (initialTagLookup == 2)
                    {
                        _initialTagLookups.TrySetResult(true);
                    }

                    await _initialTagLookups.Task.WaitAsync(cancellationToken);
                }
            }

            OciRegistryResult<OciRegistryDescriptor> result;
            lock (_stateLock)
            {
                var key = $"{repository}:{reference}";
                _manifests.TryGetValue(key, out var descriptor);
                if (
                    descriptor is null
                    && _publishedManifestsByDigest.TryGetValue(key, out var published)
                )
                {
                    descriptor = published.Descriptor;
                }

                if (descriptor is not null)
                {
                    if (
                        CompletionDigestOverride is { } digest
                        && string.Equals(reference, _tag, StringComparison.Ordinal)
                    )
                    {
                        descriptor = descriptor with { Digest = digest };
                    }

                    result = OciRegistryResult<OciRegistryDescriptor>.Succeeded(descriptor);
                }
                else
                {
                    result = OciRegistryResult<OciRegistryDescriptor>.Failed(
                        new(OciRegistryFailureKind.NotFound, "not found")
                    );
                }
            }

            if (initialTagLookup is > 0 and <= 2)
            {
                if (Interlocked.Increment(ref _initialTagLookupReadCount) == 2)
                {
                    _initialTagLookupReads.TrySetResult(true);
                }

                await _initialTagLookupReads.Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        private OciRegistryFailure? GetPushFailure(OciRegistryCredential? credential)
        {
            if (RequireAuthentication && credential is null)
            {
                return new(
                    OciRegistryFailureKind.AuthenticationRequired,
                    "authentication required"
                );
            }

            return DenyPush
                ? new(OciRegistryFailureKind.AuthorizationDenied, "permission denied")
                : null;
        }

        private static async Task<OciRegistryResult<OciBlobTransfer>> CopyBlobAsync(
            byte[] content,
            Stream destination,
            CancellationToken cancellationToken
        )
        {
            await destination.WriteAsync(content, cancellationToken);
            return OciRegistryResult<OciBlobTransfer>.Succeeded(
                new OciBlobTransfer(content.LongLength, OciPackArtifact.ComputeDigest(content))
            );
        }
    }
}
