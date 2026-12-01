using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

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

    private sealed record TestCapability(ProjectSourceKind Kind) : IProjectSourceCapability;
}
