using System.IO.Abstractions.TestingHelpers;
using System.Text;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Packs.Publishing;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Oci;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Sources.Oci;

public sealed partial class OciPackPublisherTests
{
    private const string OldRepository = "team/packs/old";
    private const string NewRepository = "team/packs/new";
    private const string RedirectTag = "lunapack-redirect-1.0.0";

    [Test]
    [Arguments(false, "Read OCI manifest")]
    [Arguments(true, "Download OCI content")]
    public async Task ResolveRedirect_WhenRequestFails_ReportsItsPhase(bool failBlob, string phase)
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        registry.FindFetchFailure = (_, reference) =>
            !failBlob && string.Equals(reference, RedirectTag, StringComparison.Ordinal)
                ? new(OciRegistryFailureKind.AuthorizationDenied, "denied")
                : null;
        registry.FindBlobFetchFailure = _ =>
            failBlob ? new(OciRegistryFailureKind.AuthorizationDenied, "denied") : null;
        using var output = new StringWriter();
        using var progress = new SourceProgressReporter(output, TimeProvider.System);
        var console = new CliConsole(
            TestConsole.CreateAnsiConsole(),
            CliLogLevel.Info,
            sourceProgress: progress
        );
        using var packSource = new OciPackSource(
            CreateFileSystem(),
            console,
            registry,
            new FakeCredentialStore(),
            new FakeCredentialPrompt(null),
            operationSnapshotSecurity: new NoOpOperationSnapshotSecurity()
        );

        var result = await packSource.ResolveCandidatesAsync(
            _projectDirectory,
            CreateSource(),
            0,
            "old",
            "1.0.0"
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(output.ToString()).Contains($"Source private: {phase} did not complete.");
    }

    [Test]
    public async Task RedirectReads_WhenSlow_ReportEachRequestWithoutUnrelatedCounts()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        registry.BeforeFetchManifest = () => clock.Advance(TimeSpan.FromSeconds(2));
        registry.BeforeFetchBlob = () => clock.Advance(TimeSpan.FromSeconds(2));
        using var coordinator = CreateCoordinator();
        var store = new OciPackRedirectStore(registry, coordinator, progress);
        var source = CreateSource();
        var location = new OciPackRedirectStore.Location(new Uri(source.Url), "partition");

        var result = await progress.TrackAsync("private", SourcePhase.ListOciTags, async () =>
        {
            progress.SetPhase(SourcePhase.ListOciTags, total: 9, completed: 7);
            var first = await store.ReadAsync(
                _projectDirectory,
                source,
                location,
                "old",
                "1.0.0",
                CancellationToken.None
            );
            if (!first.IsSuccess)
            {
                return first;
            }

            return await store.ReadAsync(
                _projectDirectory,
                source,
                location,
                "old",
                "1.0.0",
                CancellationToken.None
            );
        });

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert.That(output.ToString()).Contains("Read OCI manifest (2s)");
        await Assert.That(output.ToString()).Contains("Download OCI content (4s)");
        await Assert.That(output.ToString()).Contains("Read OCI manifest (6s)");
        await Assert.That(output.ToString()).Contains("Download OCI content (8s)");
        await Assert.That(output.ToString()).DoesNotContain("7/9");
    }

    [Test]
    public async Task Publish_WhenPackReplacesRelease_AddsRedirectAndKeepsOldRelease()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "old", "1.1.0");
        var oldRelease = registry.FindManifest(OldRepository, "1.0.0");

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        var publication = result.RequireValue();
        await Assert.That(publication.RedirectedIds).IsEquivalentTo(["old"]);
        await Assert.That(publication.Warnings.Single()).Contains("not renamed: 1.1.0");
        await Assert.That(registry.FindManifest(OldRepository, "1.0.0")).IsEqualTo(oldRelease);
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNotNull();
    }

    [Test]
    public async Task Publish_WhenOldVersionDoesNotExist_UploadsNothing()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        var pushedBlobs = registry.PushedBlobCount;

        var result = await TryPublishAsync(registry, "new", "2.0.0", "old");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("'old@2.0.0' is not published");
        await Assert.That(registry.PushedBlobCount).IsEqualTo(pushedBlobs);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Publish_WhenOldPackWasNeverPublished_PublishesWithoutRedirect(
        bool reportUnknownRepository
    )
    {
        // A registry answers the tag list of an unknown repository with 404 or with no tags.
        var registry = new FakeOciRegistryClient
        {
            FindTagListFailure = reportUnknownRepository ? FindUnknownRepository : null,
        };

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");
        var repeated = await TryPublishAsync(registry, "new", "1.0.0", "old");

        var publication = result.RequireValue();
        await Assert.That(publication.RedirectedIds).IsEmpty();
        await Assert.That(publication.Warnings).IsEmpty();
        await Assert
            .That(publication.Notes.Single())
            .IsEqualTo("'old' was never published in source 'private', so no redirect was added.");
        await Assert.That(repeated.RequireValue().Notes).IsEquivalentTo(publication.Notes);
        await Assert.That(registry.FindManifest(NewRepository, "1.0.0")).IsNotNull();
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNull();
    }

    [Test]
    public async Task Publish_WhenOnlySomeOldPacksWerePublished_RedirectsThose()
    {
        var registry = new FakeOciRegistryClient { FindTagListFailure = FindUnknownRepository };
        await PublishAsync(registry, "old-published", "1.0.0");

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old", "old-published");

        var publication = result.RequireValue();
        await Assert.That(publication.RedirectedIds).IsEquivalentTo(["old-published"]);
        await Assert.That(publication.Warnings).IsEmpty();
        await Assert.That(publication.Notes.Single()).Contains("'old' was never published");
        await Assert
            .That(registry.FindManifest("team/packs/old-published", RedirectTag))
            .IsNotNull();
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNull();
    }

    [Test]
    public async Task Publish_WhenOldPackIsPublishedLater_AddsRedirectOnRepeatedRun()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "new", "1.0.0", "old");
        await PublishAsync(registry, "old", "1.0.0");

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(result.RequireValue().RedirectedIds).IsEquivalentTo(["old"]);
        await Assert.That(result.RequireValue().Notes).IsEmpty();
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNotNull();
    }

    [Test]
    public async Task Publish_WhenOldRepositoryCannotBeListed_KeepsVersionError()
    {
        var registry = new FakeOciRegistryClient
        {
            FindTagListFailure = _ => new(OciRegistryFailureKind.AuthorizationDenied, "denied"),
        };

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("'old@1.0.0' is not published");
        await Assert.That(registry.FindManifest(NewRepository, "1.0.0")).IsNull();
    }

    private static OciRegistryFailure? FindUnknownRepository(string repository) =>
        repository is "team/packs/old-published"
            ? null
            : new(OciRegistryFailureKind.NotFound, "not found");

    [Test]
    public async Task Publish_WhenRedirectFails_ReportsItAndCompletesOnRetry()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        registry.FindPushFailure = (repository, _) =>
            repository is OldRepository
                ? new(OciRegistryFailureKind.AuthorizationDenied, "permission denied")
                : null;

        var failed = await TryPublishAsync(registry, "new", "1.0.0", "old");
        registry.FindPushFailure = null;
        var release = registry.FindManifest(NewRepository, "1.0.0");
        var retried = await TryPublishAsync(registry, "new", "1.0.0", "old");
        var repeated = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(failed.IsSuccess).IsFalse();
        await Assert.That(failed.Error).Contains("Published 'new@1.0.0', but not all redirects.");
        await Assert.That(failed.Error).Contains("permission denied");
        await Assert.That(retried.IsSuccess).IsTrue().Because(retried.Error ?? string.Empty);
        await Assert.That(repeated.IsSuccess).IsTrue().Because(repeated.Error ?? string.Empty);
        await Assert.That(registry.FindManifest(NewRepository, "1.0.0")).IsEqualTo(release);
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNotNull();
    }

    [Test]
    public async Task Publish_WhenOldRepositoryIsReadOnly_DoesNotPublishNewPack()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        registry.FindBlobPushFailure = repository =>
            repository is OldRepository
                ? new(OciRegistryFailureKind.AuthorizationDenied, "permission denied")
                : null;

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Unable to add a pack redirect");
        await Assert.That(registry.FindManifest(NewRepository, "1.0.0")).IsNull();
    }

    [Test]
    public async Task Publish_WhenExistingReleaseHasOtherContent_Fails()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0");

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("already exists");
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNull();
    }

    [Test]
    public async Task Publish_WhenExistingReleaseHasInvalidMetadata_AddsNoRedirect()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        registry.RemoveTag(OldRepository, RedirectTag);
        var release = registry.FindManifest(NewRepository, "1.0.0").RequireNotNull();
        var artifact = OciPackArtifact.ReadManifest(release.Content).RequireValue();
        registry.SubstituteBlob(NewRepository, artifact.Config.Digest, "{}"u8.ToArray());

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("already exists");
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsNull();
    }

    [Test]
    public async Task PublishRedirect_WhenOtherRedirectAppeared_DoesNotOverwriteIt()
    {
        var registry = new FakeOciRegistryClient();
        await PushRedirectAsync(registry, "old", "other", "1.0.0");
        var existing = registry.FindManifest(OldRepository, RedirectTag);

        var result = await TryPushRedirectAsync(registry, "old", "new", "1.0.0");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("already redirects to 'other'");
        await Assert.That(registry.FindManifest(OldRepository, RedirectTag)).IsEqualTo(existing);
    }

    [Test]
    public async Task Update_WhenRenamedReleaseWasMoved_ReportsIntegrityViolation()
    {
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        var oldRelease = await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        var movedRelease = oldRelease with { ManifestDigest = $"sha256:{new string('0', 64)}" };

        var (availability, all, named) = await WithUpdateServicesAsync(
            registry,
            movedRelease,
            async (selection, updates) =>
                (
                    await selection.GetAvailableAsync(_projectDirectory),
                    await updates.UpdateAsync(_projectDirectory, packReference: null, dryRun: true),
                    await updates.UpdateAsync(
                        _projectDirectory,
                        new PackReference("old", null),
                        dryRun: true
                    )
                )
        );

        var violation = availability.RequireValue().IntegrityViolations.Single();
        await Assert.That(violation.LockedPack.Id).IsEqualTo("old");
        await Assert.That(all.Error).IsEqualTo(violation.Message);
        await Assert.That(named.Error).IsEqualTo(violation.Message);
    }

    [Test]
    public async Task Update_WhenRenamedReleaseWasDeleted_ReportsNoIntegrityViolation()
    {
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        var oldRelease = await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        registry.RemoveTag(OldRepository, "1.0.0");

        var availability = await WithUpdateServicesAsync(registry, oldRelease, (selection, _) =>
            selection.GetAvailableAsync(_projectDirectory)
        );

        await Assert.That(availability.RequireValue().IntegrityViolations).IsEmpty();
        await Assert
            .That(availability.RequireValue().Updates.Single().RenamedFrom)
            .IsEqualTo("old");
    }

    private static Task<T> WithUpdateServicesAsync<T>(
        FakeOciRegistryClient registry,
        OciSourceProvenance lockedRelease,
        Func<PackUpdateSelectionService, PackUpdateService, Task<T>> action
    ) => WithCatalogAsync(registry, async catalog =>
        {
            var fileSystem = CreateFileSystem();
            var console = TestConsole.Create();
            var stateStore = new ProjectStateStore(fileSystem);
            var saved = await stateStore.SaveAsync(
                _projectDirectory,
                CreateRenameState(lockedRelease)
            );
            await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
            var lifecycle = CreatePackLifecycleService(fileSystem, catalog, stateStore, console);
            return await action(
                new PackUpdateSelectionService(catalog, stateStore, lifecycle, console),
                new PackUpdateService(fileSystem, catalog, lifecycle, stateStore, console)
            );
        });

    [Test]
    public async Task Publish_WhenOtherPackAlreadyReplacesRelease_Fails()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "other", "1.0.0", "old");

        var result = await TryPublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("already redirects to 'other'");
        await Assert.That(registry.FindManifest(NewRepository, "1.0.0")).IsNull();
    }

    [Test]
    [Arguments("1.0.0")]
    [Arguments(null)]
    public async Task Resolve_WhenRenamedWithoutEnumeration_ReturnsNewPack(string? version)
    {
        var registry = new FakeOciRegistryClient { DenyRepositoryEnumeration = true };
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");

        var resolved = await ResolveAsync(registry, "old", version);

        var pack = resolved.RequireValue();
        await Assert.That(pack.Manifest.Id).IsEqualTo("new");
        await Assert.That(pack.Rename.RequireNotNull().OldId).IsEqualTo("old");
        await Assert.That(pack.OciSource.RequireNotNull().Repository).IsEqualTo(NewRepository);
        await Assert.That(pack.OciSource.RequireNotNull().Tag).IsEqualTo("1.0.0");
    }

    [Test]
    public async Task Resolve_WhenUnversionedAndNewPackHasLaterVersion_ReturnsLatest()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        await PublishAsync(registry, "new", "2.0.0");

        var resolved = await ResolveAsync(registry, "old", null);

        await Assert.That(resolved.RequireValue().Manifest.Id).IsEqualTo("new");
        await Assert.That(resolved.RequireValue().Manifest.Version).IsEqualTo("2.0.0");
    }

    [Test]
    public async Task Resolve_WhenRenamedTwice_ReturnsLastPack()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "middle", "1.0.0", "old");
        await PublishAsync(registry, "new", "1.0.0", "middle", "old");

        var resolved = await ResolveAsync(registry, "old", "1.0.0");

        await Assert.That(resolved.RequireValue().Manifest.Id).IsEqualTo("new");
    }

    [Test]
    public async Task Resolve_WhenNewPackDoesNotConfirmRedirect_Fails()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0");
        await PushRedirectAsync(registry, "old", "new", "1.0.0");

        var resolved = await ResolveAsync(registry, "old", "1.0.0");

        await Assert.That(resolved.IsSuccess).IsFalse();
        await Assert.That(resolved.Error).Contains("does not list it in 'replaces'");
    }

    [Test]
    public async Task Resolve_WhenOnlyNewPackClaimsRename_KeepsOldPack()
    {
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        registry.RemoveTag(OldRepository, RedirectTag);

        var resolved = await ResolveAsync(registry, "old", "1.0.0");
        var browsed = await BrowseAsync(registry);

        await Assert.That(resolved.RequireValue().Manifest.Id).IsEqualTo("old");
        await Assert.That(browsed).IsEquivalentTo(["new", "old"]);
    }

    [Test]
    [Arguments("1.0.0")]
    [Arguments(null)]
    public async Task Resolve_WhenRedirectCannotBeRead_DoesNotUseOldPack(string? version)
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        registry.FindFetchFailure = (_, reference) =>
            reference is RedirectTag
                ? new(OciRegistryFailureKind.Unavailable, "registry unavailable")
                : null;

        var resolved = await ResolveAsync(registry, "old", version);

        await Assert.That(resolved.IsSuccess).IsFalse();
        await Assert.That(resolved.Error).Contains("incomplete");
        await Assert.That(resolved.Error).Contains("registry unavailable");
    }

    [Test]
    public async Task Resolve_WhenRedirectsFormCycle_Fails()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        await PushRedirectAsync(registry, "new", "old", "1.0.0");

        var resolved = await ResolveAsync(registry, "old", "1.0.0");

        await Assert.That(resolved.IsSuccess).IsFalse();
        await Assert.That(resolved.Error).Contains("cycle");
    }

    [Test]
    public async Task Browse_WhenReleaseWasRenamed_HidesOldPack()
    {
        var registry = new FakeOciRegistryClient { ReturnPublishedRepositories = true };
        await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");

        await Assert.That(await BrowseAsync(registry)).IsEquivalentTo(["new"]);
    }

    [Test]
    public async Task Migrate_WhenLockedReleaseWasRenamed_UsesNewProvenance()
    {
        var registry = new FakeOciRegistryClient { DenyRepositoryEnumeration = true };
        var oldRelease = await PublishAsync(registry, "old", "1.0.0");
        var newRelease = await PublishAsync(registry, "new", "1.0.0", "old");
        var state = CreateRenameState(oldRelease);

        var migrated = await WithCatalogAsync(registry, catalog =>
            new PackRenameMigrator(catalog, TestConsole.Create()).MigrateAsync(
                _projectDirectory,
                state,
                requireRegistryChecks: true
            )
        );

        var locked = migrated.RequireValue().LockFile.Packs.Single();
        await Assert.That(locked.Id).IsEqualTo("new");
        await Assert.That(locked.OciSource.RequireNotNull().Repository).IsEqualTo(NewRepository);
        await Assert
            .That(locked.OciSource.RequireNotNull().ManifestDigest)
            .IsEqualTo(newRelease.ManifestDigest);
        await Assert.That(migrated.RequireValue().BeforeRenames).IsEqualTo(state);
    }

    [Test]
    public async Task Migrate_WhenRegistryFails_ReturnsErrorOnlyWhenRequired()
    {
        var registry = new FakeOciRegistryClient();
        var oldRelease = await PublishAsync(registry, "old", "1.0.0");
        registry.FindFetchFailure = (_, _) => new(OciRegistryFailureKind.Timeout, "timed out");
        var state = CreateRenameState(oldRelease);

        var required = await MigrateAsync(requireRegistryChecks: true);
        var optional = await MigrateAsync(requireRegistryChecks: false);

        await Assert.That(required.IsSuccess).IsFalse();
        await Assert.That(required.Error).Contains("timed out");
        await Assert.That(optional.RequireValue()).IsEqualTo(state);

        Task<ManifestOperationResult<ProjectState>> MigrateAsync(bool requireRegistryChecks) =>
            WithCatalogAsync(registry, catalog =>
                new PackRenameMigrator(catalog, TestConsole.Create()).MigrateAsync(
                    _projectDirectory,
                    state,
                    requireRegistryChecks
                )
            );
    }

    [Test]
    public async Task ResolveLocked_WhenReleaseWasRenamed_StillReturnsLockedOldRelease()
    {
        var registry = new FakeOciRegistryClient();
        var oldRelease = await PublishAsync(registry, "old", "1.0.0");
        await PublishAsync(registry, "new", "1.0.0", "old");
        var state = CreateRenameState(oldRelease);
        var lockedPack = state.LockFile.Packs.Single();

        var resolved = await WithCatalogAsync(registry, catalog =>
            catalog.ResolveLockedAsync(_projectDirectory, state.Configuration, lockedPack)
        );
        var observedTag = await WithCatalogAsync(registry, catalog =>
            catalog.ResolveLockedOciTagAsync(_projectDirectory, state.Configuration, lockedPack)
        );

        await Assert.That(resolved.RequireValue().Manifest.Id).IsEqualTo("old");
        await Assert.That(observedTag.Value.RequireNotNull().Manifest.Id).IsEqualTo("old");
    }

    [Test]
    [Arguments("{\"formatVersion\":2,\"id\":\"old\",\"replacedBy\":\"new\",\"version\":\"1.0.0\"}")]
    [Arguments("{\"formatVersion\":1,\"id\":\"x\",\"replacedBy\":\"new\",\"version\":\"1.0.0\"}")]
    [Arguments("{\"formatVersion\":1,\"id\":\"old\",\"replacedBy\":\"old\",\"version\":\"1.0.0\"}")]
    [Arguments("{\"formatVersion\":1,\"id\":\"old\",\"replacedBy\":\"new\",\"version\":\"2.0.0\"}")]
    [Arguments(
        "{\"formatVersion\":1,\"id\":\"old\",\"replacedBy\":\"../evil/new\",\"version\":\"1.0.0\"}"
    )]
    [Arguments("{\"formatVersion\":1,\"id\":\"old\",\"version\":\"1.0.0\"}")]
    [Arguments("not json")]
    public async Task ReadReplacement_WhenConfigIsInvalid_Fails(string config)
    {
        var content = Encoding.UTF8.GetBytes(config);

        var result = OciPackRedirectArtifact.ReadReplacement(
            content,
            OciPackArtifact.CreateDescriptor(OciPackMediaTypes.RedirectConfig, content),
            "old",
            "1.0.0"
        );

        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task ReadReplacement_WhenContentDoesNotMatchDigest_Fails()
    {
        var redirect = OciPackRedirectArtifact.Create("old", "new", "1.0.0");
        var tampered = Encoding.UTF8.GetBytes(
            Encoding
                .UTF8.GetString(redirect.ConfigContent)
                .Replace("\"new\"", "\"bad\"", StringComparison.Ordinal)
        );

        var valid = OciPackRedirectArtifact.ReadReplacement(
            redirect.ConfigContent,
            redirect.ConfigDescriptor,
            "old",
            "1.0.0"
        );
        var invalid = OciPackRedirectArtifact.ReadReplacement(
            tampered,
            redirect.ConfigDescriptor,
            "old",
            "1.0.0"
        );

        await Assert.That(valid.RequireValue()).IsEqualTo("new");
        await Assert.That(invalid.IsSuccess).IsFalse();
    }

    [Test]
    public async Task ReadManifest_WhenArtifactIsPackRelease_Fails()
    {
        var registry = new FakeOciRegistryClient();
        await PublishAsync(registry, "old", "1.0.0");

        var result = OciPackRedirectArtifact.ReadManifest(
            registry.FindManifest(OldRepository, "1.0.0").RequireNotNull()
        );

        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task RedirectTag_WhenVersionHasBuildMetadata_IsNotReadAsVersion()
    {
        var versionTag = OciRepositoryTagMapper.CreateTag("1.0.0-rc.1+build").RequireValue();
        var tag = OciPackRedirectArtifact.CreateTag(versionTag).RequireValue();

        await Assert.That(tag).IsEqualTo("lunapack-redirect-1.0.0-rc.1_build");
        await Assert.That(OciRepositoryTagMapper.ReadVersion(tag).IsSuccess).IsFalse();
        await Assert.That(OciPackRedirectArtifact.ReadVersionTag(tag)).IsEqualTo(versionTag);
        await Assert
            .That(OciPackRedirectArtifact.CreateTag(new string('1', 120)).IsSuccess)
            .IsFalse();
    }

    private static async Task<OciSourceProvenance> PublishAsync(
        FakeOciRegistryClient registry,
        string packId,
        string version,
        params string[] replaces
    )
    {
        var publication = await TryPublishAsync(registry, packId, version, replaces);
        await Assert
            .That(publication.IsSuccess)
            .IsTrue()
            .Because(publication.Error ?? string.Empty);
        var repository = $"team/packs/{packId}";
        var manifest = registry.FindManifest(repository, version).RequireNotNull();
        var artifact = OciPackArtifact.ReadManifest(manifest.Content).RequireValue();
        return new OciSourceProvenance
        {
            RegistryUrl = CreateSource().Url,
            Repository = repository,
            Tag = version,
            ManifestDigest = manifest.Descriptor.Digest,
            ContentDigest = artifact.Content.Digest,
            ContentSize = artifact.Content.Size,
        };
    }

    private static async Task<ManifestOperationResult<PackPublicationResult>> TryPublishAsync(
        FakeOciRegistryClient registry,
        string packId,
        string version,
        params string[] replaces
    )
    {
        var fileSystem = CreateFileSystem();
        var replacesYaml =
            replaces.Length == 0
                ? string.Empty
                : $"replaces:\n{string.Concat(replaces.Select(id => $"  - {id}\n"))}";
        fileSystem.File.WriteAllText(
            fileSystem.Path.Combine(_packDirectory, PackManifestStore.FileName),
            $"id: {packId}\nversion: {version}\nauthor: Test Author\nlicense: MIT\n{replacesYaml}"
        );
        using var coordinator = CreateCoordinator();
        return await CreatePublisher(fileSystem, registry, coordinator)
            .PublishAsync(
                _projectDirectory,
                _packDirectory,
                CreateSource(),
                CancellationToken.None
            );
    }

    private static async Task PushRedirectAsync(
        FakeOciRegistryClient registry,
        string oldId,
        string newId,
        string version
    )
    {
        var pushed = await TryPushRedirectAsync(registry, oldId, newId, version);
        await Assert.That(pushed.IsSuccess).IsTrue().Because(pushed.Error ?? string.Empty);
    }

    private static async Task<ManifestOperationResult<bool>> TryPushRedirectAsync(
        FakeOciRegistryClient registry,
        string oldId,
        string newId,
        string version
    )
    {
        var source = CreateSource();
        using var coordinator = CreateCoordinator();
        return await new OciPackRedirectStore(registry, coordinator).PublishAsync(
            _projectDirectory,
            source,
            new OciPackRedirectStore.Location(new Uri(source.Url), "partition"),
            oldId,
            newId,
            version,
            CancellationToken.None
        );
    }

    private static Task<ManifestOperationResult<DiscoveredPack>> ResolveAsync(
        FakeOciRegistryClient registry,
        string packId,
        string? version
    ) =>
        WithCatalogAsync(registry, catalog =>
            catalog.ResolveAsync(_projectDirectory, CreateRenameConfiguration(), packId, version)
        );

    private static async Task<IReadOnlyList<string>> BrowseAsync(FakeOciRegistryClient registry)
    {
        var browsed = await WithCatalogAsync(registry, catalog =>
            catalog.BrowseAsync(
                _projectDirectory,
                CreateRenameConfiguration(),
                ResourceLimits.Default
            )
        );
        return
        [
            .. PackRedirectIndex
                .ExcludeReplaced(browsed.RequireValue())
                .Select(pack => pack.Manifest.Id),
        ];
    }

    private static async Task<T> WithCatalogAsync<T>(
        FakeOciRegistryClient registry,
        Func<PackCatalog, Task<T>> action
    )
    {
        MockFileSystem fileSystem = CreateFileSystem();
        CliConsole console = TestConsole.Create();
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
        return await action(catalog);
    }

    private static ProjectConfiguration CreateRenameConfiguration() =>
        new() { SchemaVersion = 1, Sources = [CreateSource()] };

    private static ProjectState CreateRenameState(OciSourceProvenance oldRelease) =>
        new()
        {
            Configuration = CreateRenameConfiguration() with
            {
                Packs = [new ProjectConfiguration.RequestedPack { Id = "old" }],
            },
            LockFile = new ProjectLockFile
            {
                SchemaVersion = 1,
                Packs =
                [
                    new ProjectLockFile.ResolvedPack
                    {
                        Id = "old",
                        Version = "1.0.0",
                        PackPath = ".",
                        SourceName = "private",
                        SourceIdentity = ConfiguredSourceIdentity.Create(CreateSource()),
                        OciSource = oldRelease,
                    },
                ],
            },
        };
}
