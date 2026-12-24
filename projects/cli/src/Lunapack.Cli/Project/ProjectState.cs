using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;

namespace Lunapack.Cli.Project;

internal sealed record ProjectState
{
    /// <summary>
    /// The persisted state before <see cref="Renames"/> were applied in memory, for rollback.
    /// </summary>
    public ProjectState? BeforeRenames { get; init; }

    public required ProjectConfiguration Configuration { get; init; }

    public ResourceLimits EffectiveResourceLimits { get; init; } = ResourceLimits.Default;

    public required ProjectLockFile LockFile { get; init; }

    /// <summary>Pack renames applied to this state that are not persisted yet.</summary>
    public IReadOnlyList<PackRename> Renames { get; init; } = [];
}
