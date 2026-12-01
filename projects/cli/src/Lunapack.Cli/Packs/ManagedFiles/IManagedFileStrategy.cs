using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles;

internal interface IManagedFileStrategy
{
    string Method { get; }

    bool IsMerge { get; }

    bool StoresSectionEvidence { get; }

    ManagedFileRemovalKind? RemovalKind { get; }

    string Type { get; }

    ManifestOperationResult<PlannedPackUpdateAction> CreateUpdateAction(
        PlannedManagedFile managedFile,
        ProjectLockFile.ManagedFile? previousManagedFile,
        byte[] targetContents,
        Func<string, string> createBackupPath
    );
}
