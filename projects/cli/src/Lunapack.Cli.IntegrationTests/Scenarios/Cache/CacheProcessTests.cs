using System.IO.Abstractions;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Cache;

[Property("FileSystem", "Real")]
public sealed class CacheProcessTests
{
    [Test]
    public async Task Cache_WhenInfoAndPruneWithoutYesRun_ReportsButPreservesEntry()
    {
        using var workspace = new TestWorkspace();
        var projectCacheRoot = Path.Combine(workspace.Path, ".lunapack", "git-sources");
        var projectEntry = Path.Combine(
            projectCacheRoot,
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef.json"
        );
        Directory.CreateDirectory(projectCacheRoot);
        File.WriteAllText(projectEntry, "{}");
        File.SetLastWriteTimeUtc(projectEntry, DateTime.UtcNow.AddDays(-8));
        var fileSystem = new FileSystem();
        var settings = new UserSettingsStore(
            fileSystem,
            Path.Combine(workspace.Path, ".lunapack-test-profile")
        );
        var userCache = new GitSourceCache(fileSystem, settings);
        var userCacheRoot = userCache.GetCacheDirectory(workspace.Path);
        var userEntry = Path.Combine(
            userCacheRoot,
            "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789.json"
        );
        Directory.CreateDirectory(userCacheRoot);
        File.WriteAllText(userEntry, "{}");
        File.SetLastWriteTimeUtc(userEntry, DateTime.UtcNow.AddDays(-8));

        var info = await CliProcess.InvokeAsync(workspace.Path, "cache", "info");
        var refused = await CliProcess.InvokeAsync(workspace.Path, "cache", "prune", "--days", "5");

        await Assert.That(info.StandardOutput).Contains("User Git metadata cache");
        await Assert.That(info.StandardOutput).Contains("Legacy project Git metadata");
        await Assert
            .That(info.StandardOutput.Replace("\r", string.Empty).Replace("\n", string.Empty))
            .Contains(projectEntry);
        await Assert
            .That(info.StandardOutput.Replace("\r", string.Empty).Replace("\n", string.Empty))
            .Contains(userEntry);
        await Assert.That(refused.ExitCode).IsEqualTo(1);
        await Assert
            .That(refused.StandardOutput + refused.StandardError)
            .Contains("requires confirmation");
        await Assert.That(File.Exists(projectEntry)).IsTrue();
        await Assert.That(File.Exists(userEntry)).IsTrue();
    }

    [Test]
    public async Task Cache_WhenAnotherProcessHoldsLease_ReportsActiveWorkspace()
    {
        using var workspace = new TestWorkspace();
        var fileSystem = new FileSystem();
        var settingsDirectory = Path.Combine(workspace.Path, ".lunapack-test-profile", ".lunapack");
        var coordinationRoot = LunapackTemporaryPaths.GetTemporaryRoot(
            fileSystem,
            settingsDirectory
        );
        var operationsRoot = LunapackTemporaryPaths.GetOperationsRoot(
            fileSystem,
            settingsDirectory
        );
        var operation = CreateTemporaryEntry(
            fileSystem,
            settingsDirectory,
            operationsRoot,
            Guid.NewGuid().ToString("N"),
            TimeSpan.FromDays(8)
        );
        var location = new CacheLocation(
            CacheLocationKind.Operations,
            operationsRoot,
            coordinationRoot,
            settingsDirectory,
            RejectRootAliases: true
        );
        using var lease = CacheEntryLease.Acquire(fileSystem, location, operation);

        var active = await CliProcess.InvokeAsync(workspace.Path, "cache", "info");

        await Assert.That(active.StandardOutput).Contains("[active]");
        await Assert.That(Directory.Exists(operation)).IsTrue();

        lease.Dispose();
        Directory.Delete(operation, recursive: true);
    }

    private static string CreateTemporaryEntry(
        FileSystem fileSystem,
        string securityRoot,
        string operationsRoot,
        string name,
        TimeSpan age
    )
    {
        var entryPath = fileSystem.Path.Combine(operationsRoot, name);
        var error = UserSettingsPathSecurity.EnsurePrivateDirectoryTree(
            fileSystem,
            securityRoot,
            entryPath
        );
        if (error is not null)
        {
            throw new IOException(error);
        }

        var filePath = fileSystem.Path.Combine(entryPath, "content.bin");
        fileSystem.File.WriteAllText(filePath, "content");
        var timestamp = DateTime.UtcNow - age;
        fileSystem.Directory.SetLastWriteTimeUtc(entryPath, timestamp);
        fileSystem.File.SetLastWriteTimeUtc(filePath, timestamp);
        return entryPath;
    }
}
