using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Sources.Commands;

internal sealed class SourceCommandHandler(
    IFileSystem fileSystem,
    IProjectStateStore projectStateStore,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    CliConsole console,
    IReadOnlyList<ISourceAddCommandProvider>? sourceAddCommandProviders = null,
    CliCompletionProvider? completionProvider = null,
    UserSettingsStore? userSettingsStore = null
)
{
    private readonly ConfiguredSourceIgnoreService _sourceIgnoreService = new(
        fileSystem,
        userSettingsStore
    );

    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        return new Command("sources", "Manage pack sources.")
        {
            CreateAddCommand(projectDirectory, workspaceOption),
            CreateListCommand(projectDirectory, workspaceOption),
            CreateRemoveCommand(projectDirectory, workspaceOption),
            CreateRenameCommand(projectDirectory, workspaceOption),
            CreateSourceStateCommand(projectDirectory, workspaceOption, ignored: true),
            CreateSourceStateCommand(projectDirectory, workspaceOption, ignored: false),
        };
    }

    private Command CreateAddCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var sourceNameArgument = new Argument<string>("name")
        {
            Description = "Unique name for the pack source.",
        };
        var command = new Command("add", "Add a pack source.");
        var providerRegistry = new ProjectSourceRegistry<ISourceAddCommandProvider>(
            sourceAddCommandProviders ?? []
        );
        var providers = providerRegistry.GetRequired(ProjectSourceKindMap.SupportedKinds);
        foreach (var provider in providers)
        {
            foreach (
                var child in provider.CreateCommands(
                    projectDirectory,
                    workspaceOption,
                    sourceNameArgument
                )
            )
            {
                command.Subcommands.Add(child);
            }
        }

        return command;
    }

    private Command CreateListCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var listSourcesCommand = new Command("list", "List configured pack sources.");
        listSourcesCommand.SetAction(async parseResult =>
            await ListAsync(
                workspaceDirectoryResolver.Resolve(
                    projectDirectory,
                    parseResult.GetValue(workspaceOption)
                )
            )
        );

        return listSourcesCommand;
    }

    private Command CreateSourceStateCommand(
        string projectDirectory,
        Option<string?> workspaceOption,
        bool ignored
    )
    {
        var nameArgument = new Argument<string>("name")
        {
            Description = $"Name of the configured source to {(ignored ? "ignore" : "unignore")}.",
        };
        if (completionProvider is not null)
        {
            nameArgument.CompletionSources.Add(completionProvider.GetConfiguredSourceNames);
        }

        var verb = ignored ? "ignore" : "unignore";
        var command = new Command(verb, $"{(ignored ? "Ignore" : "Unignore")} a source locally.")
        {
            nameArgument,
        };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(nameArgument);
            if (name is null)
            {
                return console.Fail("A source name is required.");
            }

            var resolvedProjectDirectory = workspaceDirectoryResolver.Resolve(
                projectDirectory,
                parseResult.GetValue(workspaceOption)
            );
            return await SetIgnoredAsync(resolvedProjectDirectory, name, ignored);
        });

        return command;
    }

    private Command CreateRemoveCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var removeSourceNameArgument = new Argument<string>("name")
        {
            Description = "Name of the configured source to remove.",
            HelpName = "name",
        };
        if (completionProvider is not null)
        {
            removeSourceNameArgument.CompletionSources.Add(
                completionProvider.GetConfiguredSourceNames
            );
        }
        var removeSourceCommand = new Command("rm", "Remove a configured pack source.")
        {
            removeSourceNameArgument,
        };
        removeSourceCommand.Aliases.Add("remove");
        removeSourceCommand.SetAction(async parseResult =>
        {
            var sourceName = parseResult.GetValue(removeSourceNameArgument);
            return sourceName is null
                ? console.Fail("A source name is required.")
                : await RemoveAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    sourceName
                );
        });

        return removeSourceCommand;
    }

    private Command CreateRenameCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var currentSourceNameArgument = new Argument<string>("current-id")
        {
            Description = "Name of the configured source to rename.",
            HelpName = "current-id",
        };
        if (completionProvider is not null)
        {
            currentSourceNameArgument.CompletionSources.Add(
                completionProvider.GetConfiguredSourceNames
            );
        }
        var newSourceNameArgument = new Argument<string>("new-id")
        {
            Description = "New unique name for the configured source.",
        };
        var renameSourceCommand = new Command("rename", "Rename a configured pack source.")
        {
            currentSourceNameArgument,
            newSourceNameArgument,
        };
        renameSourceCommand.SetAction(async parseResult =>
        {
            var currentName = parseResult.GetValue(currentSourceNameArgument);
            var newName = parseResult.GetValue(newSourceNameArgument);
            return currentName is null || newName is null
                ? console.Fail("A current and new source name are required.")
                : await RenameAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    currentName,
                    newName
                );
        });

        return renameSourceCommand;
    }

    public async Task<int> ListAsync(string projectDirectory)
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return console.Fail(loadedState.Error);
        }

        if (state.Configuration.Sources.Count > 0)
        {
            var ignoreContext = await _sourceIgnoreService.LoadAsync(projectDirectory);
            if (ignoreContext.Value is not { } context)
            {
                return console.Fail(
                    ignoreContext.Error ?? "Unable to load local source ignore settings."
                );
            }

            var ignoredSourceNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in state.Configuration.Sources)
            {
                var ignored = _sourceIgnoreService.IsIgnored(context, source);
                if (!ignored.IsSuccess)
                {
                    return console.Fail(
                        ignored.Error ?? $"Unable to determine ignore state for '{source.Name}'."
                    );
                }

                if (ignored.Value)
                {
                    ignoredSourceNames.Add(source.Name);
                }
            }

            console.Render(
                SourceOutputFormatter.CreateListTable(
                    state.Configuration.Sources,
                    ignoredSourceNames
                )
            );
        }

        return 0;
    }

    public async Task<int> SetIgnoredAsync(string projectDirectory, string name, bool ignored)
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return console.Fail(loadedState.Error);
        }

        var source = state.Configuration.Sources.Find(configured =>
            string.Equals(configured.Name, name, StringComparison.Ordinal)
        );
        if (source is null)
        {
            return console.Fail($"Source '{name}' is not configured.");
        }

        var updateResult = await _sourceIgnoreService.SetIgnoredAsync(
            projectDirectory,
            source,
            ignored
        );
        if (!updateResult.IsSuccess)
        {
            return console.Fail(updateResult.Error);
        }

        if (!updateResult.Value)
        {
            console.Info(
                ignored
                    ? $"Source '{name}' is already ignored locally"
                    : $"Source '{name}' is not ignored locally"
            );
            return 0;
        }

        console.Success(
            ignored ? $"Source '{name}' ignored locally" : $"Source '{name}' restored locally"
        );
        return 0;
    }

    public async Task<int> RemoveAsync(string projectDirectory, string name)
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return console.Fail(loadedState.Error);
        }

        if (!SourceNameExists(state.Configuration, name))
        {
            return console.Fail($"Source '{name}' is not configured.");
        }

        var consumers = FindLockConsumers(state.LockFile, name);
        if (consumers.Count > 0)
        {
            return console.Fail(
                $"Source '{name}' is still used by {string.Join(", ", consumers)}. Uninstall or move these packs before removing the source."
            );
        }

        state.Configuration.Sources.RemoveAll(source =>
            string.Equals(source.Name, name, StringComparison.Ordinal)
        );

        state.Configuration.Trust.Sources.RemoveAll(source =>
            string.Equals(source, name, StringComparison.Ordinal)
        );
        state.Configuration.Trust.Packs.RemoveAll(pack =>
            string.Equals(pack.Source, name, StringComparison.Ordinal)
        );
        var savedState = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
            projectDirectory,
            state
        );
        if (!savedState.IsSuccess)
        {
            return console.Fail(savedState.Error);
        }

        console.Success($"Source '{name}' removed");
        if (state.Configuration.Sources.Count == 0)
        {
            console.Info(string.Empty);
            console.Info("No sources remain.");
            nextStepRenderer.Render(nextStepAdvisor.Recommend(NextStepContext.NoSourcesRemain));
        }
        else
        {
            nextStepRenderer.Render(
                nextStepAdvisor.Recommend(NextStepContext.SourcesRemain),
                "Suggested commands:"
            );
        }

        return 0;
    }

    public async Task<int> RenameAsync(string projectDirectory, string currentName, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            return console.Fail("A new source name is required.");
        }

        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return console.Fail(loadedState.Error);
        }

        var source = state.Configuration.Sources.Find(configured =>
            string.Equals(configured.Name, currentName, StringComparison.Ordinal)
        );
        if (source is null)
        {
            return console.Fail($"Source '{currentName}' is not configured.");
        }

        if (SourceNameExists(state.Configuration, newName))
        {
            return console.Fail($"Source name '{newName}' is already configured.");
        }

        source.Name = newName;
        RenameTrustReferences(state.Configuration, currentName, newName);
        RenameLockReferences(state.LockFile, currentName, newName);

        var savedState = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
            projectDirectory,
            state
        );
        if (!savedState.IsSuccess)
        {
            return console.Fail(savedState.Error);
        }

        console.Info($"Source '{currentName}' renamed to '{newName}'");
        nextStepRenderer.Render(
            nextStepAdvisor.Recommend(NextStepContext.SourcesRemain),
            "Suggested commands:"
        );
        return 0;
    }

    private static void RenameTrustReferences(
        ProjectConfiguration configuration,
        string currentName,
        string newName
    )
    {
        for (var index = 0; index < configuration.Trust.Sources.Count; index++)
        {
            var matchesCurrentName = string.Equals(
                configuration.Trust.Sources[index],
                currentName,
                StringComparison.Ordinal
            );
            if (matchesCurrentName)
            {
                configuration.Trust.Sources[index] = newName;
            }
        }

        for (var index = 0; index < configuration.Trust.Packs.Count; index++)
        {
            var trustedPack = configuration.Trust.Packs[index];
            if (string.Equals(trustedPack.Source, currentName, StringComparison.Ordinal))
            {
                configuration.Trust.Packs[index] = trustedPack with { Source = newName };
            }
        }
    }

    private static void RenameLockReferences(
        ProjectLockFile lockFile,
        string currentName,
        string newName
    )
    {
        foreach (var resolvedPack in lockFile.Packs)
        {
            if (string.Equals(resolvedPack.SourceName, currentName, StringComparison.Ordinal))
            {
                resolvedPack.SourceName = newName;
            }

            foreach (var (alias, externalSource) in resolvedPack.ExternalSources)
            {
                if (string.Equals(externalSource.SourceName, currentName, StringComparison.Ordinal))
                {
                    resolvedPack.ExternalSources[alias] = externalSource with
                    {
                        SourceName = newName,
                    };
                }
            }

            foreach (var managedFile in resolvedPack.ManagedFiles)
            {
                if (string.Equals(managedFile.SourceName, currentName, StringComparison.Ordinal))
                {
                    managedFile.SourceName = newName;
                }
            }
        }
    }

    private static List<string> FindLockConsumers(ProjectLockFile lockFile, string name)
    {
        var consumers = new List<string>();
        foreach (var resolvedPack in lockFile.Packs)
        {
            if (string.Equals(resolvedPack.SourceName, name, StringComparison.Ordinal))
            {
                consumers.Add($"pack '{resolvedPack.Id}'");
                continue;
            }

            var usesSourceForExternalContent = resolvedPack.ExternalSources.Values.Any(
                externalSource =>
                    string.Equals(externalSource.SourceName, name, StringComparison.Ordinal)
            );
            if (usesSourceForExternalContent)
            {
                consumers.Add($"pack '{resolvedPack.Id}' external content");
            }
        }

        return consumers;
    }

    private static bool SourceNameExists(ProjectConfiguration configuration, string name) =>
        configuration.Sources.Exists(source =>
            string.Equals(source.Name, name, StringComparison.Ordinal)
        );
}
