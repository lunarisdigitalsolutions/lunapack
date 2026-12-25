using System.Text.Json;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Packs;

[Property("FileSystem", "Real")]
public sealed class PackPlanJsonProcessTests
{
    private static readonly JsonSerializerOptions _indented = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
        NewLine = "\n",
    };

    [Test]
    [Arguments("install-clean")]
    [Arguments("install-remapped")]
    [Arguments("install-unmanaged-target")]
    [Arguments("install-policy-denied")]
    [Arguments("install-parameter-missing")]
    [Arguments("install-hook-blocked")]
    [Arguments("install-hook-confirmation")]
    [Arguments("install-hook-runtime-condition")]
    [Arguments("update-no-changes")]
    [Arguments("update-files")]
    [Arguments("update-local-edit-preserved")]
    [Arguments("update-local-edit-overwritten")]
    [Arguments("uninstall-clean")]
    [Arguments("uninstall-modified")]
    [Arguments("uninstall-shared")]
    [Arguments("uninstall-source-unavailable")]
    public Task Plan_WhenFormatIsJson_MatchesDocumentTextPreviewAndRealCommand(string name) =>
        AssertPlanAsync(name);

    [Test]
    [NotInParallel(nameof(GitProcess))]
    [Arguments("install-external-source")]
    public Task Plan_WhenPackAddsSource_MatchesDocumentTextPreviewAndRealCommand(string name) =>
        AssertPlanAsync(name);

    [Test]
    [NotInParallel(nameof(GitProcess))]
    public async Task Update_WhenNewSourceIsNotApproved_IsRejectedInBothFormats()
    {
        using var scenario = await PackPlanScenario.CreateAsync("update-source-not-approved");
        var directory = scenario.Workspace.Path;

        var json = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, "--dry-run", "--format", "json"]
        );
        var text = await CliProcess.InvokeAsync(directory, [.. scenario.Command, "--dry-run"]);

        using var document = JsonDocument.Parse(json.StandardOutput);
        await Assert
            .That(document.RootElement.GetProperty("findings")[0].GetProperty("code").GetString())
            .IsEqualTo("plan.source.approval-required");
        await Assert.That(json.ExitCode).IsEqualTo(1);
        await Assert.That(text.ExitCode).IsEqualTo(1);
        await AssertContainsNoSensitiveValueAsync(json.StandardOutput, scenario);
    }

    private static async Task AssertPlanAsync(string name)
    {
        using var scenario = await PackPlanScenario.CreateAsync(name);
        var directory = scenario.Workspace.Path;
        var before = WorkspaceSnapshot.ReadProject(directory);

        var json = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, "--dry-run", "--format", "json"]
        );
        var text = await CliProcess.InvokeAsync(directory, [.. scenario.Command, "--dry-run"]);

        using var document = JsonDocument.Parse(json.StandardOutput);
        await Assert
            .That(JsonSerializer.Serialize(document.RootElement, _indented) + "\n")
            .IsEqualTo(ReadExpectedDocument(name));
        await Assert.That(json.ExitCode).IsEqualTo(text.ExitCode).Because(json.StandardError);
        await AssertContainsNoSensitiveValueAsync(json.StandardOutput, scenario);
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory)))
            .IsEqualTo(WorkspaceSnapshot.Format(before));

        await AssertMatchesRealCommandAsync(scenario, document.RootElement, before);
    }

    private static async Task AssertMatchesRealCommandAsync(
        PackPlanScenario scenario,
        JsonElement envelope,
        SortedDictionary<string, string> before
    )
    {
        var directory = scenario.Workspace.Path;
        var actual = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, .. scenario.Consent]
        );

        var after = WorkspaceSnapshot.ReadProject(directory);
        var plan = envelope.GetProperty("result");
        if (plan.GetProperty("outcome").GetString() is "rejected")
        {
            await Assert.That(actual.ExitCode).IsEqualTo(1);
            await Assert
                .That(WorkspaceSnapshot.Format(after))
                .IsEqualTo(WorkspaceSnapshot.Format(before));
            return;
        }

        await Assert
            .That(actual.ExitCode)
            .IsEqualTo(0)
            .Because(actual.StandardOutput + actual.StandardError);
        await Assert
            .That(string.Join('\n', FindActualChanges(before, after)))
            .IsEqualTo(string.Join('\n', FindPlannedChanges(plan)));
        await AssertPackVersionsAsync(directory, plan);
        await Assert
            .That(after.ContainsKey(PackPlanScenario.HookMarker))
            .IsEqualTo(scenario.RunsScripts);
    }

    private static IEnumerable<string> FindActualChanges(
        SortedDictionary<string, string> before,
        SortedDictionary<string, string> after
    ) =>
        before
            .Keys.Union(after.Keys, StringComparer.Ordinal)
            .Where(path =>
                path is not ("lunapack.yml" or "lunapack-lock.yml" or PackPlanScenario.HookMarker)
                && (before.GetValueOrDefault(path) ?? after.GetValueOrDefault(path))
                    is not "directory"
                && !string.Equals(
                    before.GetValueOrDefault(path),
                    after.GetValueOrDefault(path),
                    StringComparison.Ordinal
                )
            )
            .Order(StringComparer.Ordinal)
            .Select(path =>
                !before.ContainsKey(path) ? $"created {path}"
                : !after.ContainsKey(path) ? $"deleted {path}"
                : $"changed {path}"
            );

    private static IEnumerable<string> FindPlannedChanges(JsonElement plan) =>
        plan.GetProperty("files")
            .EnumerateArray()
            .Select(file =>
            {
                var path = file.GetProperty("targetPath").GetString();
                return file.GetProperty("action").GetString() switch
                {
                    "create" => $"created {path}",
                    "overwrite" => $"changed {path}",
                    "delete" => $"deleted {path}",
                    // These actions do not change a file in the scenarios.
                    "keep" or "merge-lines" or "preserve" or "retain" => null,
                    var action => throw new InvalidOperationException(
                        $"No scenario expects the action '{action}'."
                    ),
                };
            })
            .OfType<string>();

    private static async Task AssertPackVersionsAsync(string directory, JsonElement plan)
    {
        var installed = File.ReadAllText(Path.Combine(directory, "lunapack-lock.yml"))
            .Split("\n- ")
            .Skip(1)
            .Select(entry => entry.Split('\n'))
            .ToDictionary(
                lines => FindValue(lines, "  id: "),
                lines => FindValue(lines, "  version: "),
                StringComparer.Ordinal
            );
        foreach (var pack in plan.GetProperty("packs").EnumerateArray())
        {
            var id = pack.GetProperty("id").GetString() ?? string.Empty;
            await Assert
                .That(installed.GetValueOrDefault(id))
                .IsEqualTo(pack.GetProperty("toVersion").GetString());
        }
    }

    private static string FindValue(string[] lines, string prefix) =>
        lines
            .First(line => line.StartsWith(prefix, StringComparison.Ordinal))[prefix.Length..]
            .TrimEnd('\r');

    private static async Task AssertContainsNoSensitiveValueAsync(
        string output,
        PackPlanScenario scenario
    )
    {
        foreach (
            var value in new[]
            {
                PackPlanScenario.HookSentinel,
                PackPlanScenario.ParameterSentinel,
                PackPlanScenario.ContentSentinel,
                Path.GetFileName(scenario.Workspace.Path),
                Path.GetFileName(scenario.RepositoryPath),
                "sha256",
            }
        )
        {
            await Assert.That(output).DoesNotContain(value);
        }
    }

    private static string ReadExpectedDocument(string name) =>
        File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "PackPlans", $"{name}.json")
            )
            .ReplaceLineEndings("\n");
}
