using System.Diagnostics;
using System.IO.Abstractions;
using System.Security.AccessControl;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.SecurityTests.Trust;

public sealed class UserSettingsFileSecurityTests
{
    [Test]
    public async Task SaveAsync_WhenSettingsFileIsHardLink_DoesNotMutateExternalInode()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-settings-file-security",
            Guid.NewGuid().ToString("N")
        );
        var profile = Directory.CreateDirectory(Path.Combine(root, "profile")).FullName;
        var outsidePath = Path.Combine(root, "outside.yml");
        var store = new UserSettingsStore(new FileSystem(), profile);
        Directory.CreateDirectory(store.SettingsDirectory);
        UserSettingsPathSecurity.Apply(store.SettingsDirectory, directory: true);
        File.WriteAllText(outsidePath, "outside content");
        MakeOutsideFileInsecure(outsidePath);

        try
        {
            CreateHardLink(store.SettingsPath, outsidePath);
            var securityBefore = GetSecurityState(outsidePath);

            var result = await store.SaveAsync(new UserSettings());

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(File.ReadAllText(outsidePath)).IsEqualTo("outside content");
            await Assert.That(GetSecurityState(outsidePath)).IsEqualTo(securityBefore);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    [Test]
    public async Task AppendAsync_WhenHistoryFileIsHardLink_DoesNotMutateExternalInode()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-history-file-security",
            Guid.NewGuid().ToString("N")
        );
        var settingsDirectory = Directory.CreateDirectory(Path.Combine(root, ".lunapack")).FullName;
        var outsidePath = Path.Combine(root, "outside.jsonl");
        var store = new LifecycleHookHistoryStore(new FileSystem(), settingsDirectory);
        UserSettingsPathSecurity.Apply(settingsDirectory, directory: true);
        File.WriteAllText(outsidePath, "outside content");
        MakeOutsideFileInsecure(outsidePath);

        try
        {
            CreateHardLink(store.HistoryPath, outsidePath);
            var securityBefore = GetSecurityState(outsidePath);

            var result = await store.AppendAsync(CreateHistoryEntry());

            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(File.ReadAllText(outsidePath)).IsEqualTo("outside content");
            await Assert.That(GetSecurityState(outsidePath)).IsEqualTo(securityBefore);
        }
        finally
        {
            DeleteRoot(root);
        }
    }

    private static LifecycleHookHistoryEntry CreateHistoryEntry() =>
        new()
        {
            Version = LifecycleHookHistoryEntry.CurrentVersion,
            Timestamp = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero),
            Event = "preInstall",
            Executable = "tool",
            PackId = "pack",
            PackVersion = "1.0.0",
            Arguments = [],
            AuthorizationSource = "scripts-run",
            TrustScopes = [],
            DurationMilliseconds = 1,
            Outcome = "succeeded",
            ExitCode = 0,
        };

    private static void MakeOutsideFileInsecure(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var security = new FileInfo(path).GetAccessControl();
            security.SetAccessRuleProtection(isProtected: false, preserveInheritance: true);
            new FileInfo(path).SetAccessControl(security);
            return;
        }

        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead
                | UnixFileMode.UserWrite
                | UnixFileMode.GroupRead
                | UnixFileMode.OtherRead
        );
    }

    private static string GetSecurityState(string path)
    {
        return OperatingSystem.IsWindows()
            ? new FileInfo(path)
                .GetAccessControl()
                .GetSecurityDescriptorSddlForm(AccessControlSections.All)
            : File.GetUnixFileMode(path).ToString();
    }

    private static void CreateHardLink(string linkPath, string targetPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "fsutil.exe" : "ln",
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        if (OperatingSystem.IsWindows())
        {
            startInfo.ArgumentList.Add("hardlink");
            startInfo.ArgumentList.Add("create");
            startInfo.ArgumentList.Add(linkPath);
            startInfo.ArgumentList.Add(targetPath);
        }
        else
        {
            startInfo.ArgumentList.Add(targetPath);
            startInfo.ArgumentList.Add(linkPath);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                Skip.Test("Hard-link tool could not be started.");
            }

            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                Skip.Test(
                    $"Hard links are unavailable: {process.StandardError.ReadToEnd().Trim()}"
                );
            }
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or PlatformNotSupportedException
            )
        {
            Skip.Test($"Hard links are unavailable: {exception.Message}");
        }
    }

    private static void DeleteRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
