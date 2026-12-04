using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Links;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;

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
        var settingsDirectory = fileSystem.Path.Combine(userProfile, ".lunapack");
        var temporaryRoot = LunapackTemporaryPaths.GetTemporaryRoot(fileSystem, settingsDirectory);
        var gitLinkCacheRoot = LinkSourceCacheRoot.Resolve(
            fileSystem,
            platform,
            localApplicationData,
            userProfile,
            null
        );
        var gitLinkEntriesRoot = LinkSourceCacheRoot.ResolveEntriesRoot(
            fileSystem,
            gitLinkCacheRoot
        );
        var projectGitCacheRoot = fileSystem.Path.Combine(
            userProfile,
            ".lunapack",
            "cache",
            "git-sources",
            new string('a', 64)
        );
        var legacyProjectGitCacheRoot = GitSourceCache.GetLegacyCacheDirectory(
            fileSystem,
            projectDirectory
        );

        var locations = CacheLocationCatalog.Resolve(
            fileSystem,
            projectDirectory,
            gitLinkCacheRoot,
            projectGitCacheRoot,
            legacyProjectGitCacheRoot,
            settingsDirectory,
            fileSystem.Path.Combine(userProfile, ".lunapack", "cache", "git-sources")
        );

        await Assert.That(locations.Count).IsEqualTo(9);
        await Assert
            .That(GetRoot(locations, CacheLocationKind.GitLinkContent))
            .IsEqualTo(gitLinkEntriesRoot);
        await Assert
            .That(GetRoot(locations, CacheLocationKind.ProjectGitMetadata))
            .IsEqualTo(projectGitCacheRoot);
        await Assert
            .That(GetRoot(locations, CacheLocationKind.LegacyProjectGitMetadata))
            .IsEqualTo(legacyProjectGitCacheRoot);
        await Assert
            .That(
                locations
                    .Single(location => location.Kind == CacheLocationKind.LegacyProjectGitMetadata)
                    .CoordinationRoot
            )
            .IsEqualTo(fileSystem.Path.Combine(userProfile, ".lunapack", "cache", "git-sources"));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.GitDiscovery))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "git"));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.Operations))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "ops"));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.Links))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "links"));
        await Assert
            .That(GetRoot(locations, CacheLocationKind.Oci))
            .IsEqualTo(fileSystem.Path.Combine(temporaryRoot, "oci"));
        await AssertTemporaryLocationsArePrivate(locations, temporaryRoot, settingsDirectory);
    }

    [Test]
    public async Task Resolve_WhenRootsAreMissing_DoesNotCreateThem()
    {
        var fileSystem = new MockFileSystem();
        var projectDirectory = @"C:\work\lunapack";

        var locations = CacheLocationCatalog.Resolve(
            fileSystem,
            projectDirectory,
            @"C:\cache\sources",
            @"C:\profile\.lunapack\cache\git-sources\aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            GitSourceCache.GetLegacyCacheDirectory(fileSystem, projectDirectory),
            @"C:\profile\.lunapack",
            @"C:\profile\.lunapack\cache\git-sources"
        );

        await Assert
            .That(locations.All(location => !fileSystem.Directory.Exists(location.Root)))
            .IsTrue();
    }

    [Test]
    public async Task Resolve_WithGitCache_UsesUserNamespaceAndLegacyProjectRoot()
    {
        var fileSystem = new MockFileSystem();
        var projectDirectory = @"C:\work\lunapack";
        fileSystem.Directory.CreateDirectory(projectDirectory);
        var settings = new UserSettingsStore(fileSystem, @"C:\profile");
        var gitCache = new GitSourceCache(fileSystem, settings);

        var locations = CacheLocationCatalog.Resolve(fileSystem, projectDirectory, gitCache);

        var current = GetRoot(locations, CacheLocationKind.ProjectGitMetadata);
        await Assert
            .That(current.StartsWith(settings.SettingsDirectory, StringComparison.Ordinal))
            .IsTrue();
        await Assert
            .That(GetRoot(locations, CacheLocationKind.LegacyProjectGitMetadata))
            .IsEqualTo(GitSourceCache.GetLegacyCacheDirectory(fileSystem, projectDirectory));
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

    private static async Task AssertTemporaryLocationsArePrivate(
        IReadOnlyList<CacheLocation> locations,
        string coordinationRoot,
        string securityRoot
    )
    {
        var temporaryKinds = new[]
        {
            CacheLocationKind.GitDiscovery,
            CacheLocationKind.Operations,
            CacheLocationKind.Links,
            CacheLocationKind.Oci,
        };
        foreach (
            var location in locations.Where(location => temporaryKinds.Contains(location.Kind))
        )
        {
            await Assert.That(location.CoordinationRoot).IsEqualTo(coordinationRoot);
            await Assert.That(location.CoordinationSecurityRoot).IsEqualTo(securityRoot);
            await Assert.That(location.RejectRootAliases).IsTrue();
        }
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
