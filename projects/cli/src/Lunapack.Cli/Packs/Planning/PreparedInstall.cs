using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

internal abstract record PreparedInstall
{
    internal sealed record DependencyPromotion(ProjectState State, PackReference SelectedRelease)
        : PreparedInstall;
}
