using System.CommandLine;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Commands;

namespace Lunapack.Cli.UnitTests.Sources;

public sealed class ProjectSourceRegistryTests
{
    [Test]
    public async Task Get_WhenKindRegistered_ReturnsRegisteredCapability()
    {
        var git = new TestCapability(ProjectSourceKind.Git);
        var registry = new ProjectSourceRegistry<TestCapability>([git]);
        var source = new ProjectConfiguration.GitSource
        {
            Name = "packs",
            Url = "https://example.test/packs.git",
        };

        await Assert.That(registry.Get(source)).IsSameReferenceAs(git);
        await Assert.That(registry.Get(ProjectSourceKind.Git)).IsSameReferenceAs(git);
    }

    [Test]
    public async Task Get_WhenKindMissing_ThrowsDescriptiveError()
    {
        var registry = new ProjectSourceRegistry<TestCapability>([]);
        var source = new ProjectConfiguration.OciSource
        {
            Name = "registry",
            Url = "https://registry.example.test",
        };

        var exception = Assert.Throws<InvalidOperationException>(() => registry.Get(source));

        await Assert.That(exception!.Message).Contains("Oci");
    }

    [Test]
    public void Constructor_WhenKindRegisteredTwice_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _ = new ProjectSourceRegistry<TestCapability>([
                new TestCapability(ProjectSourceKind.Local),
                new TestCapability(ProjectSourceKind.Local),
            ])
        );
    }

    [Test]
    public async Task GetRequired_WhenRegistrationIsMissing_ThrowsDescriptiveError()
    {
        var registry = new ProjectSourceRegistry<TestCapability>([
            new TestCapability(ProjectSourceKind.Local),
        ]);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            registry.GetRequired(ProjectSourceKindMap.SupportedKinds)
        );

        await Assert.That(exception!.Message).Contains("Git");
    }

    [Test]
    public async Task GetRequired_WhenAllKindsAreRegistered_PreservesRequestedOrder()
    {
        var git = new TestCapability(ProjectSourceKind.Git);
        var local = new TestCapability(ProjectSourceKind.Local);
        var oci = new TestCapability(ProjectSourceKind.Oci);
        var registry = new ProjectSourceRegistry<TestCapability>([oci, local, git]);

        var capabilities = registry.GetRequired(ProjectSourceKindMap.SupportedKinds);

        await Assert.That(capabilities.SequenceEqual([local, git, oci])).IsTrue();
    }

    [Test]
    public async Task CreateCommand_WhenSupportedProviderIsMissing_ThrowsDescriptiveError()
    {
        using var workspace = new TestWorkspace();
        var console = TestConsole.Create();
        var handler = new SourceCommandHandler(
            workspace.FileSystem,
            workspace.StateStore,
            new WorkspaceDirectoryResolver(workspace.FileSystem),
            new NextStepAdvisor(workspace.FileSystem, workspace.StateStore),
            new NextStepRenderer(console),
            console,
            [
                new TestSourceAddCommandProvider(ProjectSourceKind.Local),
                new TestSourceAddCommandProvider(ProjectSourceKind.Git),
            ]
        );

        var exception = Assert.Throws<InvalidOperationException>(() =>
            handler.CreateCommand(workspace.Path, new Option<string?>("--workspace"))
        );

        await Assert.That(exception!.Message).Contains("Oci");
    }

    private sealed record TestCapability(ProjectSourceKind Kind) : IProjectSourceCapability;

    private sealed record TestSourceAddCommandProvider(ProjectSourceKind Kind)
        : ISourceAddCommandProvider
    {
        public IReadOnlyList<Command> CreateCommands(
            string projectDirectory,
            Option<string?> workspaceOption,
            Argument<string> sourceNameArgument
        ) => [];
    }
}
