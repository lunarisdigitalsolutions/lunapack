using System.IO.Abstractions.TestingHelpers;
using System.Security.Cryptography;
using System.Text;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Packs.Planning;

public sealed class PackUpdateTransactionTests
{
    private static readonly string _projectDirectory = Path.GetFullPath("project");
    private static readonly string _packsDirectory = Path.GetFullPath("packs");

    [Test]
    public async Task Apply_WhenTargetAncestorIsReparsePoint_RejectsPlanBeforeMutation()
    {
        var fileSystem = CreateFileSystem();
        var aliasDirectory = ProjectPath("linked");
        fileSystem.Directory.CreateDirectory(aliasDirectory);
        fileSystem.File.SetAttributes(
            aliasDirectory,
            FileAttributes.Directory | FileAttributes.ReparsePoint
        );
        var targetPath = ProjectPath("linked", "managed.txt");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new WriteManagedRootFileUpdateAction(
                    new ManagedRootOwner(ManagedRootKind.Link, "example"),
                    new ManagedRootFile(
                        "source.txt",
                        "linked/managed.txt",
                        "linked/managed.txt",
                        new string('0', 64)
                    ),
                    targetPath,
                    "replacement"u8.ToArray()
                ),
            ])
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("link or reparse point");
        await Assert.That(fileSystem.File.Exists(targetPath)).IsFalse();
    }

    [Test]
    public async Task Apply_WhenBackupCopyRolledBack_RestoresTargetAndRemovesBackup()
    {
        var fileSystem = CreateFileSystem((ProjectPath("target.txt"), "old content"));
        var target = CreateManagedFile("target.txt", "new content");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new BackupAndCopyManagedFileUpdateAction(target, null, ProjectPath("target.txt.1")),
            ])
        );

        await Assert.That(ReadFile(fileSystem, ProjectPath("target.txt"))).IsEqualTo("new content");
        await Assert.That(fileSystem.File.Exists(ProjectPath("target.txt.1"))).IsTrue();

        var rollback = result.RequireValue().TryRestore();

        await Assert.That(ReadFile(fileSystem, ProjectPath("target.txt"))).IsEqualTo("old content");
        await Assert.That(fileSystem.File.Exists(ProjectPath("target.txt.1"))).IsFalse();
        await Assert.That(rollback.IsComplete).IsTrue();
    }

    [Test]
    public async Task Apply_WhenMixedActionsRolledBack_RestoresDeletedAndRemovesCreatedTargets()
    {
        var fileSystem = CreateFileSystem((ProjectPath("removed.txt"), "old content"));
        var createdFile = CreateManagedFile("created.txt", "new content");
        var previousPack = new ProjectLockFile.ResolvedPack
        {
            Id = "example",
            Version = "1.0.0",
            SourcePath = "packs",
            PackPath = "example",
            ManagedFiles =
            [
                new ProjectLockFile.ManagedFile { TargetPath = "removed.txt", Sha256 = "unused" },
            ],
        };
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(createdFile),
                new DeleteManagedFileUpdateAction(
                    new ManagedRootOwner(
                        ManagedRootKind.Pack,
                        previousPack.Id,
                        previousPack.Version
                    ),
                    new ManagedRootFile(
                        previousPack.PackPath,
                        previousPack.ManagedFiles.Single().TargetPath,
                        previousPack.ManagedFiles.Single().TargetPath,
                        previousPack.ManagedFiles.Single().Sha256
                    ),
                    ProjectPath("removed.txt"),
                    ComputeSha256("old content")
                ),
            ])
        );

        await Assert.That(fileSystem.File.Exists(ProjectPath("created.txt"))).IsTrue();
        await Assert.That(fileSystem.File.Exists(ProjectPath("removed.txt"))).IsFalse();

        result.RequireValue().Restore();

        await Assert.That(fileSystem.File.Exists(ProjectPath("created.txt"))).IsFalse();
        await Assert
            .That(ReadFile(fileSystem, ProjectPath("removed.txt")))
            .IsEqualTo("old content");
    }

    [Test]
    public async Task Apply_WhenDeleteTargetChangedAfterPlanning_RollsBackEarlierAction()
    {
        var fileSystem = CreateFileSystem((ProjectPath("removed.txt"), "changed content"));
        var createdFile = CreateManagedFile("created.txt", "new content");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(createdFile),
                CreateDeleteAction(
                    "removed.txt",
                    ComputeSha256("planned content"),
                    wasModifiedAtPlanning: true
                ),
            ])
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("changed after the update was planned");
        await Assert.That(fileSystem.File.Exists(ProjectPath("created.txt"))).IsFalse();
        await Assert
            .That(ReadFile(fileSystem, ProjectPath("removed.txt")))
            .IsEqualTo("changed content");
    }

    [Test]
    public async Task Apply_WhenModifiedDeleteMatchesPlanning_DeletesTarget()
    {
        var fileSystem = CreateFileSystem((ProjectPath("removed.txt"), "modified content"));
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                CreateDeleteAction(
                    "removed.txt",
                    ComputeSha256("modified content"),
                    wasModifiedAtPlanning: true
                ),
            ])
        );

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(fileSystem.File.Exists(ProjectPath("removed.txt"))).IsFalse();
    }

    [Test]
    public async Task Restore_WhenSnapshotEntriesFail_ContinuesAndReportsEveryFailure()
    {
        var firstPath = ProjectPath("first.txt");
        var secondPath = ProjectPath("second.txt");
        var thirdPath = ProjectPath("third.txt");
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        fileSystem.File.WriteAllText(firstPath, "old first");
        fileSystem.File.WriteAllText(secondPath, "old second");
        fileSystem.File.WriteAllText(thirdPath, "old third");
        var faultingFileSystem = new FaultInjectingFileSystem(fileSystem);
        var transaction = new PackUpdateTransaction(faultingFileSystem, TestConsole.Create());
        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CopyManagedFileUpdateAction(CreateManagedFile("first.txt", "new first"), null),
                new CopyManagedFileUpdateAction(
                    CreateManagedFile("second.txt", "new second"),
                    null
                ),
                new CopyManagedFileUpdateAction(CreateManagedFile("third.txt", "new third"), null),
            ])
        );
        faultingFileSystem.BeforeMove = (_, destination, _) =>
        {
            if (
                string.Equals(destination, firstPath, StringComparison.Ordinal)
                || string.Equals(destination, secondPath, StringComparison.Ordinal)
            )
            {
                throw new IOException($"Unable to restore {destination}.");
            }
        };

        var rollback = result.RequireValue().TryRestore();

        await Assert.That(rollback.Failures).Count().IsEqualTo(2);
        foreach (var failure in rollback.Failures)
        {
            await Assert.That(failure.Reason).DoesNotContain(_projectDirectory);
        }

        await Assert
            .That(rollback.Failures.Select(failure => failure.ProjectRelativePath))
            .Contains("first.txt");
        await Assert
            .That(rollback.Failures.Select(failure => failure.ProjectRelativePath))
            .Contains("second.txt");
        await Assert.That(ReadFile(fileSystem, firstPath)).IsEqualTo("new first");
        await Assert.That(ReadFile(fileSystem, secondPath)).IsEqualTo("new second");
        await Assert.That(ReadFile(fileSystem, thirdPath)).IsEqualTo("old third");
    }

    [Test]
    public async Task Restore_WhenCreatedFileRemovalFails_ContinuesRemainingRemovals()
    {
        var firstPath = ProjectPath("first.txt");
        var secondPath = ProjectPath("second.txt");
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        var faultingFileSystem = new FaultInjectingFileSystem(fileSystem);
        var transaction = new PackUpdateTransaction(faultingFileSystem, TestConsole.Create());
        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(CreateManagedFile("first.txt", "new first")),
                new CreateManagedFileUpdateAction(CreateManagedFile("second.txt", "new second")),
            ])
        );
        faultingFileSystem.BeforeDelete = path =>
        {
            if (string.Equals(path, secondPath, StringComparison.Ordinal))
            {
                throw new IOException("Simulated created-file cleanup failure.");
            }
        };

        var rollback = result.RequireValue().TryRestore();

        await Assert.That(rollback.Failures).Count().IsEqualTo(1);
        await Assert.That(rollback.Failures.Single().ProjectRelativePath).IsEqualTo("second.txt");
        await Assert.That(fileSystem.File.Exists(firstPath)).IsFalse();
        await Assert.That(fileSystem.File.Exists(secondPath)).IsTrue();
    }

    [Test]
    public async Task Restore_WhenCreatedDirectoryRemainsNonEmpty_ReportsIncompleteCleanup()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        var targetPath = ProjectPath("created", "target.txt");
        var retainedPath = ProjectPath("created", "retained.txt");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());
        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(
                    CreateManagedFile(Path.Combine("created", "target.txt"), "new")
                ),
            ])
        );
        var appliedRollback = result.RequireValue();
        fileSystem.File.WriteAllText(retainedPath, "retained");

        var rollback = appliedRollback.TryRestore();

        await Assert.That(rollback.Failures).Count().IsEqualTo(1);
        await Assert.That(rollback.Failures.Single().ProjectRelativePath).IsEqualTo("created");
        await Assert.That(rollback.Failures.Single().Reason).Contains("non-empty");
        await Assert.That(fileSystem.File.Exists(targetPath)).IsFalse();
        await Assert.That(ReadFile(fileSystem, retainedPath)).IsEqualTo("retained");
    }

    [Test]
    public async Task TryRestore_WhenCreatedFileBecomesDirectory_ReportsFailure()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        var targetPath = ProjectPath("target.txt");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());
        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(CreateManagedFile("target.txt", "new")),
            ])
        );
        fileSystem.File.Delete(targetPath);
        fileSystem.Directory.CreateDirectory(targetPath);

        var rollback = result.RequireValue().TryRestore();

        await Assert.That(rollback.Failures).Count().IsEqualTo(1);
        await Assert.That(rollback.Failures.Single().ProjectRelativePath).IsEqualTo("target.txt");
        await Assert.That(rollback.Failures.Single().Reason).Contains("directory");
        await Assert.That(fileSystem.Directory.Exists(targetPath)).IsTrue();
    }

    [Test]
    public async Task TryRestore_WhenCreatedDirectoryBecomesFile_ReportsFailure()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        var createdDirectory = ProjectPath("created");
        var targetPath = ProjectPath("created", "target.txt");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());
        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(
                    CreateManagedFile(Path.Combine("created", "target.txt"), "new")
                ),
            ])
        );
        fileSystem.File.Delete(targetPath);
        fileSystem.Directory.Delete(createdDirectory);
        fileSystem.File.WriteAllText(createdDirectory, "replacement");

        var rollback = result.RequireValue().TryRestore();

        await Assert.That(rollback.Failures).Count().IsEqualTo(1);
        await Assert.That(rollback.Failures.Single().ProjectRelativePath).IsEqualTo("created");
        await Assert.That(rollback.Failures.Single().Reason).Contains("file");
        await Assert.That(ReadFile(fileSystem, createdDirectory)).IsEqualTo("replacement");
    }

    [Test]
    public async Task Restore_WhenEntryFails_PreservesLegacyExceptionBehavior()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        var targetPath = ProjectPath("target.txt");
        var faultingFileSystem = new FaultInjectingFileSystem(fileSystem);
        var transaction = new PackUpdateTransaction(faultingFileSystem, TestConsole.Create());
        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(CreateManagedFile("target.txt", "new")),
            ])
        );
        faultingFileSystem.BeforeDelete = path =>
        {
            if (string.Equals(path, targetPath, StringComparison.Ordinal))
            {
                throw new IOException("Simulated legacy rollback failure.");
            }
        };
        IOException? failure = null;

        try
        {
            result.RequireValue().Restore();
        }
        catch (IOException exception)
        {
            failure = exception;
        }

        await Assert.That(failure).IsNotNull();
        await Assert
            .That(failure.RequireNotNull().Message)
            .Contains("Simulated legacy rollback failure.");
    }

    [Test]
    public async Task Apply_WhenRollbackCannotRestoreTarget_ReportsOriginalAndRollbackFailures()
    {
        var firstPath = ProjectPath("first.txt");
        var secondPath = ProjectPath("second.txt");
        var applyFailurePath = ProjectPath("apply-failure.txt");
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        fileSystem.File.WriteAllText(firstPath, "old first");
        fileSystem.File.WriteAllText(secondPath, "old second");
        fileSystem.File.WriteAllText(applyFailurePath, "old apply failure");
        var faultingFileSystem = new FaultInjectingFileSystem(fileSystem);
        var firstMoves = 0;
        var applyFailureMoves = 0;
        faultingFileSystem.BeforeMove = (_, destination, _) =>
        {
            if (
                string.Equals(destination, firstPath, StringComparison.Ordinal)
                && ++firstMoves == 2
            )
            {
                throw new IOException("Simulated rollback failure.");
            }

            if (
                string.Equals(destination, applyFailurePath, StringComparison.Ordinal)
                && ++applyFailureMoves == 1
            )
            {
                throw new IOException("Simulated apply failure.");
            }
        };
        var transaction = new PackUpdateTransaction(faultingFileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CopyManagedFileUpdateAction(CreateManagedFile("first.txt", "new first"), null),
                new CopyManagedFileUpdateAction(
                    CreateManagedFile("second.txt", "new second"),
                    null
                ),
                new CopyManagedFileUpdateAction(
                    CreateManagedFile("apply-failure.txt", "new apply failure"),
                    null
                ),
            ])
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Simulated apply failure");
        await Assert
            .That(result.Error)
            .Contains("Rollback incomplete; the project may be partially changed.");
        await Assert.That(result.Error).Contains("first.txt");
        await Assert.That(result.Error).Contains("Simulated rollback failure");
        await Assert.That(result.Error).DoesNotContain(_projectDirectory);
        await Assert.That(ReadFile(fileSystem, firstPath)).IsEqualTo("new first");
        await Assert.That(ReadFile(fileSystem, secondPath)).IsEqualTo("old second");
        await Assert.That(ReadFile(fileSystem, applyFailurePath)).IsEqualTo("old apply failure");
    }

    [Test]
    public async Task Apply_WhenDeleteTargetRemovedAfterPlanning_ReturnsFailure()
    {
        var fileSystem = CreateFileSystem();
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                CreateDeleteAction(
                    "removed.txt",
                    ComputeSha256("planned content"),
                    wasModifiedAtPlanning: false
                ),
            ])
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("changed after the update was planned");
    }

    [Test]
    public async Task Apply_WhenMissingTargetWasNotPlanned_PreservesNewFile()
    {
        var fileSystem = CreateFileSystem((ProjectPath("newly-created.txt"), "user content"));
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(_projectDirectory, new PackUpdatePlan([]));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert
            .That(ReadFile(fileSystem, ProjectPath("newly-created.txt")))
            .IsEqualTo("user content");
    }

    [Test]
    public async Task Apply_WhenMultipleActionsCreateSameTarget_RollbackLeavesItAbsent()
    {
        var fileSystem = CreateFileSystem();
        fileSystem.Directory.CreateDirectory(_projectDirectory);
        var first = CreateManagedFile("shared.txt", "first");
        var second = CreateManagedFile("shared.txt", "second");
        var transaction = new PackUpdateTransaction(fileSystem, TestConsole.Create());

        var result = transaction.Apply(
            _projectDirectory,
            new PackUpdatePlan([
                new CreateManagedFileUpdateAction(first),
                new CopyManagedFileUpdateAction(second, null),
            ])
        );

        await Assert.That(result.IsSuccess).IsTrue();
        result.RequireValue().Restore();
        await Assert.That(fileSystem.File.Exists(ProjectPath("shared.txt"))).IsFalse();
    }

    private static DeleteManagedFileUpdateAction CreateDeleteAction(
        string target,
        string plannedTargetSha256,
        bool wasModifiedAtPlanning
    ) =>
        new(
            new ManagedRootOwner(ManagedRootKind.Pack, "example", "1.0.0"),
            new ManagedRootFile("example", target, target, "locked-sha256"),
            ProjectPath(target),
            plannedTargetSha256,
            wasModifiedAtPlanning
        );

    private static PlannedManagedFile CreateManagedFile(string target, string contents) =>
        new(
            new DiscoveredPack(
                _packsDirectory,
                PacksPath("example"),
                new PackManifest
                {
                    Id = "example",
                    Version = "2.0.0",
                    ManagedFiles = [],
                }
            ),
            PacksPath("example", "source.txt"),
            target,
            Encoding.UTF8.GetBytes(contents),
            ProjectPath(target),
            target,
            PackManifest.PackManagedFileStrategy.CopyOverwrite
        );

    private static MockFileSystem CreateFileSystem(params (string Path, string Contents)[] files)
    {
        var fileSystem = new MockFileSystem();
        foreach (var file in files)
        {
            fileSystem.Directory.CreateDirectory(
                fileSystem.Path.GetDirectoryName(file.Path).RequireNotNull()
            );
            fileSystem.File.WriteAllText(file.Path, file.Contents);
        }

        return fileSystem;
    }

    private static string ProjectPath(params string[] paths) =>
        Path.Combine([_projectDirectory, .. paths]);

    private static string PacksPath(params string[] paths) =>
        Path.Combine([_packsDirectory, .. paths]);

    private static string ReadFile(MockFileSystem fileSystem, string path) =>
        fileSystem.File.ReadAllText(path);

    private static string ComputeSha256(string contents) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contents)));
}
