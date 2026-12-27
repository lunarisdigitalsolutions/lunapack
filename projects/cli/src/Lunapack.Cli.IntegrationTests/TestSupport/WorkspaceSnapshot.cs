using System.Security.Cryptography;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// Lists every directory and the hash of every file below a directory.
/// </summary>
internal static class WorkspaceSnapshot
{
    private const string ProfileDirectoryName = ".lunapack-test-profile";

    /// <summary>Includes the user profile.</summary>
    public static SortedDictionary<string, string> ReadTree(string directory) =>
        Read(directory, _ => true);

    /// <summary>Omits the user profile, where a dry run may write caches and leases.</summary>
    public static SortedDictionary<string, string> ReadProject(string directory) =>
        Read(directory, path => !path.StartsWith(ProfileDirectoryName, StringComparison.Ordinal));

    public static string Format(SortedDictionary<string, string> snapshot) =>
        string.Join('\n', snapshot.Select(entry => $"{entry.Key} {entry.Value}"));

    private static SortedDictionary<string, string> Read(
        string directory,
        Func<string, bool> includes
    )
    {
        var snapshot = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var path in Directory.EnumerateFileSystemEntries(
                directory,
                "*",
                SearchOption.AllDirectories
            )
        )
        {
            var relativePath = Path.GetRelativePath(directory, path).Replace('\\', '/');
            if (includes(relativePath))
            {
                snapshot.Add(
                    relativePath,
                    Directory.Exists(path)
                        ? "directory"
                        : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))
                );
            }
        }

        return snapshot;
    }
}
