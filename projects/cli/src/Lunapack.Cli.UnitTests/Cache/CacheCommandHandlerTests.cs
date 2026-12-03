using System.CommandLine;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Application;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CacheCommandHandlerTests
{
    [Test]
    public async Task Info_WhenEntryExists_RendersPathSizeAgeAndState()
    {
        var fixture = CreateFixture(interactive: false);
        fixture.AddEntry("0123456789abcdef0123456789abcdef", [1, 2, 3], TimeSpan.FromDays(2));

        var exitCode = await InvokeAsync(fixture, ["cache", "info"]);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.Console.Output).Contains(fixture.Root);
        await Assert.That(fixture.Console.Output).Contains("3 B");
        await Assert.That(fixture.Console.Output).Contains("2d 0h old");
        await Assert.That(fixture.Console.Output).Contains("[inactive]");
    }

    [Test]
    public async Task Clean_WhenConfirmationDefaultsToNo_LeavesEntry()
    {
        var fixture = CreateFixture(interactive: true);
        var entryPath = fixture.AddEntry(
            "0123456789abcdef0123456789abcdef",
            [1],
            TimeSpan.FromDays(10)
        );
        fixture.Console.Input.PushKey(ConsoleKey.Enter);

        var exitCode = await InvokeAsync(fixture, ["cache", "clean"]);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.FileSystem.Directory.Exists(entryPath)).IsTrue();
        await Assert.That(fixture.Console.Output).Contains("cancelled");
    }

    [Test]
    public async Task Clean_WhenNonInteractiveAndUnconfirmed_DeletesNothing()
    {
        var fixture = CreateFixture(interactive: false);
        var entryPath = fixture.AddEntry(
            "0123456789abcdef0123456789abcdef",
            [1],
            TimeSpan.FromDays(10)
        );

        var exitCode = await InvokeAsync(fixture, ["cache", "clean"]);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.FileSystem.Directory.Exists(entryPath)).IsTrue();
        await Assert.That(fixture.Console.Output).Contains("requires confirmation");
    }

    [Test]
    public async Task Clean_WhenYesIsSupplied_RemovesOnlySelectedEntry()
    {
        var fixture = CreateFixture(interactive: false);
        var entryPath = fixture.AddEntry(
            "0123456789abcdef0123456789abcdef",
            [1],
            TimeSpan.FromDays(10)
        );
        var foreignPath = fixture.FileSystem.Path.Combine(fixture.Root, "keep.txt");
        fixture.FileSystem.AddFile(foreignPath, "keep");

        var exitCode = await InvokeAsync(fixture, ["cache", "clean", "--yes"]);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.FileSystem.Directory.Exists(entryPath)).IsFalse();
        await Assert.That(fixture.FileSystem.File.Exists(foreignPath)).IsTrue();
        await Assert.That(fixture.Console.Output).Contains("1 removed");
    }

    [Test]
    public async Task Prune_WhenAgeBoundaryMatches_RemovesOnlyOldEntry()
    {
        var fixture = CreateFixture(interactive: false);
        var oldPath = fixture.AddEntry(
            "0123456789abcdef0123456789abcdef",
            [1],
            TimeSpan.FromDays(7)
        );
        var recentPath = fixture.AddEntry(
            "abcdef0123456789abcdef0123456789",
            [2],
            TimeSpan.FromDays(6)
        );

        var exitCode = await InvokeAsync(fixture, ["cache", "prune", "--days", "7", "--yes"]);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.FileSystem.Directory.Exists(oldPath)).IsFalse();
        await Assert.That(fixture.FileSystem.Directory.Exists(recentPath)).IsTrue();
    }

    [Test]
    public async Task Prune_WhenDaysIsNegative_FailsWithoutInspecting()
    {
        var fixture = CreateFixture(interactive: false);
        var exitCode = await InvokeAsync(fixture, ["cache", "prune", "--days", "-1", "--yes"]);

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(fixture.Console.Output).Contains("non-negative");
        await Assert.That(fixture.FileSystem.Directory.Exists(fixture.Root)).IsFalse();
    }

    [Test]
    public async Task CliApplication_WhenCacheInfoRuns_DoesNotResolvePreferences()
    {
        var fixture = CreateFixture(interactive: false);
        fixture.FileSystem.AddFile(
            fixture.FileSystem.Path.Combine(fixture.ProjectDirectory, "lunapack.yml"),
            "not: [valid"
        );
        var application = new CliApplication(
            fixture.FileSystem,
            fixture.Console,
            cacheCommandHandler: fixture.Handler
        );

        var exitCode = await application.RunAsync(["cache", "info"], fixture.ProjectDirectory);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(fixture.Console.Output).Contains(fixture.Root);
    }

    private static CacheCommandFixture CreateFixture(bool interactive)
    {
        var fileSystem = new MockFileSystem();
        var projectDirectory = fileSystem.Path.Combine(
            fileSystem.Path.GetTempPath(),
            "cache-command-project"
        );
        var root = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "cache-command-root");
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var console = new SpectreTestConsole();
        console.Profile.Width = 500;
        console.Profile.Capabilities.Interactive = interactive;
        var cliConsole = new CliConsole(console, CliLogLevel.Info);
        var location = new CacheLocation(CacheLocationKind.Operations, root);
        var inventory = new CacheInventoryService(
            fileSystem,
            new FixedTimeProvider(now),
            _ => [location]
        );
        var cleanup = new CacheCleanupService(
            fileSystem,
            inventory,
            new CacheEntryRemover(fileSystem, new NoOpSnapshotSecurity())
        );
        var handler = new CacheCommandHandler(
            inventory,
            cleanup,
            new WorkspaceDirectoryResolver(fileSystem),
            cliConsole
        );
        return new(fileSystem, projectDirectory, root, now, console, handler);
    }

    private static async Task<int> InvokeAsync(CacheCommandFixture fixture, string[] arguments)
    {
        var root = new RootCommand();
        var workspaceOption = new Option<string?>("--workspace", "-w");
        root.Options.Add(workspaceOption);
        root.Add(fixture.Handler.CreateCommand(fixture.ProjectDirectory, workspaceOption));
        return await root.Parse(arguments).InvokeAsync();
    }

    private sealed record CacheCommandFixture(
        MockFileSystem FileSystem,
        string ProjectDirectory,
        string Root,
        DateTimeOffset Now,
        SpectreTestConsole Console,
        CacheCommandHandler Handler
    )
    {
        public string AddEntry(string name, byte[] contents, TimeSpan age)
        {
            var path = FileSystem.Path.Combine(Root, name);
            var filePath = FileSystem.Path.Combine(path, "content.bin");
            FileSystem.AddFile(filePath, new MockFileData(contents));
            FileSystem.Directory.SetLastWriteTimeUtc(path, (Now - age).UtcDateTime);
            FileSystem.File.SetLastWriteTimeUtc(filePath, (Now - age).UtcDateTime);
            return path;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class NoOpSnapshotSecurity : IOperationSnapshotSecurity
    {
        public void MakeReadOnly(IFileSystem fileSystem, string root) { }

        public void ApplyDirectory(string path) { }

        public Stream CreateFile(IFileSystem fileSystem, string path) =>
            fileSystem.File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public void PrepareForDelete(IFileSystem fileSystem, string root) { }
    }
}
