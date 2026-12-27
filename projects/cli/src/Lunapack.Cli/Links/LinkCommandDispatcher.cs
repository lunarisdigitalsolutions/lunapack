using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Links;

internal sealed class LinkCommandDispatcher(
    IProjectStateStore projectStateStore,
    LinkLifecycleService linkLifecycleService,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    CliConsole console
)
{
    /// <summary>
    /// Selects the references that name a configured link. Commands use this to check the options
    /// for all references first, so none is processed when one of them is rejected.
    /// </summary>
    public async Task<IReadOnlyList<string>> FindConfiguredLinksAsync(
        string projectDirectory,
        IEnumerable<string> names
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        return loadedState.Value is { } state
            ? [.. names.Where(name => IsConfiguredLink(state, name))]
            : [];
    }

    /// <summary>
    /// Selects the references that name an installed link, which is what an uninstall removes.
    /// </summary>
    public async Task<IReadOnlyList<string>> FindInstalledLinksAsync(
        string projectDirectory,
        IEnumerable<string> names
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        return loadedState.Value is { } state
            ? [.. names.Where(state.LockFile.Links.ContainsKey)]
            : [];
    }

    public static string? FindPackOnlyOptionError(
        IReadOnlyList<string> links,
        string operation,
        bool dryRun,
        bool removeModified = false
    )
    {
        var option =
            dryRun ? "--dry-run"
            : removeModified ? "--remove-modified"
            : null;
        return option is not null && links.Count > 0
            ? $"{option} is not available for named link {operation}."
            : null;
    }

    public async Task<int?> TryInstallAsync(
        string projectDirectory,
        string name,
        bool adoptExisting,
        ManagedFileTargetRemapping targetRemapping,
        bool saveRemapping,
        CancellationToken cancellationToken = default
    )
    {
        if (!await IsConfiguredLinkAsync(projectDirectory, name))
        {
            return null;
        }

        TimeSpan? managedFileChangesDuration = null;
        var exitCode = await linkLifecycleService.InstallAsync(
            projectDirectory,
            name,
            adoptExisting,
            targetRemapping: targetRemapping,
            saveRemapping: saveRemapping,
            onManagedFileChangesApplied: duration => managedFileChangesDuration = duration,
            cancellationToken: cancellationToken
        );
        if (exitCode != 0)
        {
            return exitCode;
        }

        console.Success(
            $"Installed link {name} in {CliDuration.Format(managedFileChangesDuration ?? TimeSpan.Zero)}"
        );
        nextStepRenderer.Render(nextStepAdvisor.Recommend(NextStepContext.LinkInstalled, name));
        return 0;
    }

    public async Task<int?> TryUpdateAsync(
        string projectDirectory,
        string name,
        ManagedFileTargetRemapping targetRemapping,
        bool saveRemapping,
        CancellationToken cancellationToken = default
    )
    {
        if (!await IsConfiguredLinkAsync(projectDirectory, name))
        {
            return null;
        }

        var exitCode = await linkLifecycleService.UpdateAsync(
            projectDirectory,
            name,
            targetRemapping,
            saveRemapping,
            cancellationToken
        );
        if (exitCode == 0)
        {
            console.Success($"Updated link {name}");
        }

        return exitCode;
    }

    public async Task<int?> TryUninstallAsync(string projectDirectory, string name)
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state || !state.LockFile.Links.ContainsKey(name))
        {
            return null;
        }

        var exitCode = await linkLifecycleService.UninstallAsync(projectDirectory, name);
        if (exitCode == 0)
        {
            console.Success($"Uninstalled link {name}");
        }

        return exitCode;
    }

    private async Task<bool> IsConfiguredLinkAsync(string projectDirectory, string name)
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        return loadedState.Value is { } state && IsConfiguredLink(state, name);
    }

    private static bool IsConfiguredLink(ProjectState state, string name) =>
        state.Configuration.Links.ContainsKey(name)
        && !state.LockFile.Packs.Exists(pack =>
            string.Equals(pack.Id, name, StringComparison.Ordinal)
        );
}
