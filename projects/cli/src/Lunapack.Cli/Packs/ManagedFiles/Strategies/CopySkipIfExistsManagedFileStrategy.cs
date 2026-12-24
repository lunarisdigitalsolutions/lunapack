using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles.Strategies;

internal sealed class CopySkipIfExistsManagedFileStrategy : IManagedFileStrategy
{
    public string Method => "skip-if-exists";

    public bool IsMerge => false;

    public bool StoresSectionEvidence => false;

    public bool KeepsUnmanagedTarget => true;

    public ManagedFileRemovalKind? RemovalKind => ManagedFileRemovalKind.Delete;

    public string Type => "copy";

    public ManifestOperationResult<PlannedPackUpdateAction> CreateUpdateAction(
        PlannedManagedFile managedFile,
        ProjectLockFile.ManagedFile? previousManagedFile,
        byte[] targetContents,
        Func<string, string> createBackupPath
    ) =>
        ManifestOperationResult<PlannedPackUpdateAction>.Success(
            new SkipManagedFileUpdateAction(managedFile, previousManagedFile, targetContents)
        );
}
