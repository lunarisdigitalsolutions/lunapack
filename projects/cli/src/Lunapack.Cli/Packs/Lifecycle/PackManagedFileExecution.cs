using System.Diagnostics;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.ManagedFiles.Strategies;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Lifecycle;

internal sealed class PackManagedFileExecution(
    IFileSystem fileSystem,
    PackUpdateTransaction updateTransaction,
    CliConsole console
)
{
    public ManifestOperationResult<PackUpdateTransaction.Rollback> ApplyManagedUpdate(
        string projectDirectory,
        PackUpdatePlan updatePlan,
        Action<TimeSpan>? onManagedFileChangesApplied,
        Action<PackUpdatePlan>? onUpdateApplied
    )
    {
        var mutationStartedAt = Stopwatch.GetTimestamp();
        var appliedUpdate = updateTransaction.Apply(projectDirectory, updatePlan);
        if (appliedUpdate.Value is not { } rollback)
        {
            return ManifestOperationResult<PackUpdateTransaction.Rollback>.Failure(
                appliedUpdate.Error ?? "Unable to apply pack update."
            );
        }

        onManagedFileChangesApplied?.Invoke(Stopwatch.GetElapsedTime(mutationStartedAt));
        onUpdateApplied?.Invoke(updatePlan);
        return ManifestOperationResult<PackUpdateTransaction.Rollback>.Success(rollback);
    }

    /// <summary>
    /// Repeats the path check that the removal makes for each file, so that a preview does not
    /// promise a removal that the command refuses.
    /// </summary>
    public string? FindUnsafeRemovalPath(string projectDirectory, PackUninstallPlan plan)
    {
        try
        {
            foreach (var file in plan.Files.Where(file => file.Kind is not null))
            {
                ResolveRemovalPath(projectDirectory, file.ManagedFile);
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"Unable to uninstall pack: {exception.Message}";
        }
    }

    public ManifestOperationResult<bool> ApplyRemovals(
        IReadOnlyList<PlannedManagedFileRemoval> removals,
        string projectDirectory,
        ProjectLockFile lockFile,
        ICollection<PackLifecycleCompensation.ManagedFileSnapshot> snapshots
    )
    {
        foreach (var removal in removals)
        {
            var appliedRemoval = ApplyRemoval(removal, projectDirectory, lockFile, snapshots);
            if (!appliedRemoval.IsSuccess)
            {
                return appliedRemoval;
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<bool> ApplyRemoval(
        PlannedManagedFileRemoval removal,
        string projectDirectory,
        ProjectLockFile lockFile,
        ICollection<PackLifecycleCompensation.ManagedFileSnapshot> snapshots
    )
    {
        var managedFile = removal.ManagedFile;
        var targetPath = ResolveRemovalPath(projectDirectory, managedFile);
        if (!fileSystem.File.Exists(targetPath))
        {
            console.Warning(
                $"Managed target '{managedFile.TargetPath}' is missing during uninstall; removing ownership state."
            );
            return ManifestOperationResult<bool>.Success(true);
        }

        var targetContents = fileSystem.File.ReadAllBytes(targetPath);
        snapshots.Add(
            new PackLifecycleCompensation.ManagedFileSnapshot(targetPath, targetContents)
        );
        if (removal.Kind == ManagedFileRemovalKind.Delete)
        {
            fileSystem.File.Delete(targetPath);
            console.Debug($"Deleted managed file '{managedFile.TargetPath}'.");
            return ManifestOperationResult<bool>.Success(true);
        }

        return ApplySectionRemoval(
            managedFile,
            projectDirectory,
            targetPath,
            targetContents,
            lockFile
        );
    }

    private ManifestOperationResult<bool> ApplySectionRemoval(
        ProjectLockFile.ManagedFile managedFile,
        string projectDirectory,
        string targetPath,
        byte[] targetContents,
        ProjectLockFile lockFile
    )
    {
        var updatedContents = MergeSectionManagedFileStrategy.RemoveSection(
            targetContents,
            managedFile.Content
        );
        if (updatedContents.Value is not { } contents)
        {
            return ManifestOperationResult<bool>.Failure(
                updatedContents.Error ?? "Unable to remove managed section."
            );
        }

        ProjectMutationPathSecurity.ReplaceFile(fileSystem, projectDirectory, targetPath, contents);
        console.Debug($"Removed managed section from '{managedFile.TargetPath}'.");
        PackResultingStatePlanner.UpdateManagedFileHash(
            fileSystem,
            lockFile,
            managedFile.TargetPath,
            contents
        );
        return ManifestOperationResult<bool>.Success(true);
    }

    private string ResolveRemovalPath(
        string projectDirectory,
        ProjectLockFile.ManagedFile managedFile
    )
    {
        var targetPath = fileSystem.Path.GetFullPath(managedFile.TargetPath, projectDirectory);
        ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, projectDirectory, targetPath);
        return targetPath;
    }
}
