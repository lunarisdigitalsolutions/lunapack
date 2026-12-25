using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

/// <param name="Kind">How the content is removed, or null when the file stays.</param>
/// <param name="IsShared">Whether a pack that stays installed records the same target.</param>
internal sealed record PlannedManagedFileRemoval(
    ManagedRootOwner Owner,
    ProjectLockFile.ManagedFile ManagedFile,
    ManagedFileRemovalKind? Kind,
    bool IsShared,
    bool Exists,
    bool WasModified
)
{
    public ManagedFileRemovalAction Action =>
        !Exists
            ? ManagedFileRemovalAction.Forget
            : Kind switch
            {
                ManagedFileRemovalKind.Delete => ManagedFileRemovalAction.Delete,
                ManagedFileRemovalKind.RemoveSection => ManagedFileRemovalAction.RemoveSection,
                _ => ManagedFileRemovalAction.Retain,
            };
}
