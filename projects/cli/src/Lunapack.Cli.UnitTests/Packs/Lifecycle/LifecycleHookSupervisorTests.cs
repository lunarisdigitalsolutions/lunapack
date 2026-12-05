using System.Text;
using Lunapack.Cli.Packs.Lifecycle;

namespace Lunapack.Cli.UnitTests.Packs.Lifecycle;

public sealed class LifecycleHookSupervisorTests
{
    [Test]
    public async Task IsAbortRequestedAsync_WhenAbortWriterIsOpen_ReadsRequest()
    {
        using var workspace = new TestWorkspace();
        var controlPath = Path.Combine(workspace.Path, "control.txt");
        await using var writer = workspace.FileSystem.File.Open(
            controlPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.Read
        );
        await writer.WriteAsync(Encoding.UTF8.GetBytes(LifecycleHookSupervisor.AbortCommand));
        await writer.FlushAsync();

        await Assert
            .That(
                await LifecycleHookSupervisor.IsAbortRequestedAsync(
                    workspace.FileSystem,
                    controlPath
                )
            )
            .IsTrue();
    }
}
