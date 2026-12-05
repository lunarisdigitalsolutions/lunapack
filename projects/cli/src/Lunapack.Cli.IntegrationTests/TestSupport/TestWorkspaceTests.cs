namespace Lunapack.Cli.IntegrationTests;

public sealed class TestWorkspaceTests
{
    [Test]
    public async Task Dispose_WhenReadOnlySnapshotRemains_RemovesWorkspace()
    {
        var workspace = new TestWorkspace();
        var snapshot = Path.Combine(workspace.Path, "snapshots", "example");
        Directory.CreateDirectory(snapshot);
        var file = Path.Combine(snapshot, "pack.yml");
        await File.WriteAllTextAsync(file, "id: example");

        try
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(file, FileAttributes.ReadOnly);
            }
            else
            {
                File.SetUnixFileMode(snapshot, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            workspace.Dispose();
            await Assert.That(Directory.Exists(workspace.Path)).IsFalse();
        }
        finally
        {
            if (!OperatingSystem.IsWindows() && Directory.Exists(snapshot))
            {
                File.SetUnixFileMode(
                    snapshot,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                );
            }

            workspace.Dispose();
        }
    }
}
