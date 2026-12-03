using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.Authoring.Commands;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.Authoring;

internal sealed class PackAuthoringCommandHandler(
    IFileSystem fileSystem,
    PackManifestStore manifestStore,
    CliPreferenceService preferenceService,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    CliConsole console,
    GitRefResolver? gitRefResolver,
    GitTransportPolicy transportPolicy,
    PackAuthoringValidationService validationService
)
{
    private readonly PackAuthoringCommandContext _context = new(
        fileSystem,
        manifestStore,
        preferenceService,
        workspaceDirectoryResolver,
        nextStepAdvisor,
        nextStepRenderer,
        console,
        gitRefResolver,
        transportPolicy,
        validationService
    );
    private PackSourceAuthoringCommands SourceCommands => new(_context);
    private PackManagedFileAuthoringCommands ManagedFileCommands => new(_context);
    private PackHookAuthoringCommands HookCommands => new(_context);
    private PackReferenceAuthoringCommands ReferenceCommands => new(_context);
    private PackMetadataAuthoringCommands MetadataCommands => new(_context);

    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command("pack", "Author a local pack manifest.")
        {
            MetadataCommands.CreateInitCommand(projectDirectory, workspaceOption),
            CreateAddCommand(projectDirectory, workspaceOption),
            CreateSetCommand(projectDirectory, workspaceOption),
            CreateRemoveCommand(projectDirectory, workspaceOption),
            MetadataCommands.CreateDisplayCommand("list", projectDirectory, workspaceOption),
            MetadataCommands.CreateDisplayCommand("show", projectDirectory, workspaceOption),
            MetadataCommands.CreateDisplayCommand("hooks", projectDirectory, workspaceOption),
            MetadataCommands.CreateDisplayCommand("sources", projectDirectory, workspaceOption),
            MetadataCommands.CreateValidateCommand(projectDirectory, workspaceOption),
        };
        command.SetAction(parseResult =>
        {
            var workspace = _context.ResolveWorkspace(
                parseResult,
                projectDirectory,
                workspaceOption
            );
            var manifestPath = fileSystem.Path.Combine(workspace, PackManifestStore.FileName);
            _context.RenderNextSteps(
                fileSystem.File.Exists(manifestPath)
                    ? NextStepContext.PackManifestPresent
                    : NextStepContext.PackManifestMissing
            );
            return 0;
        });
        return command;
    }

    private Command CreateAddCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command("add", "Add pack content.")
        {
            HookCommands.CreateAddCommand(projectDirectory, workspaceOption),
            SourceCommands.CreateAddCommand(projectDirectory, workspaceOption),
            ReferenceCommands.CreateAddReferenceCommand(projectDirectory, workspaceOption),
            MetadataCommands.CreateAddTagCommand(projectDirectory, workspaceOption),
        };
        foreach (
            var managedFileCommand in ManagedFileCommands.CreateAddCommands(
                projectDirectory,
                workspaceOption
            )
        )
        {
            command.Subcommands.Add(managedFileCommand);
        }

        return command;
    }

    private Command CreateSetCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = MetadataCommands.CreateSetCommand(projectDirectory, workspaceOption);
        foreach (
            var setCommand in ReferenceCommands.CreateSetCommands(projectDirectory, workspaceOption)
        )
        {
            command.Add(setCommand);
        }

        return command;
    }

    private Command CreateRemoveCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = ManagedFileCommands.CreateRemoveCommand(projectDirectory, workspaceOption);
        command.Add(SourceCommands.CreateRemoveCommand(projectDirectory, workspaceOption));
        command.Add(HookCommands.CreateRemoveCommand(projectDirectory, workspaceOption));
        foreach (
            var removeCommand in ReferenceCommands.CreateRemoveCommands(
                projectDirectory,
                workspaceOption
            )
        )
        {
            command.Add(removeCommand);
        }
        command.Add(
            MetadataCommands.CreateRemoveMetadataCommand(projectDirectory, workspaceOption)
        );
        command.Add(MetadataCommands.CreateRemoveTagCommand(projectDirectory, workspaceOption));
        return command;
    }
}
