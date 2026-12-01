using System.IO.Abstractions;

namespace Lunapack.Cli.Cache;

internal static class LunapackTemporaryPaths
{
    public static string GetGitDiscoveryRoot(IFileSystem fileSystem) =>
        GetGitDiscoveryRoot(fileSystem, fileSystem.Path.GetTempPath());

    public static string GetGitDiscoveryRoot(IFileSystem fileSystem, string temporaryRoot) =>
        fileSystem.Path.Combine(temporaryRoot, "lunapack", "git-sources", "temporary");

    public static string GetOperationsRoot(IFileSystem fileSystem) =>
        GetOperationsRoot(fileSystem, fileSystem.Path.GetTempPath());

    public static string GetOperationsRoot(IFileSystem fileSystem, string temporaryRoot) =>
        fileSystem.Path.Combine(temporaryRoot, "lunapack", "operations");

    public static string GetLinksRoot(IFileSystem fileSystem) =>
        GetLinksRoot(fileSystem, fileSystem.Path.GetTempPath());

    public static string GetLinksRoot(IFileSystem fileSystem, string temporaryRoot) =>
        fileSystem.Path.Combine(temporaryRoot, "lunapack", "links");

    public static string GetOciRoot(IFileSystem fileSystem) =>
        GetOciRoot(fileSystem, fileSystem.Path.GetTempPath());

    public static string GetOciRoot(IFileSystem fileSystem, string temporaryRoot) =>
        fileSystem.Path.Combine(temporaryRoot, "lunapack", "oci");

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
