using System.Text.Json;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

[Property("FileSystem", "Real")]
public sealed class PackLifecyclePreconditionProcessTests
{
    [Test]
    [Arguments("install-clean", "docs/guide.txt", "create", "already exists and is not managed")]
    [Arguments("update-files", "docs/new.txt", "create", "already exists and is not managed")]
    [Arguments("uninstall-shared", "docs/guide.txt", "delete", "has changed")]
    public async Task ChangedTargetAfterPreview_IsRevalidatedWithoutChangingProjectState(
        string scenarioName,
        string target,
        string action,
        string error
    )
    {
        using var scenario = await PackPlanScenario.CreateAsync(scenarioName);
        var directory = scenario.Workspace.Path;
        var beforePreview = WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory));

        var preview = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, "--dry-run", "--format", "json", .. scenario.Consent]
        );

        await Assert.That(preview.ExitCode).IsEqualTo(0).Because(preview.StandardError);
        using var document = JsonDocument.Parse(preview.StandardOutput);
        var plan = document.RootElement.GetProperty("result");
        await Assert.That(plan.GetProperty("outcome").GetString()).IsEqualTo("planned");
        var plannedFile = plan.GetProperty("files")
            .EnumerateArray()
            .Single(file =>
                string.Equals(
                    file.GetProperty("targetPath").GetString(),
                    target,
                    StringComparison.Ordinal
                )
            );
        await Assert.That(plannedFile.GetProperty("action").GetString()).IsEqualTo(action);
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory)))
            .IsEqualTo(beforePreview);

        var path = Path.Combine(directory, target.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "changed after preview");
        var beforeExecution = WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory));
        var config = File.ReadAllBytes(Path.Combine(directory, "lunapack.yml"));
        var lockPath = Path.Combine(directory, "lunapack-lock.yml");
        var lockBytes = File.Exists(lockPath) ? File.ReadAllBytes(lockPath) : null;

        var actual = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, .. scenario.Consent]
        );

        await Assert.That(actual.ExitCode).IsEqualTo(1);
        await Assert.That(actual.StandardOutput + actual.StandardError).Contains(error);
        await Assert.That(File.ReadAllText(path)).IsEqualTo("changed after preview");
        await Assert
            .That(File.ReadAllBytes(Path.Combine(directory, "lunapack.yml")).SequenceEqual(config))
            .IsTrue();
        await Assert.That(File.Exists(lockPath)).IsEqualTo(lockBytes is not null);
        if (lockBytes is not null)
        {
            await Assert.That(File.ReadAllBytes(lockPath).SequenceEqual(lockBytes)).IsTrue();
        }

        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory)))
            .IsEqualTo(beforeExecution);
    }
}
