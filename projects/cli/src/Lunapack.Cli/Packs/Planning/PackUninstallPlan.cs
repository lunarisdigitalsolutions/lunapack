using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

/// <param name="UnusedExternalSources">
/// Configured sources that lose their last consumer. They stay configured.
/// </param>
internal sealed record PackUninstallPlan(
    ProjectConfiguration.RequestedPack RequestedRoot,
    ProjectState NextState,
    IReadOnlyList<ProjectLockFile.ResolvedPack> RemovedPacks,
    IReadOnlyList<PlannedManagedFileRemoval> Files,
    IReadOnlyList<string> UnusedExternalSources
)
{
    /// <summary>
    /// Gets the requested pack when another pack requires it. It then stays installed, and only
    /// its entry in the project configuration is removed.
    /// </summary>
    public ProjectLockFile.ResolvedPack? KeptDependency =>
        NextState.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, RequestedRoot.Id, StringComparison.Ordinal)
        );

    public LifecycleDryRunPlan? Lifecycle { get; init; }

    /// <summary>
    /// Gets a value indicating whether the installed releases could not be loaded, so their
    /// uninstall hooks are unknown and do not run.
    /// </summary>
    public bool AreHooksUnavailable { get; init; }
}
