using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.ManagedFiles;

namespace Lunapack.Cli.Packs.Planning;

internal sealed class PackUpdateTransaction(IFileSystem fileSystem, CliConsole console)
{
    public ManifestOperationResult<Rollback> Apply(
        string projectDirectory,
        PackUpdatePlan updatePlan
    )
    {
        var rollback = new Rollback(fileSystem, console, projectDirectory);
        try
        {
            foreach (var action in updatePlan.Actions)
            {
                ValidateActionPath(projectDirectory, action);
            }

            foreach (var action in updatePlan.Actions)
            {
                ApplyAction(action, rollback);
            }

            return ManifestOperationResult<Rollback>.Success(rollback);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidOperationException
            )
        {
            var rollbackResult = rollback.TryRestore();
            return ManifestOperationResult<Rollback>.Failure(
                PackUpdateRollbackFormatter.Format(
                    $"Unable to apply pack update: {exception.Message}",
                    rollbackResult
                )
            );
        }
    }

    private void ValidateActionPath(string projectDirectory, PlannedPackUpdateAction action)
    {
        ProjectMutationPathSecurity.EnsureNoAliases(
            fileSystem,
            projectDirectory,
            action.TargetPath
        );
        if (action is BackupAndCopyManagedFileUpdateAction backupAction)
        {
            ProjectMutationPathSecurity.EnsureNoAliases(
                fileSystem,
                projectDirectory,
                backupAction.BackupPath
            );
        }
    }

    private void ApplyAction(PlannedPackUpdateAction action, Rollback rollback)
    {
        switch (action)
        {
            case SkipManagedFileUpdateAction:
                console.Verbose($"Skipped managed file '{action.TargetPathRelativeToProject}'.");
                return;
            case DeleteManagedFileUpdateAction deleteAction:
                DeleteTarget(deleteAction, rollback);
                return;
            case PreserveManagedFileUpdateAction:
                return;
            case BackupAndCopyManagedFileUpdateAction backupAction:
                BackupAndWrite(backupAction, rollback);
                return;
            default:
                WriteTarget(action, rollback);
                return;
        }
    }

    private void BackupAndWrite(BackupAndCopyManagedFileUpdateAction action, Rollback rollback)
    {
        rollback.Snapshot(action.TargetPath);
        CreateTargetDirectory(action.BackupPath, rollback);
        fileSystem.File.Move(action.TargetPath, action.BackupPath);
        rollback.TrackCreatedFile(action.BackupPath);
        console.Debug(
            $"Backed up managed file '{action.TargetPathRelativeToProject}' to '{action.BackupPath}'."
        );
        WriteTarget(action, rollback);
    }

    private void DeleteTarget(DeleteManagedFileUpdateAction action, Rollback rollback)
    {
        ProjectMutationPathSecurity.EnsureNoAliases(
            fileSystem,
            rollback.ProjectDirectory,
            action.TargetPath
        );
        if (!fileSystem.File.Exists(action.TargetPath))
        {
            throw new InvalidOperationException(
                $"Managed target '{action.TargetPathRelativeToProject}' changed after the update was planned."
            );
        }

        var plannedContents = fileSystem.File.ReadAllBytes(action.TargetPath);
        var currentSha256 = Convert.ToHexString(SHA256.HashData(plannedContents));
        if (
            !string.Equals(
                currentSha256,
                action.PlannedTargetSha256,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            throw new InvalidOperationException(
                $"Managed target '{action.TargetPathRelativeToProject}' changed after the update was planned."
            );
        }

        ProjectMutationPathSecurity.EnsureNoAliases(
            fileSystem,
            rollback.ProjectDirectory,
            action.TargetPath
        );
        var confirmedContents = fileSystem.File.ReadAllBytes(action.TargetPath);
        var confirmedSha256 = Convert.ToHexString(SHA256.HashData(confirmedContents));
        if (
            !string.Equals(
                confirmedSha256,
                action.PlannedTargetSha256,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            throw new InvalidOperationException(
                $"Managed target '{action.TargetPathRelativeToProject}' changed after the update was planned."
            );
        }

        rollback.Snapshot(action.TargetPath, confirmedContents);
        if (fileSystem.File.Exists(action.TargetPath))
        {
            fileSystem.File.Delete(action.TargetPath);
            console.Debug($"Deleted managed file '{action.TargetPath}'.");
        }
    }

    private void WriteTarget(PlannedPackUpdateAction action, Rollback rollback)
    {
        var contents =
            action.ResultingContents
            ?? throw new InvalidOperationException(
                $"Update action for '{action.TargetPathRelativeToProject}' has no resulting content."
            );
        rollback.Snapshot(action.TargetPath);
        CreateTargetDirectory(action.TargetPath, rollback);
        ProjectMutationPathSecurity.ReplaceFile(
            fileSystem,
            rollback.ProjectDirectory,
            action.TargetPath,
            contents
        );
        console.Debug($"Wrote managed file '{action.TargetPathRelativeToProject}'.");
    }

    private void CreateTargetDirectory(string targetPath, Rollback rollback)
    {
        var targetDirectory = fileSystem.Path.GetDirectoryName(targetPath);
        var missingDirectories = new Stack<string>();
        while (targetDirectory is not null && !fileSystem.Directory.Exists(targetDirectory))
        {
            missingDirectories.Push(targetDirectory);
            targetDirectory = fileSystem.Path.GetDirectoryName(targetDirectory);
        }

        foreach (var directory in missingDirectories)
        {
            fileSystem.Directory.CreateDirectory(directory);
            rollback.TrackCreatedDirectory(directory);
            console.Verbose($"Created directory '{directory}'.");
        }
    }

    internal sealed class Rollback(
        IFileSystem fileSystem,
        CliConsole console,
        string projectDirectory
    )
    {
        private readonly List<(string Path, string ProjectRelativePath)> _createdDirectories = [];
        private readonly List<(string Path, string ProjectRelativePath)> _createdFiles = [];
        private readonly HashSet<string> _createdFilePaths = new(
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );
        private readonly Dictionary<
            string,
            (string ProjectRelativePath, byte[] Contents)
        > _snapshots = new(ProjectPath.ProjectRelativePathComparer(fileSystem));

        public string ProjectDirectory { get; } = projectDirectory;

        public void Restore()
        {
            _ = Restore(stopOnFirstFailure: true);
        }

        public PackUpdateRollbackResult TryRestore() => Restore(stopOnFirstFailure: false);

        private PackUpdateRollbackResult Restore(bool stopOnFirstFailure)
        {
            var failures = new List<PackUpdateRollbackFailure>();
            RestoreCreatedFiles(failures, stopOnFirstFailure);
            RestoreSnapshots(failures, stopOnFirstFailure);
            RestoreCreatedDirectories(failures, stopOnFirstFailure);
            return new PackUpdateRollbackResult([.. failures]);
        }

        private void RestoreCreatedFiles(
            List<PackUpdateRollbackFailure> failures,
            bool stopOnFirstFailure
        )
        {
            foreach (
                var (createdFile, projectRelativePath) in _createdFiles.AsEnumerable().Reverse()
            )
            {
                TryRestoreEntry(
                    projectRelativePath,
                    failures,
                    stopOnFirstFailure,
                    () =>
                    {
                        ProjectMutationPathSecurity.EnsureNoAliases(
                            fileSystem,
                            ProjectDirectory,
                            createdFile
                        );
                        var attributes = GetAttributesIfPresent(createdFile);
                        if (attributes is null)
                        {
                            return;
                        }

                        if (attributes.Value.HasFlag(FileAttributes.Directory))
                        {
                            throw new IOException(
                                "Rollback expected a file but found a directory."
                            );
                        }

                        fileSystem.File.Delete(createdFile);
                        console.Verbose($"Removed file created during rollback '{createdFile}'.");
                    }
                );
            }
        }

        private void RestoreSnapshots(
            List<PackUpdateRollbackFailure> failures,
            bool stopOnFirstFailure
        )
        {
            foreach (var (path, (projectRelativePath, contents)) in _snapshots)
            {
                TryRestoreEntry(
                    projectRelativePath,
                    failures,
                    stopOnFirstFailure,
                    () =>
                    {
                        ProjectMutationPathSecurity.ReplaceFile(
                            fileSystem,
                            ProjectDirectory,
                            path,
                            contents
                        );
                        console.Verbose($"Restored managed file '{path}' from rollback snapshot.");
                    }
                );
            }
        }

        private void RestoreCreatedDirectories(
            List<PackUpdateRollbackFailure> failures,
            bool stopOnFirstFailure
        )
        {
            foreach (
                var (createdDirectory, projectRelativePath) in _createdDirectories
                    .AsEnumerable()
                    .Reverse()
            )
            {
                TryRestoreEntry(
                    projectRelativePath,
                    failures,
                    stopOnFirstFailure,
                    () =>
                    {
                        ProjectMutationPathSecurity.EnsureNoAliases(
                            fileSystem,
                            ProjectDirectory,
                            createdDirectory
                        );
                        var attributes = GetAttributesIfPresent(createdDirectory);
                        if (attributes is null)
                        {
                            return;
                        }

                        if (!attributes.Value.HasFlag(FileAttributes.Directory))
                        {
                            throw new IOException(
                                "Rollback expected a directory but found a file."
                            );
                        }

                        if (fileSystem.Directory.EnumerateFileSystemEntries(createdDirectory).Any())
                        {
                            throw new IOException(
                                "Directory remains non-empty after transaction rollback."
                            );
                        }

                        fileSystem.Directory.Delete(createdDirectory);
                        console.Verbose(
                            $"Removed directory created during rollback '{createdDirectory}'."
                        );
                    }
                );
            }
        }

        public void Snapshot(string path)
        {
            if (_snapshots.ContainsKey(path) || _createdFilePaths.Contains(path))
            {
                return;
            }

            if (fileSystem.File.Exists(path))
            {
                _snapshots.Add(
                    path,
                    (GetProjectRelativePath(path), fileSystem.File.ReadAllBytes(path))
                );
            }
            else
            {
                TrackCreatedFile(path);
            }
        }

        public void Snapshot(string path, byte[] contents)
        {
            if (!_createdFilePaths.Contains(path))
            {
                _snapshots.TryAdd(path, (GetProjectRelativePath(path), contents));
            }
        }

        public void TrackCreatedDirectory(string path) =>
            _createdDirectories.Add((path, GetProjectRelativePath(path)));

        public void TrackCreatedFile(string path)
        {
            if (_createdFilePaths.Add(path))
            {
                _createdFiles.Add((path, GetProjectRelativePath(path)));
            }
        }

        private string GetProjectRelativePath(string path)
        {
            var relativePath = fileSystem.Path.GetRelativePath(ProjectDirectory, path);
            var normalized = ProjectPath.NormalizeProjectRelativePath(
                fileSystem,
                ProjectDirectory,
                relativePath
            );
            if (normalized.Value is { } projectRelativePath)
            {
                return projectRelativePath;
            }

            throw new InvalidOperationException(
                normalized.Error ?? $"Unable to normalize rollback path '{relativePath}'."
            );
        }

        private FileAttributes? GetAttributesIfPresent(string path)
        {
            try
            {
                return fileSystem.File.GetAttributes(path);
            }
            catch (Exception exception)
                when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }

        private void TryRestoreEntry(
            string projectRelativePath,
            List<PackUpdateRollbackFailure> failures,
            bool stopOnFirstFailure,
            Action restore
        )
        {
            try
            {
                restore();
            }
            catch (Exception exception)
                when (!stopOnFirstFailure && exception is IOException or UnauthorizedAccessException
                )
            {
                failures.Add(
                    new PackUpdateRollbackFailure(
                        projectRelativePath,
                        SanitizeRestoreReason(exception.Message)
                    )
                );
            }
        }

        private string SanitizeRestoreReason(string reason)
        {
            var normalizedProjectDirectory = ProjectPath
                .Normalize(fileSystem.Path.GetFullPath(ProjectDirectory))
                .TrimEnd('/');
            var comparison =
                fileSystem.Path.DirectorySeparatorChar == '\\' || OperatingSystem.IsMacOS()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
            return ProjectPath
                .Normalize(reason)
                .Replace($"{normalizedProjectDirectory}/", string.Empty, comparison)
                .Replace(normalizedProjectDirectory, ".", comparison);
        }
    }
}
