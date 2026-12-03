using System.IO.Abstractions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.SecurityTests.Sources.Git;

public sealed class GitSourceSecurityTests
{
    [Test]
    [Arguments("file:///outside/repository")]
    [Arguments("ftp://example.test/repository.git")]
    [Arguments("--upload-pack=executable")]
    [Arguments("https://example.test")]
    [Arguments("https://exa mple.test/repository.git")]
    public async Task NormalizeRepository_WhenLocationIsUnsafeOrIncomplete_ReturnsFailure(
        string repository
    )
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(repository);

        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task NormalizeRepository_WhenUrlEmbedsCredentials_DoesNotExposeCredential()
    {
        const string credential = "placeholder-secret";
        var result = SourceIdentityNormalizer.NormalizeRepository(
            $"https://user:{credential}@example.test/repository.git"
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).DoesNotContain(credential);
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public async Task MigrateLegacy_WhenEntryIsUnreadable_PreservesEntryAndReportsFailure()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("Unix file modes are required for this test.");
        }

        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-git-cache-security",
            Guid.NewGuid().ToString("N")
        );
        var project = Path.Combine(root, "project");
        var profile = Path.Combine(root, "profile");
        Directory.CreateDirectory(project);
        var fileSystem = new FileSystem();
        var cache = new GitSourceCache(fileSystem, new UserSettingsStore(fileSystem, profile));
        var source = new ProjectConfiguration.GitSource
        {
            Name = "source",
            Url = "https://example.test/repository.git",
        };
        var entry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = new string('a', 40),
        };
        await Assert.That(cache.Save(project, entry).IsSuccess).IsTrue();
        var userPath = cache.GetCachePath(project, source);
        var legacyPath = cache.GetLegacyCachePath(project, source);
        Directory.CreateDirectory(GitSourceCache.GetLegacyCacheDirectory(fileSystem, project));
        File.Move(userPath, legacyPath);
        File.SetUnixFileMode(legacyPath, UnixFileMode.None);

        try
        {
            var migrated = cache.MigrateLegacy(project, source);

            await Assert.That(migrated.IsSuccess).IsFalse();
            await Assert.That(File.Exists(legacyPath)).IsTrue();
        }
        finally
        {
            File.SetUnixFileMode(legacyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task OpenSession_WhenCacheHierarchyInheritsAcl_HardensEveryDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var scenario = CreateInheritingCacheScenario();
        try
        {
            await AssertInheritingCurrentUserAcl(scenario.CacheDirectories, scenario.UserSid);

            var opened = GitSourceCacheSession.Open(
                scenario.FileSystem,
                scenario.Cache,
                scenario.Project,
                scenario.Source
            );
            await Assert.That(opened.IsSuccess).IsTrue().Because(opened.Error ?? string.Empty);
            using (
                var session =
                    opened.Value
                    ?? throw new InvalidOperationException("The cache session was not created.")
            )
            {
                await AssertPrivateAcl(scenario.CacheDirectories, scenario.UserSid);
                var saved = scenario.Cache.Save(
                    scenario.Project,
                    new GitSourceCacheEntry
                    {
                        Source = GitSourceCacheIdentity.Create(scenario.Source),
                        ResolvedCommit = new string('a', 40),
                    }
                );
                await Assert.That(saved.IsSuccess).IsTrue();
                await Assert.That(File.Exists(scenario.CachePath)).IsTrue();
            }

            await AssertPrivateFileAcl([scenario.CachePath, scenario.BucketPath], scenario.UserSid);
        }
        finally
        {
            Directory.Delete(scenario.Root, recursive: true);
        }
    }

    [SupportedOSPlatform("windows")]
    private static WindowsGitCacheScenario CreateInheritingCacheScenario()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-git-cache-security",
            Guid.NewGuid().ToString("N")
        );
        var project = Path.Combine(root, "project");
        var settingsDirectory = Path.Combine(root, "profile", ".lunapack");
        Directory.CreateDirectory(project);
        Directory.CreateDirectory(root);
        UserSettingsPathSecurity.Apply(root, directory: true);
        using var windowsIdentity = WindowsIdentity.GetCurrent();
        var userSid =
            windowsIdentity.User
            ?? throw new InvalidOperationException("The current Windows user has no SID.");
        var fileSystem = new FileSystem();
        var cache = new GitSourceCache(fileSystem, settingsDirectory);
        var source = new ProjectConfiguration.GitSource
        {
            Name = "source",
            Url = "https://example.test/repository.git",
        };
        var projectCache = cache.GetCacheDirectory(project);
        var collectionDirectory = cache.GetCacheCollectionDirectory();
        var coordinationDirectory = Path.Combine(
            collectionDirectory,
            CacheEntryLease.CoordinationDirectoryName
        );
        Directory.CreateDirectory(projectCache);
        Directory.CreateDirectory(coordinationDirectory);
        var cachePath = cache.GetCachePath(project, source);
        var bucketPath = CacheEntryLease.GetBucketPath(
            fileSystem,
            new(
                CacheLocationKind.ProjectGitMetadata,
                projectCache,
                collectionDirectory,
                settingsDirectory
            ),
            cachePath
        );
        return new(
            root,
            project,
            fileSystem,
            cache,
            source,
            [
                settingsDirectory,
                Path.Combine(settingsDirectory, "cache"),
                collectionDirectory,
                projectCache,
                coordinationDirectory,
            ],
            cachePath,
            bucketPath,
            userSid
        );
    }

    [SupportedOSPlatform("windows")]
    private static async Task AssertInheritingCurrentUserAcl(
        IEnumerable<string> paths,
        SecurityIdentifier userSid
    )
    {
        foreach (var path in paths)
        {
            var security = new DirectoryInfo(path).GetAccessControl();
            var rules = security
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: true,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            await Assert.That(security.AreAccessRulesProtected).IsFalse();
            await Assert.That(rules).IsNotEmpty();
            await Assert.That(rules.All(rule => rule.IdentityReference.Equals(userSid))).IsTrue();
            await Assert
                .That(rules.Any(rule => rule.AccessControlType == AccessControlType.Allow))
                .IsTrue();
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task AssertPrivateAcl(
        IEnumerable<string> paths,
        SecurityIdentifier userSid
    )
    {
        foreach (var path in paths)
        {
            var security = new DirectoryInfo(path).GetAccessControl();
            var rules = security
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: true,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            await Assert.That(security.AreAccessRulesProtected).IsTrue();
            await Assert.That(security.GetOwner(typeof(SecurityIdentifier))).IsEqualTo(userSid);
            await Assert.That(rules).IsNotEmpty();
            await Assert.That(rules.All(rule => rule.IdentityReference.Equals(userSid))).IsTrue();
            await Assert
                .That(rules.All(rule => rule.AccessControlType == AccessControlType.Allow))
                .IsTrue();
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task AssertPrivateFileAcl(
        IEnumerable<string> paths,
        SecurityIdentifier userSid
    )
    {
        foreach (var path in paths)
        {
            var security = new FileInfo(path).GetAccessControl();
            var rules = security
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: true,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            await Assert.That(security.AreAccessRulesProtected).IsTrue();
            await Assert.That(security.GetOwner(typeof(SecurityIdentifier))).IsEqualTo(userSid);
            await Assert.That(rules).IsNotEmpty();
            await Assert.That(rules.All(rule => rule.IdentityReference.Equals(userSid))).IsTrue();
            await Assert
                .That(rules.All(rule => rule.AccessControlType == AccessControlType.Allow))
                .IsTrue();
        }
    }

    [SupportedOSPlatform("windows")]
    private sealed record WindowsGitCacheScenario(
        string Root,
        string Project,
        FileSystem FileSystem,
        GitSourceCache Cache,
        ProjectConfiguration.GitSource Source,
        string[] CacheDirectories,
        string CachePath,
        string BucketPath,
        SecurityIdentifier UserSid
    );

    [Test]
    [Arguments("../outside")]
    [Arguments("packs/../../outside")]
    [Arguments("packs\\..\\..\\outside")]
    public async Task CreateGit_WhenRepositoryPathTraversesParent_ReturnsFailure(string path)
    {
        var result = SourceIdentityNormalizer.CreateGit(
            "https://example.test/repository.git",
            reference: null,
            path
        );

        await Assert.That(result.IsSuccess).IsFalse();
    }
}
