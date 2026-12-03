using System.IO.Abstractions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.SecurityTests.Cache;

public sealed class CachePathGuardSecurityTests
{
    [Test]
    public async Task ValidateEntry_WhenPathCrossesDirectoryLink_RejectsAlias()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var cacheRoot = Path.Combine(temporaryRoot, "cache");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var alias = Path.Combine(cacheRoot, "0123456789abcdef0123456789abcdef");
        Directory.CreateDirectory(cacheRoot);
        Directory.CreateDirectory(outsideRoot);
        File.WriteAllText(Path.Combine(outsideRoot, "secret.txt"), "secret");

        try
        {
            try
            {
                Directory.CreateSymbolicLink(alias, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var result = CachePathGuard.ValidateEntry(new FileSystem(), cacheRoot, alias);

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error).Contains("link or reparse point");
            await Assert
                .That(File.ReadAllText(Path.Combine(outsideRoot, "secret.txt")))
                .IsEqualTo("secret");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task ValidateLegacyRoot_WhenProjectLunaStateIsLinked_RejectsAlias()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var projectRoot = Path.Combine(temporaryRoot, "project");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var legacyLunaRoot = Path.Combine(projectRoot, ".lunapack");
        Directory.CreateDirectory(projectRoot);
        Directory.CreateDirectory(outsideRoot);

        try
        {
            try
            {
                Directory.CreateSymbolicLink(legacyLunaRoot, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var result = CachePathGuard.ValidateRoot(
                new FileSystem(),
                Path.Combine(legacyLunaRoot, "git-sources"),
                rejectRootAliases: true
            );

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error).Contains("link or reparse point");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task ResolveRoot_WhenRootHasAlias_UsesOnePhysicalLeaseIdentity()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var physicalParent = Path.Combine(temporaryRoot, "physical");
        var physicalRoot = Path.Combine(physicalParent, "cache");
        var parentAlias = Path.Combine(temporaryRoot, "parent-alias");
        var aliasRoot = Path.Combine(temporaryRoot, "cache-alias");
        var entryName = "0123456789abcdef0123456789abcdef";
        Directory.CreateDirectory(Path.Combine(physicalRoot, entryName));

        try
        {
            try
            {
                Directory.CreateSymbolicLink(parentAlias, physicalParent);
                Directory.CreateSymbolicLink(
                    aliasRoot,
                    Path.Combine(parentAlias, Path.GetFileName(physicalRoot))
                );
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var fileSystem = new FileSystem();
            var physicalLocation = new CacheLocation(CacheLocationKind.Operations, physicalRoot);
            var aliasLocation = new CacheLocation(CacheLocationKind.Operations, aliasRoot);
            using var lease = CacheEntryLease.Acquire(
                fileSystem,
                aliasLocation,
                Path.Combine(aliasRoot, entryName)
            );
            using var physicalAttempt = CacheEntryLease.TryAcquire(
                fileSystem,
                physicalLocation,
                Path.Combine(physicalRoot, entryName),
                createIfMissing: true
            );

            await Assert.That(physicalAttempt.Status).IsEqualTo(CacheEntryLeaseStatus.Active);
            await Assert
                .That(CacheEntryLease.GetCoordinationDirectory(fileSystem, aliasLocation))
                .IsEqualTo(CacheEntryLease.GetCoordinationDirectory(fileSystem, physicalLocation));
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task Inspect_WhenRecognizedEntryIsLinked_DoesNotMeasureOutsideContent()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var cacheRoot = Path.Combine(temporaryRoot, "cache");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var alias = Path.Combine(cacheRoot, "0123456789abcdef0123456789abcdef");
        Directory.CreateDirectory(cacheRoot);
        Directory.CreateDirectory(outsideRoot);
        File.WriteAllText(Path.Combine(outsideRoot, "secret.txt"), "secret");

        try
        {
            try
            {
                Directory.CreateSymbolicLink(alias, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var inventory = new CacheInventoryService(new FileSystem()).InspectLocations([
                new(CacheLocationKind.Operations, cacheRoot),
            ]);
            var location = inventory.Locations.Single();

            await Assert.That(location.Entries).IsEmpty();
            await Assert.That(location.Errors.Count).IsEqualTo(1);
            await Assert.That(location.Errors.Single()).Contains("link or reparse point");
            await Assert
                .That(File.ReadAllText(Path.Combine(outsideRoot, "secret.txt")))
                .IsEqualTo("secret");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    public async Task Remove_WhenEntryBecomesLinkedAfterPreview_RejectsTarget()
    {
        var temporaryRoot = CreateTemporaryRoot();
        var cacheRoot = Path.Combine(temporaryRoot, "cache");
        var outsideRoot = Path.Combine(temporaryRoot, "outside");
        var entryPath = Path.Combine(cacheRoot, "0123456789abcdef0123456789abcdef");
        Directory.CreateDirectory(entryPath);
        Directory.CreateDirectory(outsideRoot);
        File.WriteAllText(Path.Combine(outsideRoot, "secret.txt"), "secret");
        var location = new CacheLocation(CacheLocationKind.Operations, cacheRoot);
        var entry = new CacheEntry(
            location,
            entryPath,
            SizeBytes: 0,
            LastWriteTimeUtc: DateTimeOffset.UtcNow,
            Age: TimeSpan.Zero,
            IsActive: false
        );

        try
        {
            Directory.Delete(entryPath);
            try
            {
                Directory.CreateSymbolicLink(entryPath, outsideRoot);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Skip.Test($"Directory symbolic links are unavailable: {exception.Message}");
            }

            var fileSystem = new FileSystem();
            var service = new CacheCleanupService(
                fileSystem,
                new CacheInventoryService(fileSystem),
                new CacheEntryRemover(fileSystem, new OperationSnapshotSecurity())
            );

            var result = service.Remove(new([entry], 0));

            await Assert.That(result.RemovedEntries).IsEmpty();
            await Assert.That(result.Failures.Count).IsEqualTo(1);
            await Assert.That(result.Failures.Single().Error).Contains("link or reparse point");
            await Assert
                .That(File.ReadAllText(Path.Combine(outsideRoot, "secret.txt")))
                .IsEqualTo("secret");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Acquire_WhenCoordinationDirectoryInheritsCurrentUserAcl_HardensAcl()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateInheritingLeaseScenario(temporaryRoot);
            var inheritedSecurity = new DirectoryInfo(
                scenario.InheritedDirectory
            ).GetAccessControl();
            var inheritedRules = inheritedSecurity
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: true,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            await Assert.That(inheritedSecurity.AreAccessRulesProtected).IsFalse();
            await Assert.That(inheritedRules).IsNotEmpty();
            await Assert
                .That(inheritedRules.All(rule => rule.IdentityReference.Equals(scenario.UserSid)))
                .IsTrue();

            using (
                var attempt = CacheEntryLease.TryAcquire(
                    new FileSystem(),
                    scenario.Location,
                    scenario.EntryPath,
                    createIfMissing: true
                )
            )
            {
                await Assert.That(attempt.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
            }

            var secured = new DirectoryInfo(scenario.InheritedDirectory).GetAccessControl();
            await Assert.That(secured.AreAccessRulesProtected).IsTrue();
            await Assert
                .That(
                    secured
                        .GetAccessRules(
                            includeExplicit: true,
                            includeInherited: true,
                            typeof(SecurityIdentifier)
                        )
                        .OfType<FileSystemAccessRule>()
                        .All(rule => rule.IdentityReference.Equals(scenario.UserSid))
                )
                .IsTrue();
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task ValidateExisting_WhenDirectoryInheritsForeignAcl_RejectsPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var securityRoot = Path.Combine(temporaryRoot, ".lunapack");
            Directory.CreateDirectory(securityRoot);
            UserSettingsPathSecurity.Apply(securityRoot, directory: true);
            var security = new DirectoryInfo(securityRoot).GetAccessControl();
            security.AddAccessRule(
                new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.ReadAndExecute,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow
                )
            );
            new DirectoryInfo(securityRoot).SetAccessControl(security);
            var inheritedDirectory = Directory
                .CreateDirectory(Path.Combine(securityRoot, "inherited"))
                .FullName;

            var error = UserSettingsPathSecurity.ValidateExisting(
                new FileSystem(),
                inheritedDirectory,
                directory: true
            );

            await Assert.That(error).Contains("grants access to another identity");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [SupportedOSPlatform("windows")]
    private static WindowsLeaseScenario CreateInheritingLeaseScenario(string temporaryRoot)
    {
        var securityRoot = Path.Combine(temporaryRoot, ".lunapack");
        var cacheRoot = Path.Combine(securityRoot, "cache");
        var coordinationRoot = Path.Combine(cacheRoot, "git-sources");
        var entryRoot = Path.Combine(coordinationRoot, "project");
        var inheritedDirectory = Path.Combine(
            coordinationRoot,
            CacheEntryLease.CoordinationDirectoryName
        );
        Directory.CreateDirectory(securityRoot);
        UserSettingsPathSecurity.Apply(securityRoot, directory: true);
        Directory.CreateDirectory(cacheRoot);
        UserSettingsPathSecurity.Apply(cacheRoot, directory: true);
        Directory.CreateDirectory(coordinationRoot);
        UserSettingsPathSecurity.Apply(coordinationRoot, directory: true);
        Directory.CreateDirectory(entryRoot);
        Directory.CreateDirectory(inheritedDirectory);
        using var windowsIdentity = WindowsIdentity.GetCurrent();
        var userSid =
            windowsIdentity.User
            ?? throw new InvalidOperationException("The current Windows user has no SID.");
        return new(
            new CacheLocation(
                CacheLocationKind.ProjectGitMetadata,
                entryRoot,
                coordinationRoot,
                securityRoot
            ),
            Path.Combine(entryRoot, "entry"),
            inheritedDirectory,
            userSid
        );
    }

    [SupportedOSPlatform("windows")]
    private sealed record WindowsLeaseScenario(
        CacheLocation Location,
        string EntryPath,
        string InheritedDirectory,
        SecurityIdentifier UserSid
    );

    private static string CreateTemporaryRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-cache-security-tests",
            Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteTemporaryRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
