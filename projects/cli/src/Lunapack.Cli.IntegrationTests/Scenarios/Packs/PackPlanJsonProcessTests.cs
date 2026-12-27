using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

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
    [Arguments("install-existing-targets")]
    [Arguments("install-state-too-large")]
    [Arguments("update-no-changes")]
    [Arguments("update-files")]
    [Arguments("update-local-edit-preserved")]
    [Arguments("update-local-edit-overwritten")]
    [Arguments("update-strategies")]
    [Arguments("update-renamed")]
    [Arguments("update-source-switch")]
    [Arguments("uninstall-clean")]
    [Arguments("uninstall-modified")]
    [Arguments("uninstall-shared")]
    [Arguments("uninstall-source-unavailable")]
    [Arguments("uninstall-strategies")]
    [Arguments("uninstall-kept-dependency")]
    public Task Plan_WhenFormatIsJson_MatchesDocumentTextPreviewAndRealCommand(string name) =>
        AssertPlanAsync(name);

    [Test]
    public async Task Update_WhenSourceSwitchHasAFileConflict_KeepsTheSwitchInTheRejectedPlan()
    {
        using var scenario = await PackPlanScenario.CreateAsync("update-source-switch");
        var directory = scenario.Workspace.Path;
        File.AppendAllText(
            Path.Combine(directory, "second", "base", "pack.yml"),
            "  - source: base.txt\n    target: occupied.txt\n"
        );
        File.WriteAllText(Path.Combine(directory, "occupied.txt"), "written by the user");
        var before = WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory));

        var json = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, "--dry-run", "--format", "json", .. scenario.Consent]
        );

        await Assert.That(json.ExitCode).IsEqualTo(1).Because(json.StandardError);
        using var document = JsonDocument.Parse(json.StandardOutput);
        var plan = document.RootElement.GetProperty("result");
        await Assert.That(plan.GetProperty("outcome").GetString()).IsEqualTo("rejected");
        var findings = document
            .RootElement.GetProperty("findings")
            .EnumerateArray()
            .Select(finding =>
                $"{finding.GetProperty("code").GetString()} ({finding.GetProperty("disposition").GetString()})"
            );
        await Assert
            .That(findings)
            .IsEquivalentTo([
                "plan.conflict.unmanaged-target (blocking)",
                "plan.source.switch-confirmation-required (report-only)",
            ]);
        var sources = plan.GetProperty("sources");
        await Assert.That(sources.GetArrayLength()).IsEqualTo(1);
        var source = sources[0];
        await Assert.That(source.GetProperty("change").GetString()).IsEqualTo("switch");
        await Assert.That(source.GetProperty("packId").GetString()).IsEqualTo("base");
        await Assert.That(source.GetProperty("name").GetString()).IsEqualTo("second");
        await Assert.That(source.GetProperty("previousName").GetString()).IsEqualTo("local");
        await Assert.That(source.GetProperty("approvalRequired").GetBoolean()).IsTrue();
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory)))
            .IsEqualTo(before);
    }

    [Test]
    [Arguments("install-hook-confirmation", "install")]
    [Arguments("update-hook-confirmation", "update")]
    public async Task Plan_WhenResultingStateIsTooLarge_KeepsComputedHookDispositions(
        string name,
        string command
    )
    {
        using var scenario = await PackPlanScenario.CreateAsync(name);
        var directory = scenario.Workspace.Path;
        var lockFile = new FileInfo(Path.Combine(directory, "lunapack-lock.yml"));
        var lockSize = lockFile.Exists ? lockFile.Length : 0;
        await PackPlanScenario.RunAsync(
            directory,
            "config",
            "set",
            "resource-limits.lock-file-bytes",
            Math.Max(190, lockSize).ToString(CultureInfo.InvariantCulture)
        );
        var before = WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory));

        var json = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, "--dry-run", "--format", "json", .. scenario.Consent]
        );
        var actual = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, .. scenario.Consent]
        );

        await Assert.That(json.ExitCode).IsEqualTo(1).Because(json.StandardError);
        using var document = JsonDocument.Parse(json.StandardOutput);
        var plan = document.RootElement.GetProperty("result");
        await Assert.That(plan.GetProperty("outcome").GetString()).IsEqualTo("rejected");
        var finding = document.RootElement.GetProperty("findings").EnumerateArray().Single();
        await Assert.That(finding.GetProperty("code").GetString()).IsEqualTo("plan.state.invalid");
        var hooks = plan.GetProperty("hooks")
            .EnumerateArray()
            .Select(hook =>
                $"{hook.GetProperty("event").GetString()}: {hook.GetProperty("disposition").GetString()}"
            );
        await Assert
            .That(string.Join('\n', hooks))
            .IsEqualTo(
                $"pre-{command}: allowed\npre-{command}: shown\npost-{command}: allowed\npost-{command}: shown"
            );
        await Assert.That(actual.ExitCode).IsEqualTo(1).Because(actual.StandardError);
        await Assert
            .That(ReadErrors(actual))
            .Contains("lunapack-lock.yml serialized content exceeds its");
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory)))
            .IsEqualTo(before);
    }

    [Test]
    [NotInParallel(nameof(GitProcess))]
    [Arguments("install-external-source")]
    [Arguments("update-known-source")]
    [Arguments("update-new-source")]
    [Arguments("update-source-only")]
    [Arguments("update-source-only-state-too-large")]
    [Arguments("uninstall-unused-source")]
    public Task Plan_WhenPackHasExternalSource_MatchesDocumentTextPreviewAndRealCommand(
        string name
    ) => AssertPlanAsync(name);

    [Test]
    [NotInParallel(nameof(GitProcess))]
    [Arguments("update-new-source")]
    [Arguments("update-source-only")]
    public async Task Update_WhenNewSourceIsNotApproved_PlansTheSourceAndChangesNothing(string name)
    {
        using var scenario = await PackPlanScenario.CreateAsync(name);
        var directory = scenario.Workspace.Path;
        var before = WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory));
        string[] preview = [.. scenario.Command, "--dry-run", "--format", "json"];

        var json = await CliProcess.InvokeAsync(directory, preview);
        var accepting = await CliProcess.InvokeAsync(directory, [.. preview, .. scenario.Consent]);
        var actual = await CliProcess.InvokeAsync(directory, scenario.Command);

        await Assert.That(json.ExitCode).IsEqualTo(0).Because(json.StandardError);
        await Assert.That(accepting.StandardOutput).IsEqualTo(json.StandardOutput);
        using var document = JsonDocument.Parse(json.StandardOutput);
        var source = document.RootElement.GetProperty("result").GetProperty("sources")[0];
        await Assert.That(source.GetProperty("change").GetString()).IsEqualTo("add");
        await Assert.That(source.GetProperty("approvalRequired").GetBoolean()).IsTrue();
        await Assert.That(document.RootElement.GetProperty("findings").GetArrayLength()).IsZero();
        await Assert.That(actual.ExitCode).IsEqualTo(1).Because(actual.StandardOutput);
        await Assert.That(ReadErrors(actual)).Contains("External source approval was declined.");
        await Assert
            .That(WorkspaceSnapshot.Format(WorkspaceSnapshot.ReadProject(directory)))
            .IsEqualTo(before);
    }

    [Test]
    [NotInParallel(nameof(GitProcess))]
    public async Task UpdateAll_WhenOnlyTheSourceChangesAndStateIsTooLarge_IsRejected()
    {
        using var scenario = await PackPlanScenario.CreateAsync(
            "update-source-only-state-too-large"
        );
        var directory = scenario.Workspace.Path;

        var json = await CliProcess.InvokeAsync(
            directory,
            "update",
            "--dry-run",
            "--format",
            "json"
        );
        var actual = await CliProcess.InvokeAsync(directory, "update", "--accept-sources");

        using var document = JsonDocument.Parse(json.StandardOutput);
        var findings = document.RootElement.GetProperty("findings");
        await Assert.That(json.ExitCode).IsEqualTo(1);
        await Assert.That(findings.GetArrayLength()).IsEqualTo(1);
        await Assert
            .That(findings[0].GetProperty("code").GetString())
            .IsEqualTo("plan.state.invalid");
        await Assert.That(actual.ExitCode).IsEqualTo(1);
        await Assert.That(ReadErrors(actual)).Contains(scenario.RealError!);
    }

    [Test]
    public async Task Uninstall_WhenAnotherPackRequiresThePack_ChangesOnlyTheConfiguration()
    {
        using var scenario = await PackPlanScenario.CreateAsync("uninstall-kept-dependency");
        var directory = scenario.Workspace.Path;
        var before = WorkspaceSnapshot.ReadProject(directory);

        var preview = await PackPlanScenario.RunAsync(
            directory,
            [.. scenario.Command, "--dry-run"]
        );
        await PackPlanScenario.RunAsync(directory, scenario.Command);

        var after = WorkspaceSnapshot.ReadProject(directory);
        var plainOutput = Regex.Replace(
            preview.StandardOutput,
            "\u001b\\[[0-9;]*m",
            string.Empty,
            RegexOptions.NonBacktracking
        );
        var unwrappedOutput = string.Join(
            ' ',
            plainOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        );
        await Assert
            .That(unwrappedOutput)
            .Contains(
                "Keep base@1.0.0 (required by another pack; only its entry in lunapack.yml is removed)"
            );
        await Assert.That(after["lunapack.yml"]).IsNotEqualTo(before["lunapack.yml"]);
        after["lunapack.yml"] = before["lunapack.yml"];
        await Assert
            .That(WorkspaceSnapshot.Format(after))
            .IsEqualTo(WorkspaceSnapshot.Format(before));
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

        await AssertMatchesRealCommandAsync(scenario, document.RootElement, text, before);
    }

    /// <summary>
    /// Runs the real command. A refused command must give the reason of the preview, and an
    /// applied one must leave the files, packs, and sources that the plan describes.
    /// </summary>
    private static async Task AssertMatchesRealCommandAsync(
        PackPlanScenario scenario,
        JsonElement envelope,
        CliResult preview,
        SortedDictionary<string, string> before
    )
    {
        var directory = scenario.Workspace.Path;
        var stateBefore = ProjectStateSnapshot.Read(directory);
        var actual = await CliProcess.InvokeAsync(
            directory,
            [.. scenario.Command, .. scenario.Consent]
        );

        var after = WorkspaceSnapshot.ReadProject(directory);
        var plan = envelope.GetProperty("result");
        var isRejected = plan.GetProperty("outcome").GetString() is "rejected";
        await Assert.That(isRejected).IsEqualTo(ReadErrors(preview).Length > 0);
        if (scenario.RealError is { } realError)
        {
            await Assert.That(actual.ExitCode).IsEqualTo(1);
            await Assert.That(ReadErrors(actual)).Contains(realError);
            await Assert
                .That(WorkspaceSnapshot.Format(after))
                .IsEqualTo(WorkspaceSnapshot.Format(before));
            if (isRejected)
            {
                await Assert.That(ReadErrors(actual)).IsEqualTo(ReadErrors(preview));
            }

            return;
        }

        await Assert.That(isRejected).IsFalse().Because("A rejection needs its real error.");
        await Assert
            .That(actual.ExitCode)
            .IsEqualTo(0)
            .Because(actual.StandardOutput + actual.StandardError);
        await Assert
            .That(string.Join('\n', PackPlanComparison.FindFileDifferences(before, after, plan)))
            .IsEqualTo(string.Empty);
        await Assert
            .That(ProjectStateSnapshot.Read(directory).Format())
            .IsEqualTo(PackPlanComparison.Predict(stateBefore, plan).Format());
        await Assert
            .That(after.ContainsKey(PackPlanScenario.HookMarker))
            .IsEqualTo(scenario.RunsScripts);
    }

    /// <summary>
    /// Reads everything from the first error message on, without the line breaks that the console
    /// adds to long messages. Text commands write errors to standard output.
    /// </summary>
    private static string ReadErrors(CliResult result)
    {
        var output = $"{result.StandardOutput}\n{result.StandardError}";
        var start = output.IndexOf("error: ", StringComparison.Ordinal);
        return start < 0
            ? string.Empty
            : string.Join(
                ' ',
                output[start..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            );
    }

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
