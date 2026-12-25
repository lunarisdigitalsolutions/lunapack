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
    /// Finds a configured link among the references that cannot honor a pack-only option. Commands
    /// check this for all references first, so none is processed when one of them is rejected.
    /// </summary>
    public async Task<string?> FindPackOnlyOptionErrorAsync(
        string projectDirectory,
        IEnumerable<string> names,
        string operation,
        bool dryRun,
        bool removeModified = false
    )
    {
        var option =
            dryRun ? "--dry-run"
            : removeModified ? "--remove-modified"
            : null;
        if (option is null)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (await IsConfiguredLinkAsync(projectDirectory, name))
            {
                return $"{option} is not available for named link {operation}.";
            }
        }

        return null;
    }

    public async Task<int?> TryInstallAsync(
        string projectDirectory,
        string name,
        bool adoptExisting,
        ManagedFileTargetRemapping targetRemapping,
        bool saveRemapping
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
            onManagedFileChangesApplied: duration => managedFileChangesDuration = duration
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
        bool saveRemapping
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
            saveRemapping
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
        return loadedState.Value is { } state
            && state.Configuration.Links.ContainsKey(name)
            && !state.LockFile.Packs.Exists(pack =>
                string.Equals(pack.Id, name, StringComparison.Ordinal)
            );
    }
}
