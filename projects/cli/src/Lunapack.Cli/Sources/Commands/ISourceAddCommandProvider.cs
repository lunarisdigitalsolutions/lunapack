using System.CommandLine;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Commands;

internal interface ISourceAddCommandProvider : IProjectSourceCapability
{
    IReadOnlyList<Command> CreateCommands(
        string projectDirectory,
        Option<string?> workspaceOption,
        Argument<string> sourceNameArgument
    );
}
