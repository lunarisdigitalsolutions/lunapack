using System.IO.Abstractions;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Cache;

internal static class LunapackTemporaryPaths
{
    private const string TemporaryGeneration = "tmp";

    public static string GetSecurityRoot(IFileSystem fileSystem) =>
        GetSecurityRoot(fileSystem, new UserSettingsStore(fileSystem).SettingsDirectory);

    public static string GetSecurityRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.GetFullPath(settingsDirectory);

    public static string GetTemporaryRoot(IFileSystem fileSystem) =>
        GetTemporaryRoot(fileSystem, GetSecurityRoot(fileSystem));

    public static string GetTemporaryRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(settingsDirectory, "cache", TemporaryGeneration);

    public static string GetGitDiscoveryRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "git");

    public static string GetOperationsRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "ops");

    public static string GetLinksRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "links");

    public static string GetOciRoot(IFileSystem fileSystem, string settingsDirectory) =>
        fileSystem.Path.Combine(GetTemporaryRoot(fileSystem, settingsDirectory), "oci");
}
