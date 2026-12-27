using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;

namespace Lunapack.Cli.Packs.Planning;

internal sealed record PackUpdatePlan(
    IReadOnlyList<PlannedPackUpdateAction> Actions,
    LifecycleDryRunPlan? Lifecycle = null,
    ExternalSourceRequirementPlan? ExternalSources = null
)
{
    public IReadOnlyList<ManagedFileRemapping> Remappings { get; init; } = [];

    public IReadOnlyList<string> SkippedExistingTargets { get; init; } = [];

    /// <summary>
    /// Gets the locally modified targets that stay as they are without a planned action.
    /// </summary>
    public IReadOnlyList<KeptManagedFile> KeptLocalChanges { get; init; } = [];

    public IReadOnlyList<PackRename> Renames { get; init; } = [];
}
