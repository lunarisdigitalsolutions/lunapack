using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Links;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class CacheLocationCatalogTests
{
    [Test]
    [Arguments("Windows", "C:\\Users\\luna\\AppData\\Local", "/home/luna")]
    [Arguments("MacOs", "C:\\Users\\luna\\AppData\\Local", "/home/luna")]
    [Arguments("Linux", "C:\\Users\\luna\\AppData\\Local", "/home/luna")]
    public async Task Resolve_WhenPlatformIsKnown_ReturnsEveryOwnedRoot(
        string platformName,
        string localApplicationData,
        string userProfile
    )
    {
        var fileSystem = new MockFileSystem();
        var platform = Enum.Parse<LinkCachePlatform>(platformName);
        var projectDirectory =
            platform is LinkCachePlatform.Windows ? @"C:\work\lunapack" : "/work/lunapack";
        var temporaryRoot =
            platform is LinkCachePlatform.Windows ? @"C:\Temp" : "/tmp/lunapack-tests";
        var gitLinkCacheRoot = LinkSourceCacheRoot.Resolve(
            fileSystem,
            platform,
            localApplicationData,
            userProfile,
            null
        );

        var locations = CacheLocationCatalog.Resolve(
            fileSystem,
            projectDirectory,
            gitLinkCacheRoot,
            temporaryRoot
        );

        await Assert.That(locations.Count).IsEqualTo(6);
        await Assert
            .That(GetRoot(locations, CacheLocationKind.GitLinkContent))
            .IsEqualTo(gitLinkCacheRoot);
        await Assert
            .That(GetRoot(locations, CacheLocationKind.ProjectGitMetadata))
            .IsEqualTo(GitSourceCache.GetCacheDirectory(fileSystem, projectDirectory));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.GitDiscovery))
            .IsEqualTo(
                fileSystem.Path.Combine(temporaryRoot, "lunapack", "git-sources", "temporary")
            );
        await Assert
            .That(GetRoot(locations, CacheLocationKind.Operations))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "lunapack", "operations"));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.Links))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "lunapack", "links"));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.Oci))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "lunapack", "oci"));
    }

    [Test]
    public async Task Resolve_WhenRootsAreMissing_DoesNotCreateThem()
    {
        var fileSystem = new MockFileSystem();
        var temporaryRoot = fileSystem.Path.Combine(
            fileSystem.Path.GetTempPath(),
            "cache-root-test"
        );
        var projectDirectory = @"C:\work\lunapack";

        var locations = CacheLocationCatalog.Resolve(
            fileSystem,
            projectDirectory,
            @"C:\cache\sources",
            temporaryRoot
        );

        await Assert
            .That(locations.All(location => !fileSystem.Directory.Exists(location.Root)))
            .IsTrue();
    }

    [Test]
    public async Task CreateWorkspacePaths_WhenRequested_StayBelowTheirKnownRoots()
    {
        var fileSystem = new MockFileSystem();

        await AssertWorkspaceParent(
            fileSystem,
            LunapackTemporaryPaths.CreateGitDiscoveryWorkspace(fileSystem),
            LunapackTemporaryPaths.GetGitDiscoveryRoot(fileSystem)
        );
        await AssertWorkspaceParent(
            fileSystem,
            LunapackTemporaryPaths.CreateOperationsWorkspace(fileSystem),
            LunapackTemporaryPaths.GetOperationsRoot(fileSystem)
        );
        await AssertWorkspaceParent(
            fileSystem,
            LunapackTemporaryPaths.CreateLinksWorkspace(fileSystem),
            LunapackTemporaryPaths.GetLinksRoot(fileSystem)
        );
        await AssertWorkspaceParent(
            fileSystem,
            LunapackTemporaryPaths.CreateOciWorkspace(fileSystem),
            LunapackTemporaryPaths.GetOciRoot(fileSystem)
        );
    }

    private static string GetRoot(IReadOnlyList<CacheLocation> locations, CacheLocationKind kind) =>
        locations.Single(location => location.Kind == kind).Root;

    private static async Task AssertWorkspaceParent(
        MockFileSystem fileSystem,
        string workspace,
        string expectedRoot
    )
    {
        await Assert.That(fileSystem.Path.GetDirectoryName(workspace)).IsEqualTo(expectedRoot);
        await Assert
            .That(Guid.TryParseExact(fileSystem.Path.GetFileName(workspace), "N", out _))
            .IsTrue();
    }
}
