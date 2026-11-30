using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitPackMaterialization(
    ResolvedPackGraph graph,
    LunapackTemporaryWorkspace workspace
) : IAsyncDisposable
{
    public ResolvedPackGraph Graph { get; } = graph;

    public ValueTask DisposeAsync()
    {
        workspace.Dispose();
        return ValueTask.CompletedTask;
    }
}
