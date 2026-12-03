using System.IO.Abstractions;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Cache;

internal static class LunapackTemporaryPaths
{
    private const string TemporaryGeneration = "tmp-v2";

    public static string GetSecurityRoot(IFileSystem fileSystem) =>
        GetSecurityRoot(fileSystem, new UserSettingsStore(fileSystem).SettingsDirectory);

    public static string GetSecurityRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.GetFullPath(settingsDirectory);

    public static string GetTemporaryRoot(IFileSystem fileSystem) =>
        GetTemporaryRoot(fileSystem, GetSecurityRoot(fileSystem));

    public static string GetTemporaryRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(settingsDirectory, "cache", TemporaryGeneration);

    public static string GetGitDiscoveryRoot(IFileSystem fileSystem) =>
        GetGitDiscoveryRoot(fileSystem, GetSecurityRoot(fileSystem));

    public static string GetGitDiscoveryRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "git");

    public static string GetOperationsRoot(IFileSystem fileSystem) =>
        GetOperationsRoot(fileSystem, GetSecurityRoot(fileSystem));

    public static string GetOperationsRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "ops");

    public static string GetLinksRoot(IFileSystem fileSystem) =>
        GetLinksRoot(fileSystem, GetSecurityRoot(fileSystem));

    public static string GetLinksRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "links");

    public static string GetOciRoot(IFileSystem fileSystem) =>
        GetOciRoot(fileSystem, GetSecurityRoot(fileSystem));

    public static string GetOciRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "oci");

    public static string CreateGitDiscoveryWorkspace(IFileSystem fileSystem) =>
        CreateWorkspace(fileSystem, GetGitDiscoveryRoot(fileSystem));

    public static string CreateOperationsWorkspace(IFileSystem fileSystem) =>
        CreateWorkspace(fileSystem, GetOperationsRoot(fileSystem));

    public static string CreateLinksWorkspace(IFileSystem fileSystem) =>
        CreateWorkspace(fileSystem, GetLinksRoot(fileSystem));

    public static string CreateOciWorkspace(IFileSystem fileSystem) =>
        CreateWorkspace(fileSystem, GetOciRoot(fileSystem));

    private static string CreateWorkspace(IFileSystem fileSystem, string root) =>
        fileSystem.Path.Combine(
            root,
            Guid.NewGuid().ToString("N", System.Globalization.CultureInfo.InvariantCulture)
        );
}
