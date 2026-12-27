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
    public async Task Browse_InvalidManifests_UsesSafeRelativeDirectoriesOrOpaqueIdentifiers()
    {
        var root = Path.GetFullPath("catalog");
        var fileSystem = new MockFileSystem();
        foreach (
            var directory in new[]
            {
                "base",
                "other",
                "api-token-secret",
                "bad$name",
                "feature/1.0.0",
            }
        )
        {
            fileSystem.AddFile(
                Path.Combine(root, directory, "pack.yml"),
                new MockFileData("id: [")
            );
        }

        fileSystem.AddFile(
            Path.Combine(root, "valid", "pack.yml"),
            new MockFileData("id: example\nversion: 1.0.0\nauthor: author\nlicense: MIT\n")
        );
        var terminal = new Spectre.Console.Testing.TestConsole();
        var discovery = new LocalPackDiscovery(
            fileSystem,
            new CliConsole(terminal, CliLogLevel.Info)
        );

        var result = await discovery.BrowseAsync(
            root,
            0,
            "local",
            ConfiguredSourceIdentity.CreateLocal(root)
        );

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value!.Count).IsEqualTo(1);
        await Assert.That(terminal.Output).Contains("pack directory base");
        await Assert.That(terminal.Output).Contains("pack directory other");
        await Assert.That(terminal.Output).Contains("pack directory feature/1.0.0");
        await Assert.That(terminal.Output).Contains("identifier ");
        await Assert.That(terminal.Output).DoesNotContain("api-token-secret");
        await Assert.That(terminal.Output).DoesNotContain("bad$name");
        await Assert.That(terminal.Output).DoesNotContain(root);
        await Assert.That(terminal.Output).DoesNotContain("id: [");
    }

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
