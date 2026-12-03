using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles.Strategies;

internal sealed class CopyFailIfExistsManagedFileStrategy : IManagedFileStrategy
{
    public string Method => "fail-if-exists";

    public bool IsMerge => false;

    public bool StoresSectionEvidence => false;

    public ManagedFileRemovalKind? RemovalKind => ManagedFileRemovalKind.Delete;

    public string Type => "copy";

    public ManifestOperationResult<PlannedPackUpdateAction> CreateUpdateAction(
        PlannedManagedFile managedFile,
        ProjectLockFile.ManagedFile? previousManagedFile,
        byte[] targetContents,
        Func<string, string> createBackupPath
    ) =>
        ManifestOperationResult<PlannedPackUpdateAction>.Failure(
            $"Managed target '{managedFile.TargetPathRelativeToProject}' already exists."
        );
}
