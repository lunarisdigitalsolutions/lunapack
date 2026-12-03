using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Commands;

internal sealed class LocalSourceAddCommandProvider(
    IFileSystem fileSystem,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    SourceConfigurationService configurationService,
    CliConsole console
) : ISourceAddCommandProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

    public IReadOnlyList<Command> CreateCommands(
        string projectDirectory,
        Option<string?> workspaceOption,
        Argument<string> sourceNameArgument
    )
    {
        var sourcePathArgument = new Argument<string>("path")
        {
            Description = "Path to a local pack source.",
        };
        var command = new Command("local", "Add a local pack source.")
        {
            sourceNameArgument,
            sourcePathArgument,
        };
        command.SetAction(async parseResult =>
        {
            var sourceName = parseResult.GetValue(sourceNameArgument);
            var sourcePath = parseResult.GetValue(sourcePathArgument);
            return sourceName is null || sourcePath is null
                ? console.Fail("A source name and local source path are required.")
                : await AddAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    sourceName,
                    sourcePath
                );
        });
        return [command];
    }

    private async Task<int> AddAsync(string projectDirectory, string name, string path)
    {
        if (string.IsNullOrEmpty(name))
        {
            return console.Fail("A source name is required.");
        }

        if (fileSystem.Path.IsPathRooted(path))
        {
            return console.Fail("Local source paths must be relative to the project directory.");
        }

        var sourcePath = fileSystem.Path.GetFullPath(path, projectDirectory);
        if (!fileSystem.Directory.Exists(sourcePath))
        {
            return console.Fail($"Local source directory '{path}' does not exist.");
        }

        var normalizedPath = ProjectPath.Normalize(
            fileSystem.Path.GetRelativePath(projectDirectory, sourcePath)
        );
        return await configurationService.AddAsync(
            projectDirectory,
            new ProjectConfiguration.LocalSource { Name = name, Path = normalizedPath },
            $"Local source '{normalizedPath}'"
        );
    }
}
