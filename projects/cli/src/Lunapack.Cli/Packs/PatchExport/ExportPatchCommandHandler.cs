using System.CommandLine;
using Lunapack.Cli.Application;

namespace Lunapack.Cli.Packs.PatchExport;

internal sealed class ExportPatchCommandHandler(
    PackPatchExporter exporter,
    WorkspaceDirectoryResolver workspaceDirectoryResolver
)
{
    public Command CreateCommand(string projectDirectory, Option<string?> workspaceOption)
    {
        var command = new Command(
            "export-patch",
            "Export local edits to installed packs as a patch."
        );
        var packId = new Argument<string?>("pack-id")
        {
            Arity = ArgumentArity.ZeroOrOne,
            Description = "Installed pack ID. Omit to export edits from all installed packs.",
        };
        command.Arguments.Add(packId);
        command.SetAction(
            async (parseResult, cancellationToken) =>
                await exporter.ExportAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    parseResult.GetValue(packId),
                    parseResult.InvocationConfiguration.Output,
                    parseResult.InvocationConfiguration.Error,
                    cancellationToken
                )
        );
        return command;
    }
}
