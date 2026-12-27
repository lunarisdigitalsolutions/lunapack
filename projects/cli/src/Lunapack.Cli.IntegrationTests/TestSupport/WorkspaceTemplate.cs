using System.Collections.Concurrent;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>
/// Builds a fixture directory once for each test session and gives every test its own copy.
/// </summary>
/// <remarks>
/// A copy never contains a CLI profile. Profile directories have private permissions that a copy
/// loses, so the first command in the copy creates a new profile.
/// </remarks>
internal sealed class WorkspaceTemplate(string name, Func<string, Task> buildAsync)
{
    private static readonly ConcurrentQueue<TestWorkspace> _directories = new();

    private readonly Lazy<Task<string>> _path = new(() => BuildAsync(name, buildAsync));

    /// <summary>Creates a workspace that contains only a copy of the template.</summary>
    public async Task<TestWorkspace> CreateWorkspaceAsync()
    {
        var workspace = new TestWorkspace();
        try
        {
            await CopyToAsync(workspace.Path);
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Adds a copy of the template to a directory, which must not contain any of its files.
    /// </summary>
    public async Task CopyToAsync(string directory) => CopyDirectory(await _path.Value, directory);

    [After(TestSession)]
    public static void DeleteTemplates()
    {
        while (_directories.TryDequeue(out var directory))
        {
            directory.Dispose();
        }
    }

    private static async Task<string> BuildAsync(string name, Func<string, Task> buildAsync)
    {
        var workspace = new TestWorkspace();
        _directories.Enqueue(workspace);
        try
        {
            await buildAsync(workspace.Path);
            RequireRelocatable(workspace.Path);
            return workspace.Path;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"The shared fixture '{name}' could not be built, so every test that uses it fails. Cause: {exception.Message}",
                exception
            );
        }
    }

    /// <summary>
    /// Rejects state that names the template directory, because it would be wrong in a copy.
    /// </summary>
    private static void RequireRelocatable(string templatePath)
    {
        var directoryName = Path.GetFileName(templatePath);
        foreach (var file in EnumerateEntries(new DirectoryInfo(templatePath)).OfType<FileInfo>())
        {
            if (File.ReadAllText(file.FullName).Contains(directoryName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"'{Path.GetRelativePath(templatePath, file.FullName)}' contains the path of the template."
                );
            }
        }
    }

    private static void CopyDirectory(string templatePath, string destinationPath)
    {
        foreach (var entry in EnumerateEntries(new DirectoryInfo(templatePath)))
        {
            var destination = Path.Combine(
                destinationPath,
                Path.GetRelativePath(templatePath, entry.FullName)
            );
            if (entry is FileInfo file)
            {
                file.CopyTo(destination);
            }
            else
            {
                Directory.CreateDirectory(destination);
            }
        }
    }

    /// <summary>Lists every directory before its contents and omits the CLI profile.</summary>
    private static IEnumerable<FileSystemInfo> EnumerateEntries(DirectoryInfo directory)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (
                string.Equals(entry.Name, CliProcess.ProfileDirectoryName, StringComparison.Ordinal)
            )
            {
                continue;
            }

            if (entry.LinkTarget is not null)
            {
                throw new InvalidOperationException(
                    $"A shared fixture cannot contain the link '{entry.Name}'."
                );
            }

            yield return entry;
            if (entry is DirectoryInfo child)
            {
                foreach (var nested in EnumerateEntries(child))
                {
                    yield return nested;
                }
            }
        }
    }
}
