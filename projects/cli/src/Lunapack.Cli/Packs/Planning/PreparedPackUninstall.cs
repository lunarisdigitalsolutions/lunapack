using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.Planning;

/// <param name="State">The state before the removal, with renames applied.</param>
/// <param name="Hooks">The hooks to authorize, or null when no uninstall hook applies.</param>
/// <param name="Materialization">
/// The snapshot that contains the hook files. The caller disposes it after the hooks ran.
/// </param>
internal sealed record PreparedPackUninstall(
    ProjectState State,
    PackUninstallPlan Plan,
    PreparedPackUninstall.HookPlan? Hooks,
    GitPackMaterialization? Materialization
)
{
    internal sealed record HookPlan(PackLifecyclePlan Lifecycle, ResolvedPackParameters Parameters);
}
