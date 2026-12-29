using System.IO.Abstractions.TestingHelpers;
using System.Text;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Project;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Project;

public sealed class ProjectWriteRecoveryTests
{
    [Test]
    [Arguments(ProjectStateStore.ConfigurationFileName)]
    [Arguments(ProjectStateStore.LockFileName)]
    public async Task Scenario_SaveWhileWindowsReaderBrieflyHoldsStateFile_RetriesMove(
        string fileName
    )
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows file replacement semantics are required.");
        }

        using var workspace = new TestWorkspace();
        var target = Path.Combine(workspace.Path, fileName);
        File.WriteAllText(target, "schemaVersion: 1\n");
        using var reader = OpenSharedReader(target);
        var fileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        var attempts = 0;
        fileSystem.BeforeMove = (_, destination, _) =>
        {
            if (string.Equals(destination, target, StringComparison.Ordinal) && ++attempts == 2)
            {
                reader.Dispose();
            }
        };

        var saved = await new ProjectStateStore(fileSystem).SaveAsync(
            workspace.Path,
            CreateState()
        );

        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(Directory.GetFiles(workspace.Path, "*.tmp")).IsEmpty();
    }

    [Test]
    public async Task Scenario_ReplaceWhileWindowsReaderBrieflyHoldsManagedFile_RetriesMove()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows file replacement semantics are required.");
        }

        using var workspace = new TestWorkspace();
        var target = Path.Combine(workspace.Path, "managed.txt");
        File.WriteAllText(target, "original");
        using var reader = OpenSharedReader(target);
        var fileSystem = new FaultInjectingFileSystem(workspace.FileSystem);
        var attempts = 0;
        fileSystem.BeforeMove = (_, _, _) =>
        {
            if (++attempts == 2)
            {
                reader.Dispose();
            }
        };

        ProjectMutationPathSecurity.ReplaceFile(fileSystem, workspace.Path, target, "updated"u8);

        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(File.ReadAllText(target)).IsEqualTo("updated");
        await Assert.That(Directory.GetFiles(workspace.Path, "*.tmp")).IsEmpty();
    }

    [Test]
    public async Task Scenario_SaveWhileWindowsReaderKeepsLockFileOpen_PreservesBothFiles()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows file replacement semantics are required.");
        }

        using var workspace = new TestWorkspace();
        var configPath = Path.Combine(workspace.Path, ProjectStateStore.ConfigurationFileName);
        var lockPath = Path.Combine(workspace.Path, ProjectStateStore.LockFileName);
        var originalConfig = Encoding
            .UTF8.GetPreamble()
            .Concat("# original config\r\n"u8.ToArray())
            .ToArray();
        var originalLock = "# original lock\r\n"u8.ToArray();
        File.WriteAllBytes(configPath, originalConfig);
        File.WriteAllBytes(lockPath, originalLock);
        using var reader = OpenSharedReader(lockPath);

        var saved = await workspace.StateStore.SaveAsync(workspace.Path, CreateState());

        await Assert.That(saved.IsSuccess).IsFalse();
        await Assert.That(saved.Error).StartsWith("Unable to write project state: ");
        await Assert.That(File.ReadAllBytes(configPath).SequenceEqual(originalConfig)).IsTrue();
        await Assert.That(File.ReadAllBytes(lockPath).SequenceEqual(originalLock)).IsTrue();
        await Assert.That(Directory.GetFiles(workspace.Path, "*.tmp")).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Scenario_FirstStateRestoreFails_StillRestoresOtherFileAndReportsOriginalError(
        bool restoreUnsupported
    )
    {
        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        var configPath = disk.Path.Combine(project, ProjectStateStore.ConfigurationFileName);
        var lockPath = disk.Path.Combine(project, ProjectStateStore.LockFileName);
        disk.AddFile(configPath, new MockFileData("# original config\n"));
        disk.AddFile(lockPath, new MockFileData("# original lock\n"));
        var fileSystem = new FaultInjectingFileSystem(disk);
        var configAttempts = 0;
        var lockAttempts = 0;
        fileSystem.BeforeMove = (_, destination, _) =>
        {
            if (
                string.Equals(destination, configPath, StringComparison.Ordinal)
                && ++configAttempts == 2
            )
            {
                throw restoreUnsupported
                    ? new NotSupportedException("config restore denied")
                    : new IOException("config restore denied");
            }

            if (
                string.Equals(destination, lockPath, StringComparison.Ordinal)
                && ++lockAttempts == 1
            )
            {
                disk.File.WriteAllText(lockPath, "# changed lock\n");
                throw new IOException("original lock write error");
            }
        };

        var saved = await new ProjectStateStore(fileSystem).SaveAsync(project, CreateState());

        await Assert.That(saved.IsSuccess).IsFalse();
        await Assert
            .That(saved.Error)
            .StartsWith("Unable to write project state: original lock write error");
        await Assert
            .That(saved.Error)
            .Contains("Could not restore lunapack.yml: config restore denied");
        await Assert.That(lockAttempts).IsEqualTo(2);
        await Assert.That(disk.File.ReadAllText(lockPath)).IsEqualTo("# original lock\n");
        await Assert.That(disk.Directory.GetFiles(project, "*.tmp")).IsEmpty();
    }

    [Test]
    public async Task Scenario_RetryWhenManagedAncestorBecomesAlias_RejectsMove()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Project move retries are enabled only on Windows.");
        }

        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        var parent = disk.Path.Combine(project, "managed");
        var target = disk.Path.Combine(parent, "file.txt");
        disk.AddFile(target, new MockFileData("original"));
        var fileSystem = new FaultInjectingFileSystem(disk);
        var attempts = 0;
        fileSystem.BeforeMove = (_, _, _) =>
        {
            attempts++;
            disk.File.SetAttributes(parent, FileAttributes.Directory | FileAttributes.ReparsePoint);
            throw new UnauthorizedAccessException("simulated transient denial");
        };

        var failure = Assert.Throws<IOException>(() =>
            ProjectMutationPathSecurity.ReplaceFile(fileSystem, project, target, "updated"u8)
        );

        await Assert.That(failure.Message).Contains("crosses link or reparse point");
        await Assert.That(attempts).IsEqualTo(1);
        await Assert.That(disk.File.ReadAllText(target)).IsEqualTo("original");
    }

    [Test]
    public async Task Scenario_InitializationWhenAnotherWriterCreatesLockFile_LeavesTheirFile()
    {
        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        disk.Directory.CreateDirectory(project);
        var lockPath = disk.Path.Combine(project, ProjectStateStore.LockFileName);
        var fileSystem = new FaultInjectingFileSystem(disk);
        fileSystem.BeforeMove = (_, destination, _) =>
        {
            if (string.Equals(destination, lockPath, StringComparison.Ordinal))
            {
                disk.File.WriteAllText(lockPath, "written by another writer");
            }
        };

        var initialized = await new ProjectStateStore(fileSystem).InitializeAsync(project);

        await Assert.That(initialized.IsSuccess).IsFalse();
        await Assert.That(disk.File.ReadAllText(lockPath)).IsEqualTo("written by another writer");
        await Assert
            .That(
                disk.File.Exists(
                    disk.Path.Combine(project, ProjectStateStore.ConfigurationFileName)
                )
            )
            .IsFalse();
        await Assert.That(disk.Directory.GetFiles(project, "*.tmp")).IsEmpty();
    }

    [Test]
    public async Task Scenario_InitializationWhenAnotherWriterReplacesConfiguration_LeavesTheirFile()
    {
        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        disk.Directory.CreateDirectory(project);
        var configPath = disk.Path.Combine(project, ProjectStateStore.ConfigurationFileName);
        var lockPath = disk.Path.Combine(project, ProjectStateStore.LockFileName);
        var fileSystem = new FaultInjectingFileSystem(disk);
        byte[] replacement = [];
        fileSystem.BeforeMove = (_, destination, _) =>
        {
            if (string.Equals(destination, lockPath, StringComparison.Ordinal))
            {
                // Identical decoded text, different bytes.
                replacement =
                [
                    .. Encoding.UTF8.GetPreamble(),
                    .. disk.File.ReadAllBytes(configPath),
                ];
                disk.File.Delete(configPath);
                disk.File.WriteAllBytes(configPath, replacement);
                throw new IOException("original initialization error");
            }
        };

        var initialized = await new ProjectStateStore(fileSystem).InitializeAsync(project);

        await Assert.That(initialized.IsSuccess).IsFalse();
        await Assert.That(disk.File.Exists(configPath)).IsTrue();
        await Assert.That(disk.File.ReadAllBytes(configPath).SequenceEqual(replacement)).IsTrue();
        await Assert
            .That(initialized.Error)
            .StartsWith("Unable to initialize project state: original initialization error");
        await Assert.That(initialized.Error).Contains("Left lunapack.yml in place");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Scenario_InitializationCleanupFails_PreservesOriginalWriteError(
        bool cleanupUnsupported
    )
    {
        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        disk.Directory.CreateDirectory(project);
        var configPath = disk.Path.Combine(project, ProjectStateStore.ConfigurationFileName);
        var lockPath = disk.Path.Combine(project, ProjectStateStore.LockFileName);
        var fileSystem = new FaultInjectingFileSystem(disk);
        var stagedLockName = string.Empty;
        fileSystem.BeforeMove = (source, destination, _) =>
        {
            if (string.Equals(destination, lockPath, StringComparison.Ordinal))
            {
                stagedLockName = disk.Path.GetFileName(source);
                throw new IOException("original initialization error");
            }
        };
        fileSystem.BeforeDelete = path =>
        {
            if (
                string.Equals(path, configPath, StringComparison.Ordinal)
                || path.EndsWith(".tmp", StringComparison.Ordinal)
            )
            {
                throw cleanupUnsupported
                    ? new NotSupportedException("cleanup denied")
                    : new UnauthorizedAccessException("cleanup denied");
            }
        };

        var initialized = await new ProjectStateStore(fileSystem).InitializeAsync(project);

        await Assert.That(initialized.IsSuccess).IsFalse();
        await Assert
            .That(initialized.Error)
            .StartsWith("Unable to initialize project state: original initialization error");
        await Assert
            .That(initialized.Error)
            .Contains("Could not remove lunapack.yml: cleanup denied");
        await Assert.That(initialized.Error).Contains($"'{stagedLockName}'");
        await Assert.That(disk.File.Exists(lockPath)).IsFalse();
    }

    [Test]
    public async Task Scenario_SaveWhenTemporaryFileCannotBeDeleted_ReportsItsName()
    {
        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        disk.Directory.CreateDirectory(project);
        var fileSystem = new FaultInjectingFileSystem(disk);
        var stagedConfig = string.Empty;
        fileSystem.BeforeMove = (source, _, _) =>
        {
            stagedConfig = source;
            throw new IOException("original state write error");
        };
        fileSystem.BeforeDelete = path =>
        {
            if (string.Equals(path, stagedConfig, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("temp cleanup denied");
            }
        };

        var saved = await new ProjectStateStore(fileSystem).SaveAsync(project, CreateState());

        await Assert.That(saved.IsSuccess).IsFalse();
        await Assert.That(disk.File.Exists(stagedConfig)).IsTrue();
        await Assert
            .That(saved.Error)
            .StartsWith("Unable to write project state: original state write error");
        await Assert.That(saved.Error).Contains($"'{disk.Path.GetFileName(stagedConfig)}'");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Scenario_ReplaceWhenTemporaryFileCannotBeDeleted_ReportsItsRelativePath(
        bool cleanupUnsupported
    )
    {
        var disk = new MockFileSystem();
        var project = disk.Path.GetFullPath("project");
        var target = disk.Path.Combine(project, "managed", "file.txt");
        disk.AddFile(target, new MockFileData("original"));
        var fileSystem = new FaultInjectingFileSystem(disk);
        var stagedFile = string.Empty;
        fileSystem.BeforeMove = (source, _, _) =>
        {
            stagedFile = source;
            throw new IOException("original managed write error");
        };
        fileSystem.BeforeDelete = _ =>
        {
            throw cleanupUnsupported
                ? new NotSupportedException("temp cleanup unsupported")
                : new UnauthorizedAccessException("temp cleanup denied");
        };

        var failure = Assert.Throws<IOException>(() =>
            ProjectMutationPathSecurity.ReplaceFile(fileSystem, project, target, "updated"u8)
        );

        await Assert.That(disk.File.Exists(stagedFile)).IsTrue();
        await Assert.That(failure.Message).StartsWith("original managed write error");
        await Assert
            .That(failure.Message)
            .Contains($"'managed/{disk.Path.GetFileName(stagedFile)}'");
    }

    private static FileStream OpenSharedReader(string path) =>
        File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static ProjectState CreateState() =>
        new()
        {
            Configuration = new ProjectConfiguration { SchemaVersion = 1 },
            LockFile = new ProjectLockFile { SchemaVersion = 1 },
        };
}
