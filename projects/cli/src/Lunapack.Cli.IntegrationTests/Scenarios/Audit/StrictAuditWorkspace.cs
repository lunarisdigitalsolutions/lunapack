namespace Lunapack.Cli.IntegrationTests.Scenarios.Audit;

/// <summary>A workspace with one installed pack target and one installed link target.</summary>
internal static class StrictAuditWorkspace
{
    public static async Task<TestWorkspace> CreateAsync()
    {
        var workspace = new TestWorkspace();
        try
        {
            var catalog = Directory.CreateDirectory(Path.Combine(workspace.Path, "catalog"));
            var pack = Directory.CreateDirectory(Path.Combine(catalog.FullName, "example"));
            var templates = Directory.CreateDirectory(Path.Combine(pack.FullName, "templates"));
            File.WriteAllText(Path.Combine(templates.FullName, "pack.txt"), "pack content");
            File.WriteAllText(
                Path.Combine(pack.FullName, "pack.yml"),
                "id: example\nversion: 1.0.0\nlicense: MIT\nauthor: LunaPack Tests\nmanagedFiles:\n  - source: templates/pack.txt\n    target: pack.txt\n"
            );
            var linkSource = Directory.CreateDirectory(Path.Combine(workspace.Path, "link-source"));
            File.WriteAllText(Path.Combine(linkSource.FullName, "link.txt"), "link content");

            RequireSuccess(await CliProcess.InvokeAsync(workspace.Path, "init"), "initialize");
            RequireSuccess(
                await CliProcess.InvokeAsync(
                    workspace.Path,
                    "sources",
                    "add",
                    "local",
                    "catalog",
                    "catalog"
                ),
                "add pack source"
            );
            RequireSuccess(
                await CliProcess.InvokeAsync(
                    workspace.Path,
                    "sources",
                    "add",
                    "local",
                    "links",
                    "link-source"
                ),
                "add link source"
            );
            RequireSuccess(
                await CliProcess.InvokeAsync(workspace.Path, "install", "example"),
                "install pack"
            );
            RequireSuccess(
                await CliProcess.InvokeAsync(
                    workspace.Path,
                    "links",
                    "add",
                    "linked",
                    "--source",
                    "links",
                    "--include",
                    "link.txt",
                    "--target",
                    "linked",
                    "--install"
                ),
                "install link"
            );
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    private static void RequireSuccess(CliResult result, string operation)
    {
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Unable to {operation}: {result.StandardOutput}{result.StandardError}"
            );
        }
    }

    public static void AppendPolicy(string projectDirectory, string policyBody)
    {
        var indented = string.Join(
            "\n",
            policyBody
                .ReplaceLineEndings("\n")
                .Split('\n')
                .Select(line => line.Length == 0 ? string.Empty : $"  {line}")
        );
        File.AppendAllText(
            Path.Combine(projectDirectory, "lunapack.yml"),
            $"\npolicy:\n{indented}\n"
        );
    }
}
