using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Lifecycle;

internal sealed class PackLifecycleCompensation(
    IFileSystem fileSystem,
    IProjectStateStore projectStateStore,
    CliConsole console
)
{
    public async Task<PackUpdateRollbackResult> RestoreFailedUpdateAsync(
        string projectDirectory,
        ProjectState state,
        bool isCheckpointPersisted,
        bool isPersisted,
        ManifestSnapshot manifestSnapshot,
        PackUpdateTransaction.Rollback rollback
    )
    {
        if (isPersisted)
        {
            return new PackUpdateRollbackResult([]);
        }

        if (isCheckpointPersisted)
        {
            var restoredState = await projectStateStore.SaveAsync(
                projectDirectory,
                state.BeforeRenames ?? state
            );
            if (!restoredState.IsSuccess)
            {
                console.Error(
                    restoredState.Error
                        ?? "Unable to restore project state after lifecycle failure."
                );
            }
        }

        RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
        return rollback.TryRestore();
    }

    public async Task RestoreFailedUninstallAsync(
        string projectDirectory,
        ProjectState previousState,
        IReadOnlyList<ManagedFileSnapshot> snapshots,
        UninstallTransactionState transaction,
        ManifestSnapshot manifestSnapshot
    )
    {
        if (transaction.IsPersisted)
        {
            return;
        }

        if (transaction.IsCheckpointPersisted)
        {
            var restoredState = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
                projectDirectory,
                previousState.BeforeRenames ?? previousState
            );
            if (!restoredState.IsSuccess)
            {
                console.Error(
                    restoredState.Error
                        ?? "Unable to restore project state after uninstall hook failure."
                );
            }
        }

        RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
        RestoreManagedFiles(projectDirectory, snapshots);
    }

    private void RestoreManagedFiles(
        string projectDirectory,
        IReadOnlyList<ManagedFileSnapshot> snapshots
    )
    {
        foreach (var snapshot in snapshots)
        {
            ProjectMutationPathSecurity.ReplaceFile(
                fileSystem,
                projectDirectory,
                snapshot.Path,
                snapshot.Contents
            );
        }
    }

    public ManifestSnapshot CreateManifestSnapshot(string projectDirectory)
    {
        var path = fileSystem.Path.Combine(
            projectDirectory,
            ProjectStateStore.ConfigurationFileName
        );
        return new ManifestSnapshot(path, fileSystem.File.ReadAllBytes(path));
    }

    public void RestoreManifestSnapshot(string projectDirectory, ManifestSnapshot snapshot)
    {
        try
        {
            ProjectMutationPathSecurity.ReplaceFile(
                fileSystem,
                projectDirectory,
                snapshot.Path,
                snapshot.Contents
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            console.Error($"Unable to restore lunapack.yml: {exception.Message}");
        }
    }

    internal sealed record ManagedFileSnapshot(string Path, byte[] Contents);

    internal sealed record ManifestSnapshot(string Path, byte[] Contents)
    {
        public ManifestOperationResult<bool> Verify(IFileSystem fileSystem)
        {
            var manifestIsUnchanged =
                fileSystem.File.Exists(Path)
                && fileSystem.File.ReadAllBytes(Path).SequenceEqual(Contents);
            if (manifestIsUnchanged)
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            var projectDirectory = fileSystem.Path.GetDirectoryName(Path)
                ?? throw new IOException("Project manifest has no parent directory.");
            ProjectMutationPathSecurity.ReplaceFile(fileSystem, projectDirectory, Path, Contents);
            return ManifestOperationResult<bool>.Failure(
                $"Lifecycle hook changed '{ProjectStateStore.ConfigurationFileName}'; original contents were restored."
            );
        }
    }

    internal sealed class UninstallTransactionState
    {
        public bool IsCheckpointPersisted { get; set; }

        public bool IsPersisted { get; set; }
    }
}
