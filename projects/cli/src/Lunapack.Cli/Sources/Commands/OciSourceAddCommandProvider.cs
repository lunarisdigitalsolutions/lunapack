using System.CommandLine;
using Lunapack.Cli.Application;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Commands;

internal sealed class OciSourceAddCommandProvider(
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    SourceConfigurationService configurationService,
    CliConsole console
) : ISourceAddCommandProvider
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public IReadOnlyList<Command> CreateCommands(
        string projectDirectory,
        Option<string?> workspaceOption,
        Argument<string> sourceNameArgument
    )
    {
        var registryUrlArgument = new Argument<string>("registry-url")
        {
            Description = "HTTPS registry origin or repository URL prefix.",
        };
        var pathOption = new Option<string?>("--path", "-p")
        {
            Description = "Repository path prefix under the registry.",
        };
        var usernameOption = new Option<string?>("--username")
        {
            Description = "Non-secret username for registry authentication.",
        };
        var command = new Command("oci", "Add an OCI registry pack source.")
        {
            sourceNameArgument,
            registryUrlArgument,
            pathOption,
            usernameOption,
        };
        command.SetAction(async parseResult =>
        {
            var name = parseResult.GetValue(sourceNameArgument);
            var registryUrl = parseResult.GetValue(registryUrlArgument);
            return name is null || registryUrl is null
                ? console.Fail("A source name and OCI registry URL are required.")
                : await AddAsync(
                    workspaceDirectoryResolver.Resolve(
                        projectDirectory,
                        parseResult.GetValue(workspaceOption)
                    ),
                    name,
                    registryUrl,
                    parseResult.GetValue(pathOption),
                    parseResult.GetValue(usernameOption)
                );
        });
        return [command];
    }

    private async Task<int> AddAsync(
        string projectDirectory,
        string name,
        string registryUrl,
        string? repositoryPath,
        string? username
    )
    {
        if (string.IsNullOrEmpty(name))
        {
            return console.Fail("A source name is required.");
        }

        if (
            username is not null
            && (string.IsNullOrWhiteSpace(username) || username.Any(char.IsControl))
        )
        {
            return console.Fail(
                "An OCI source username must not be empty or contain control characters."
            );
        }

        var location = SourceIdentityNormalizer.NormalizeOciLocation(registryUrl, repositoryPath);
        if (!location.IsSuccess)
        {
            return console.Fail(location.Error);
        }

        var normalized = location.Value;
        return await configurationService.AddAsync(
            projectDirectory,
            new ProjectConfiguration.OciSource
            {
                Name = name,
                Url = normalized.Url,
                Path = normalized.Path,
                Username = username?.Trim(),
            },
            "OCI source endpoint and path"
        );
    }
}
