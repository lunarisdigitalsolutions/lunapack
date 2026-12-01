using System.IO.Abstractions;
using System.Runtime.Versioning;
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
