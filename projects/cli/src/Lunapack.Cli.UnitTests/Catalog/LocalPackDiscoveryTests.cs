using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Sources;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Catalog;

public sealed class LocalPackDiscoveryTests
{
    [Test]
    public async Task Browse_WhenSnapshotReadFails_WarnsAndContinuesButLimitsStillFail()
    {
        var root = Path.GetFullPath("catalog");
        var broken = Path.Combine(root, "broken", "pack.yml");
        var valid = Path.Combine(root, "valid", "pack.yml");
        var inner = new MockFileSystem();
        const string manifest = "id: example\nversion: 1.0.0\nauthor: author\nlicense: MIT\n";
        inner.AddFile(broken, new MockFileData(manifest));
        inner.AddFile(valid, new MockFileData(manifest));
        var fileSystem = new FaultInjectingFileSystem(inner)
        {
            BeforeGetAttributes = path =>
            {
                if (string.Equals(path, broken, StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException("secret exception detail");
                }
            },
        };
        var terminal = new Spectre.Console.Testing.TestConsole();
        var discovery = new LocalPackDiscovery(
            fileSystem,
            new CliConsole(terminal, CliLogLevel.Info)
        );
        var identity = ConfiguredSourceIdentity.CreateLocal(root);

        var result = await discovery.BrowseAsync(root, 0, "local", identity);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Count).IsEqualTo(1);
        await Assert.That(terminal.Output).Contains("could not be read");
        await Assert.That(terminal.Output).DoesNotContain("secret exception detail");
        await Assert.That(terminal.Output).DoesNotContain(root);

        var limited = await discovery.BrowseAsync(
            root,
            0,
            "local",
            identity,
            ResourceLimits.Default with
            {
                PackManifestBytes = 1,
            }
        );
        await Assert
            .That(limited.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
    }
}
