using Lunapack.Cli.Cache;

namespace Lunapack.Cli.Packs.ExternalSources;

internal sealed class ExternalSourceMaterialization(
    ExternalContentRoots roots,
    LunapackTemporaryWorkspace workspace
) : IAsyncDisposable
{
    public ExternalContentRoots Roots { get; } = roots;

    public ValueTask DisposeAsync()
    {
        workspace.Dispose();
        return ValueTask.CompletedTask;
    }
}
