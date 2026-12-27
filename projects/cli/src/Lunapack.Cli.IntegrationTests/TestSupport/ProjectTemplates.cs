using System.Collections.Concurrent;

namespace Lunapack.Cli.IntegrationTests;

/// <summary>Templates for the project state that most process tests start from.</summary>
internal static class ProjectTemplates
{
    private static readonly ConcurrentDictionary<
        (string Name, string Path),
        WorkspaceTemplate
    > _localSources = new();

    /// <summary>
    /// An initialized project with one local source. The directory of the source is empty.
    /// </summary>
    public static WorkspaceTemplate WithLocalSource(string name, string relativePath)
    {
        // A rooted path would point every copy at the same directory outside its workspace.
        if (Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException(
                $"The source of a shared fixture needs a relative path, not '{relativePath}'.",
                nameof(relativePath)
            );
        }

        return _localSources.GetOrAdd((name, relativePath), source => new WorkspaceTemplate(
            $"project with local source '{source.Name}' in '{source.Path}'",
            async path =>
            {
                Directory.CreateDirectory(Path.Combine(path, source.Path));
                await RunAsync(path, "init");
                await RunAsync(path, "sources", "add", "local", source.Name, source.Path);
            }
        ));
    }

    private static async Task RunAsync(string workspacePath, params string[] arguments)
    {
        var result = await CliProcess.InvokeAsync(workspacePath, arguments);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"'luna {string.Join(' ', arguments)}' returned {result.ExitCode}: {result.StandardOutput}{result.StandardError}"
            );
        }
    }
}
