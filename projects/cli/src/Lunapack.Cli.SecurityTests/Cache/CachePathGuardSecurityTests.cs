using System.IO.Abstractions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Links;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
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
                .That(secured.GetOwner(typeof(SecurityIdentifier)))
                .IsEqualTo(scenario.UserSid);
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
            await AssertPrivateWindowsFileAsync(
                CacheEntryLease.GetBucketPath(
                    new FileSystem(),
                    scenario.Location,
                    scenario.EntryPath
                ),
                scenario.UserSid
            );
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Acquire_WhenBucketInheritsCurrentUserAcl_PreservesAcl()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateInheritingLeaseScenario(temporaryRoot);
            var bucketPath = CreateInheritedBucket(new FileSystem(), scenario);
            var bucketSecurity = new FileInfo(bucketPath).GetAccessControl();
            await Assert.That(bucketSecurity.AreAccessRulesProtected).IsFalse();
            await Assert
                .That(
                    bucketSecurity
                        .GetAccessRules(
                            includeExplicit: true,
                            includeInherited: true,
                            typeof(SecurityIdentifier)
                        )
                        .OfType<FileSystemAccessRule>()
                        .Any(rule =>
                            rule.IdentityReference.Equals(scenario.UserSid)
                            && rule.AccessControlType == AccessControlType.Allow
                        )
                )
                .IsTrue();
            var securityBefore = bucketSecurity.GetSecurityDescriptorSddlForm(
                AccessControlSections.All
            );

            using var attempt = CacheEntryLease.TryAcquire(
                new FileSystem(),
                scenario.Location,
                scenario.EntryPath,
                createIfMissing: true
            );

            await Assert.That(attempt.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
            await Assert
                .That(
                    new FileInfo(bucketPath)
                        .GetAccessControl()
                        .GetSecurityDescriptorSddlForm(AccessControlSections.All)
                )
                .IsEqualTo(securityBefore);
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Acquire_WhenBucketHasForeignExplicitAllow_RejectsPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateInheritingLeaseScenario(temporaryRoot);
            var bucketPath = CreateInheritedBucket(new FileSystem(), scenario);
            var security = new FileInfo(bucketPath).GetAccessControl();
            security.AddAccessRule(
                new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.Read,
                    AccessControlType.Allow
                )
            );
            new FileInfo(bucketPath).SetAccessControl(security);

            using var attempt = CacheEntryLease.TryAcquire(
                new FileSystem(),
                scenario.Location,
                scenario.EntryPath,
                createIfMissing: true
            );

            await Assert.That(attempt.Status).IsEqualTo(CacheEntryLeaseStatus.Failed);
            await Assert.That(attempt.Error).Contains("grants access to another identity");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Acquire_WhenUnscopedBucketHasForeignExplicitAllow_PreservesAcl()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateInheritingLeaseScenario(temporaryRoot);
            var bucketPath = CreateInheritedBucket(new FileSystem(), scenario);
            var security = new FileInfo(bucketPath).GetAccessControl();
            security.AddAccessRule(
                new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.Read,
                    AccessControlType.Allow
                )
            );
            new FileInfo(bucketPath).SetAccessControl(security);
            var securityBefore = security.GetSecurityDescriptorSddlForm(AccessControlSections.All);
            var unscopedLocation = scenario.Location with { CoordinationSecurityRoot = null };

            using var attempt = CacheEntryLease.TryAcquire(
                new FileSystem(),
                unscopedLocation,
                scenario.EntryPath,
                createIfMissing: true
            );

            await Assert.That(attempt.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
            await Assert
                .That(
                    new FileInfo(bucketPath)
                        .GetAccessControl()
                        .GetSecurityDescriptorSddlForm(AccessControlSections.All)
                )
                .IsEqualTo(securityBefore);
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Save_WhenLegacyGitLinkBaseHasForeignAcl_UsesPrivateEntriesRoot()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateLegacyGitLinkScenario(temporaryRoot);
            var baseSecurity = new DirectoryInfo(scenario.BaseRoot).GetAccessControl();
            var legacySecurity = new FileInfo(scenario.LegacyMetadataPath).GetAccessControl();
            var baseSddl = baseSecurity.GetSecurityDescriptorSddlForm(AccessControlSections.All);
            var legacySddl = legacySecurity.GetSecurityDescriptorSddlForm(
                AccessControlSections.All
            );
            await Assert
                .That(
                    UserSettingsPathSecurity.ValidateExisting(
                        new FileSystem(),
                        scenario.BaseRoot,
                        directory: true
                    )
                )
                .IsNotNull();

            var save = scenario.Cache.SaveMetadata(scenario.Metadata);
            var location = CacheLocationCatalog.ResolveGitLink(scenario.Cache.CacheRoot);
            using var attempt = CacheEntryLease.TryAcquire(
                new FileSystem(),
                location,
                scenario.EntryPath,
                createIfMissing: true
            );
            using var identity = WindowsIdentity.GetCurrent();
            var userSid =
                identity.User
                ?? throw new InvalidOperationException("The current Windows user has no SID.");

            await Assert.That(save.IsSuccess).IsTrue();
            await Assert.That(attempt.Status).IsEqualTo(CacheEntryLeaseStatus.Acquired);
            await AssertPrivateWindowsDirectoryAsync(scenario.Cache.CacheRoot, userSid);
            await AssertPrivateWindowsDirectoryAsync(scenario.EntryPath, userSid);
            await AssertPrivateWindowsFileAsync(
                Path.Combine(scenario.EntryPath, "metadata.json"),
                userSid
            );
            await AssertPrivateWindowsFileAsync(
                CacheEntryLease.GetBucketPath(new FileSystem(), location, scenario.EntryPath),
                userSid
            );
            await Assert
                .That(
                    scenario.Cache.LoadMetadata(
                        scenario.Metadata.Source,
                        scenario.Metadata.ResolvedCommit
                    )
                )
                .IsNotNull();
            await Assert
                .That(
                    new DirectoryInfo(scenario.BaseRoot)
                        .GetAccessControl()
                        .GetSecurityDescriptorSddlForm(AccessControlSections.All)
                )
                .IsEqualTo(baseSddl);
            await Assert
                .That(
                    new FileInfo(scenario.LegacyMetadataPath)
                        .GetAccessControl()
                        .GetSecurityDescriptorSddlForm(AccessControlSections.All)
                )
                .IsEqualTo(legacySddl);
            await Assert.That(File.ReadAllText(scenario.LegacyMetadataPath)).IsEqualTo("legacy");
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
            var inheritedSecurity = new DirectoryInfo(inheritedDirectory).GetAccessControl();
            using var windowsIdentity = WindowsIdentity.GetCurrent();
            var userSid =
                windowsIdentity.User
                ?? throw new InvalidOperationException("The current Windows user has no SID.");
            inheritedSecurity.SetOwner(userSid);
            inheritedSecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
            new DirectoryInfo(inheritedDirectory).SetAccessControl(inheritedSecurity);
            var effectiveRules = inheritedSecurity
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: true,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            await Assert.That(inheritedSecurity.AreAccessRulesProtected).IsTrue();
            await Assert
                .That(effectiveRules.Any(rule => !rule.IdentityReference.Equals(userSid)))
                .IsTrue();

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

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task Acquire_WhenCoordinationDirectoryHasExplicitForeignAllow_RejectsPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateInheritingLeaseScenario(temporaryRoot);
            var security = new DirectoryInfo(scenario.InheritedDirectory).GetAccessControl();
            security.AddAccessRule(
                new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.FullControl,
                    InheritanceFlags.None,
                    PropagationFlags.None,
                    AccessControlType.Allow
                )
            );
            new DirectoryInfo(scenario.InheritedDirectory).SetAccessControl(security);

            using var attempt = CacheEntryLease.TryAcquire(
                new FileSystem(),
                scenario.Location,
                scenario.EntryPath,
                createIfMissing: true
            );

            await Assert.That(attempt.Status).IsEqualTo(CacheEntryLeaseStatus.Failed);
            await Assert.That(attempt.Error).Contains("grants access to another identity");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task HardenExisting_WhenDirectoryInheritsForeignAcl_RejectsPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        try
        {
            var scenario = CreateInheritingLeaseScenario(temporaryRoot);
            Directory.Delete(scenario.InheritedDirectory);
            var parent =
                Path.GetDirectoryName(scenario.InheritedDirectory)
                ?? throw new InvalidOperationException("The inherited directory has no parent.");
            var parentSecurity = new DirectoryInfo(parent).GetAccessControl();
            parentSecurity.AddAccessRule(
                new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                    FileSystemRights.ReadAndExecute,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow
                )
            );
            new DirectoryInfo(parent).SetAccessControl(parentSecurity);
            Directory.CreateDirectory(scenario.InheritedDirectory);
            var inheritedSecurity = new DirectoryInfo(
                scenario.InheritedDirectory
            ).GetAccessControl();
            var explicitRules = inheritedSecurity
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: false,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            var effectiveRules = inheritedSecurity
                .GetAccessRules(
                    includeExplicit: true,
                    includeInherited: true,
                    typeof(SecurityIdentifier)
                )
                .OfType<FileSystemAccessRule>()
                .ToList();
            await Assert.That(inheritedSecurity.AreAccessRulesProtected).IsFalse();
            await Assert
                .That(explicitRules.All(rule => rule.IdentityReference.Equals(scenario.UserSid)))
                .IsTrue();
            await Assert
                .That(effectiveRules.Any(rule => !rule.IdentityReference.Equals(scenario.UserSid)))
                .IsTrue();

            var error = UserSettingsPathSecurity.HardenExisting(
                new FileSystem(),
                scenario.InheritedDirectory,
                directory: true
            );

            await Assert.That(error).Contains("grants access to another identity");
        }
        finally
        {
            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task ValidateExisting_WhenProtectedAclHasNoCurrentUserAllow_RejectsPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        var scenario = CreateInheritingLeaseScenario(temporaryRoot);
        try
        {
            var security = new DirectoryInfo(scenario.InheritedDirectory).GetAccessControl();
            security.SetOwner(scenario.UserSid);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (
                var rule in security
                    .GetAccessRules(
                        includeExplicit: true,
                        includeInherited: true,
                        typeof(SecurityIdentifier)
                    )
                    .OfType<FileSystemAccessRule>()
                    .ToList()
            )
            {
                security.RemoveAccessRuleAll(rule);
            }

            new DirectoryInfo(scenario.InheritedDirectory).SetAccessControl(security);

            var error = UserSettingsPathSecurity.ValidateExisting(
                new FileSystem(),
                scenario.InheritedDirectory,
                directory: true
            );

            await Assert.That(error).Contains("must grant access to the current user");
        }
        finally
        {
            if (Directory.Exists(scenario.InheritedDirectory))
            {
                UserSettingsPathSecurity.Apply(scenario.InheritedDirectory, directory: true);
            }

            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [Test]
    [SupportedOSPlatform("windows")]
    public async Task ValidateExisting_WhenProtectedAclDeniesCurrentUser_RejectsPath()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("Windows access control lists are required for this test.");
        }

        var temporaryRoot = CreateTemporaryRoot();
        var scenario = CreateInheritingLeaseScenario(temporaryRoot);
        try
        {
            var security = new DirectoryInfo(scenario.InheritedDirectory).GetAccessControl();
            security.SetOwner(scenario.UserSid);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (
                var rule in security
                    .GetAccessRules(
                        includeExplicit: true,
                        includeInherited: true,
                        typeof(SecurityIdentifier)
                    )
                    .OfType<FileSystemAccessRule>()
                    .ToList()
            )
            {
                security.RemoveAccessRuleAll(rule);
            }

            security.AddAccessRule(
                new FileSystemAccessRule(
                    scenario.UserSid,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow
                )
            );
            security.AddAccessRule(
                new FileSystemAccessRule(
                    scenario.UserSid,
                    FileSystemRights.Write,
                    InheritanceFlags.None,
                    PropagationFlags.None,
                    AccessControlType.Deny
                )
            );
            new DirectoryInfo(scenario.InheritedDirectory).SetAccessControl(security);

            var error = UserSettingsPathSecurity.ValidateExisting(
                new FileSystem(),
                scenario.InheritedDirectory,
                directory: true
            );

            await Assert.That(error).Contains("must not deny access to the current user");
        }
        finally
        {
            if (Directory.Exists(scenario.InheritedDirectory))
            {
                UserSettingsPathSecurity.Apply(scenario.InheritedDirectory, directory: true);
            }

            DeleteTemporaryRoot(temporaryRoot);
        }
    }

    [SupportedOSPlatform("windows")]
    private static GitLinkLegacyScenario CreateLegacyGitLinkScenario(string temporaryRoot)
    {
        const string commit = "0123456789abcdef0123456789abcdef01234567";
        var baseRoot = Path.Combine(temporaryRoot, "LunaPack", "cache", "sources");
        Directory.CreateDirectory(baseRoot);
        var baseSecurity = new DirectoryInfo(baseRoot).GetAccessControl();
        baseSecurity.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        new DirectoryInfo(baseRoot).SetAccessControl(baseSecurity);

        var source = new ProjectConfiguration.GitSource
        {
            Name = "awesome-copilot",
            Ref = "main",
            Url = "https://example.test/awesome-copilot.git",
        };
        var identity = ConfiguredSourceIdentity.Create(source);
        var cache = new GitLinkCache(new FileSystem(), baseRoot);
        var entryPath = cache.GetCommitDirectory(identity, commit);
        var sourceKey =
            Path.GetFileName(Path.GetDirectoryName(entryPath))
            ?? throw new InvalidOperationException("The Git link entry has no source key.");
        var legacyMetadataPath = Path.Combine(baseRoot, sourceKey, commit, "metadata.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyMetadataPath)!);
        File.WriteAllText(legacyMetadataPath, "legacy");
        return new(
            baseRoot,
            legacyMetadataPath,
            cache,
            entryPath,
            new GitLinkCacheMetadata
            {
                ResolvedCommit = commit,
                Source = identity,
                Tree = [],
            }
        );
    }

    [SupportedOSPlatform("windows")]
    private static async Task AssertPrivateWindowsDirectoryAsync(
        string path,
        SecurityIdentifier userSid
    )
    {
        var error = UserSettingsPathSecurity.ValidateExisting(
            new FileSystem(),
            path,
            directory: true
        );
        var security = new DirectoryInfo(path).GetAccessControl();
        await Assert.That(error).IsNull();
        await Assert.That(security.AreAccessRulesProtected).IsTrue();
        await Assert.That(security.GetOwner(typeof(SecurityIdentifier))).IsEqualTo(userSid);
    }

    [SupportedOSPlatform("windows")]
    private static async Task AssertPrivateWindowsFileAsync(string path, SecurityIdentifier userSid)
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

    [SupportedOSPlatform("windows")]
    private static string CreateInheritedBucket(
        FileSystem fileSystem,
        WindowsLeaseScenario scenario
    )
    {
        var bucketPath = CacheEntryLease.GetBucketPath(
            fileSystem,
            scenario.Location,
            scenario.EntryPath
        );
        var bucketDirectory =
            fileSystem.Path.GetDirectoryName(bucketPath)
            ?? throw new InvalidOperationException("The bucket path has no parent directory.");
        Directory.CreateDirectory(bucketDirectory);
        UserSettingsPathSecurity.Apply(bucketDirectory, directory: true);
        using var stream = File.Open(
            bucketPath,
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None
        );
        return bucketPath;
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
    private sealed record GitLinkLegacyScenario(
        string BaseRoot,
        string LegacyMetadataPath,
        GitLinkCache Cache,
        string EntryPath,
        GitLinkCacheMetadata Metadata
    );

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
