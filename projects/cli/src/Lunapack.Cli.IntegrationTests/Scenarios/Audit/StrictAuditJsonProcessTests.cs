using System.Globalization;
using System.Text.Json;

namespace Lunapack.Cli.IntegrationTests.Scenarios.Audit;

[Property("FileSystem", "Real")]
public sealed class StrictAuditJsonProcessTests
{
    private const string BlockingPolicy = """
        version: 1
        enforcement: block
        sources:
          deny:
            - type: local
              path: catalog
            - type: local
              path: link-source
        """;
    private const string HostileReason = "Migration\u001b[31m\n{\"schemaVersion\":1}\u202e";
    private const string HostileReasonYaml =
        "\"Migration\\u001b[31m\\n{\\\"schemaVersion\\\":1}\\u202e\"";

    [Test]
    public async Task StrictAuditJson_WhenWorkspaceIsClean_ListsCurrentTargets()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();

        using var document = await AuditAsync(workspace, expectedExitCode: 0);

        var result = document.RootElement.GetProperty("result");
        await Assert
            .That(document.RootElement.GetProperty("schemaVersion").GetInt32())
            .IsEqualTo(1);
        await Assert
            .That(document.RootElement.GetProperty("command").GetString())
            .IsEqualTo("audit");
        await Assert.That(result.GetProperty("mode").GetString()).IsEqualTo("strict");
        await Assert.That(result.GetProperty("outcome").GetString()).IsEqualTo("clean");
        await Assert
            .That(result.GetProperty("policy").GetProperty("enforcement").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
        await Assert
            .That(DescribeTargets(document))
            .IsEquivalentTo([
                "pack example@1.0.0 pack.txt current",
                "link linked@ linked/link.txt current",
            ]);
        await AssertScanAsync(document, complete: true, recorded: 2, inspected: 2);
        await Assert.That(DescribeFindings(document)).IsEmpty();
        await Assert.That(result.TryGetProperty("packs", out _)).IsFalse();
    }

    [Test]
    public async Task StrictAuditJson_WhenPackTargetIsMissing_ReportsBlockingFinding()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        File.Delete(Path.Combine(workspace.Path, "pack.txt"));

        using var document = await AuditAsync(workspace, expectedExitCode: 2);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo(["audit.strict.target-missing error blocking pack.txt"]);
        var subject = document.RootElement.GetProperty("findings")[0].GetProperty("subject");
        await Assert.That(subject.GetProperty("kind").GetString()).IsEqualTo("managed-file");
        await Assert.That(subject.GetProperty("packId").GetString()).IsEqualTo("example");
        await Assert.That(subject.GetProperty("path").GetString()).IsEqualTo("pack.txt");
    }

    [Test]
    public async Task StrictAuditJson_WhenPackTargetIsModified_ReportsBlockingFinding()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        ModifyPackTarget(workspace);

        using var document = await AuditAsync(workspace, expectedExitCode: 2);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo(["audit.strict.target-modified error blocking pack.txt"]);
        await Assert
            .That(document.RootElement.GetProperty("result").GetProperty("outcome").GetString())
            .IsEqualTo("violations");
    }

    [Test]
    [Arguments(true, "audit.strict.target-missing")]
    [Arguments(false, "audit.strict.target-modified")]
    public async Task StrictAuditJson_WhenLinkTargetDrifts_ReportsBlockingFinding(
        bool delete,
        string code
    )
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        if (delete)
        {
            File.Delete(Path.Combine(workspace.Path, "linked", "link.txt"));
        }
        else
        {
            ModifyLinkTarget(workspace);
        }

        using var document = await AuditAsync(workspace, expectedExitCode: 2);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo([$"{code} error blocking linked"]);
        var finding = document.RootElement.GetProperty("findings")[0];
        await Assert.That(finding.GetProperty("origin").GetString()).IsEqualTo("link linked");
        var subject = finding.GetProperty("subject");
        await Assert.That(subject.GetProperty("kind").GetString()).IsEqualTo("link-file");
        await Assert.That(subject.GetProperty("path").GetString()).IsEqualTo("linked/link.txt");
        await Assert.That(subject.TryGetProperty("packId", out _)).IsFalse();
    }

    [Test]
    public async Task StrictAuditJson_WhenPackAndLinkShareTarget_ReportsDistinctSubjects()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        // Installation refuses a shared target, but a lock file can still record one.
        var lockPath = Path.Combine(workspace.Path, "lunapack-lock.yml");
        var lockFile = await File.ReadAllTextAsync(lockPath);
        await File.WriteAllTextAsync(
            lockPath,
            lockFile.Replace("linked/link.txt", "pack.txt", StringComparison.Ordinal)
        );
        ModifyPackTarget(workspace);

        using var document = await AuditAsync(workspace, expectedExitCode: 2);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo([
                "audit.strict.target-modified error blocking pack.txt",
                "audit.strict.target-modified error blocking linked",
            ]);
    }

    [Test]
    public async Task StrictAuditJson_WhenWorkspaceHasNoTargets_ReportsCompleteScan()
    {
        using var workspace = new TestWorkspace();
        var initialized = await CliProcess.InvokeAsync(workspace.Path, "init");
        await Assert.That(initialized.ExitCode).IsEqualTo(0);

        using var document = await AuditAsync(workspace, expectedExitCode: 0);

        await AssertScanAsync(document, complete: true, recorded: 0, inspected: 0);
        await Assert.That(DescribeFindings(document)).IsEmpty();
    }

    [Test]
    public async Task StrictAuditJson_WhenWorkspaceOptionIsUsed_AuditsSelectedWorkspace()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        using var otherDirectory = new TestWorkspace();
        ModifyPackTarget(workspace);

        using var document = await AuditAsync(
            otherDirectory,
            expectedExitCode: 2,
            "--workspace",
            workspace.Path
        );

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo(["audit.strict.target-modified error blocking pack.txt"]);
        await AssertScanAsync(document, complete: true, recorded: 2, inspected: 2);
    }

    [Test]
    public async Task StrictAuditJson_WhenWorkspaceIsUninitialized_WritesFailureEnvelope()
    {
        using var workspace = new TestWorkspace();

        await AssertFailureAsync(workspace, "No LunaPack workspace found.", "--strict");
    }

    [Test]
    public async Task StrictAuditJson_WhenPolicyBlocks_ReportsBlockingFindings()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        StrictAuditWorkspace.AppendPolicy(workspace.Path, BlockingPolicy);

        using var document = await AuditAsync(workspace, expectedExitCode: 2);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo([
                "audit.policy.source-denied error blocking local:catalog",
                "audit.policy.source-denied error blocking local:link-source",
            ]);
        await AssertCountsAsync(document, blocking: 2, reportOnly: 0, waived: 0);
        await Assert.That(GetEnforcement(document)).IsEqualTo("block");
    }

    [Test]
    public async Task StrictAuditJson_WhenPolicyReportsOnly_KeepsCleanOutcome()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        StrictAuditWorkspace.AppendPolicy(
            workspace.Path,
            """
            version: 1
            sources:
              deny:
                - type: local
                  path: catalog
            """
        );

        using var document = await AuditAsync(workspace, expectedExitCode: 0);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo(["audit.policy.source-denied warning report-only local:catalog"]);
        await AssertCountsAsync(document, blocking: 0, reportOnly: 1, waived: 0);
        await Assert.That(GetEnforcement(document)).IsEqualTo("report");
    }

    [Test]
    public async Task StrictAuditJson_WhenBlockingFindingIsWaived_ExposesWaiver()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        AppendWaivedPolicy(workspace, "2099-01-01");

        using var document = await AuditAsync(workspace, expectedExitCode: 0);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo(["audit.policy.source-denied info waived local:catalog"]);
        var waiver = document.RootElement.GetProperty("findings")[0].GetProperty("waiver");
        await Assert.That(waiver.GetProperty("reason").GetString()).IsEqualTo("Catalog migration");
        await Assert.That(waiver.GetProperty("expiresOn").GetString()).IsEqualTo("2099-01-01");
        await AssertCountsAsync(document, blocking: 0, reportOnly: 0, waived: 1);
    }

    [Test]
    public async Task StrictAuditJson_WhenWaiverIsExpired_StaysBlocking()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        AppendWaivedPolicy(workspace, "2020-01-01");

        using var document = await AuditAsync(workspace, expectedExitCode: 2);

        await Assert
            .That(DescribeFindings(document))
            .IsEquivalentTo(["audit.policy.source-denied error blocking local:catalog"]);
        await Assert
            .That(document.RootElement.GetProperty("findings")[0].TryGetProperty("waiver", out _))
            .IsFalse();
    }

    [Test]
    public async Task StrictAuditJson_WhenWaiverReasonIsHostile_KeepsOneDocument()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        AppendWaivedPolicy(workspace, "2099-01-01", HostileReasonYaml);

        using var document = await AuditAsync(workspace, expectedExitCode: 0);

        await Assert
            .That(
                document
                    .RootElement.GetProperty("findings")[0]
                    .GetProperty("waiver")
                    .GetProperty("reason")
                    .GetString()
            )
            .IsEqualTo(HostileReason);
    }

    [Test]
    public async Task StrictAuditJson_WhenHostileReasonReachesStandardError_EscapesIt()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        AppendWaivedPolicy(workspace, "2099-01-01", HostileReasonYaml);
        ReplacePackTargetWithDirectory(workspace);

        // Policy findings are diagnostics when the scan fails.
        var result = await AssertFailureAsync(
            workspace,
            "Unable to read managed target 'pack.txt'",
            "--strict"
        );

        await Assert
            .That(result.StandardError)
            .Contains("""Migration\u001b[31m\u000a{"schemaVersion":1}\u202e""");
        await Assert.That(HasUnsafeCharacter(result.StandardError)).IsFalse();
    }

    [Test]
    public async Task StrictAuditJson_WhenPolicyIsInvalid_WritesFailureEnvelope()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        StrictAuditWorkspace.AppendPolicy(workspace.Path, "version: 9");

        await AssertFailureAsync(workspace, "Invalid lunapack.yml", "--strict");
    }

    [Test]
    public async Task StrictAuditJson_WhenLockFileCannotBeRead_WritesFailureEnvelope()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        File.WriteAllText(Path.Combine(workspace.Path, "lunapack-lock.yml"), "schemaVersion: [");

        await AssertFailureAsync(workspace, "Unable to read lunapack-lock.yml", "--strict");
    }

    [Test]
    public async Task StrictAuditJson_WhenTargetCannotBeRead_KeepsPolicyDiagnostics()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        StrictAuditWorkspace.AppendPolicy(workspace.Path, BlockingPolicy);
        ReplacePackTargetWithDirectory(workspace);

        var result = await AssertFailureAsync(
            workspace,
            "Unable to read managed target 'pack.txt'",
            "--strict"
        );

        await Assert.That(result.StandardError).Contains("Project policy blocked [source-denied]");
    }

    [Test]
    public async Task StrictAuditJson_WhenFailFastStopsEarly_ReportsIncompleteScanAndAllPolicy()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        StrictAuditWorkspace.AppendPolicy(workspace.Path, BlockingPolicy);
        ModifyPackTarget(workspace);
        ModifyLinkTarget(workspace);

        using var document = await AuditAsync(workspace, expectedExitCode: 2, "--fail-fast");

        await Assert
            .That(string.Join('\n', DescribeFindings(document)))
            .IsEqualTo(
                string.Join(
                    '\n',
                    "audit.policy.source-denied error blocking local:catalog",
                    "audit.policy.source-denied error blocking local:link-source",
                    "audit.strict.target-modified error blocking pack.txt"
                )
            );
        await AssertScanAsync(document, complete: false, recorded: 2, inspected: 1);
        var result = document.RootElement.GetProperty("result");
        await Assert
            .That(result.GetProperty("integrity").GetProperty("failFast").GetBoolean())
            .IsTrue();
        await Assert
            .That(result.GetProperty("policy").GetProperty("complete").GetBoolean())
            .IsTrue();
    }

    [Test]
    public async Task StrictAuditJson_WhenFailFastStopsAtLastTarget_ReportsCompleteScan()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        ModifyLinkTarget(workspace);

        using var document = await AuditAsync(workspace, expectedExitCode: 2, "--fail-fast");

        await AssertScanAsync(document, complete: true, recorded: 2, inspected: 2);
    }

    [Test]
    public async Task AuditJson_WhenFailFastOmitsStrictMode_WritesFailureEnvelope()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();

        await AssertFailureAsync(workspace, "requires '--strict'", "--fail-fast");
    }

    [Test]
    public async Task AuditJson_WhenStrictModeIsOmitted_KeepsReportOnlyDocument()
    {
        using var workspace = await StrictAuditWorkspace.CreateAsync();
        StrictAuditWorkspace.AppendPolicy(workspace.Path, BlockingPolicy);
        File.Delete(Path.Combine(workspace.Path, "pack.txt"));
        ModifyLinkTarget(workspace);

        var result = await CliProcess.InvokeAsync(workspace.Path, "audit", "--format", "json");

        await Assert.That(result.ExitCode).IsEqualTo(0);
        await Assert.That(result.StandardError).IsEmpty();
        // Recorded from the CLI before strict JSON output existed.
        await Assert
            .That(result.StandardOutput.TrimEnd())
            .IsEqualTo(
                """{"schemaVersion":1,"command":"audit","result":{"packs":[{"id":"example","version":"1.0.0","sourcePath":"catalog","packPath":"example","dependencies":[],"managedFiles":[{"targetPath":"pack.txt","sha256":"B8001454C510311B3D64FD154FA2943DBA4A500641330CB0A8A86B3388D85B91"}]}],"links":[{"name":"linked","sourceName":"links","resolvedCommit":null,"files":[{"targetPath":"linked/link.txt","status":"modified-target"}]}],"externalSources":[],"externalFiles":[]},"findings":[{"code":"audit.link-file.modified-target","severity":"warning","subject":{"kind":"link-file","id":"linked","path":"linked/link.txt"},"message":"Link \u0027linked\u0027 target \u0027linked/link.txt\u0027 is modified."}],"summary":{"totalFindings":1,"bySeverity":{"info":0,"warning":1,"error":0}}}"""
            );
    }

    /// <summary>
    /// Runs strict audit as text and as JSON on the same workspace, which it does not change.
    /// </summary>
    private static async Task<JsonDocument> AuditAsync(
        TestWorkspace workspace,
        int expectedExitCode,
        params string[] options
    )
    {
        string[] arguments = ["audit", "--strict", .. options];
        var text = await CliProcess.InvokeAsync(workspace.Path, arguments);
        var json = await CliProcess.InvokeAsync(workspace.Path, [.. arguments, "--format", "json"]);

        await Assert.That(json.ExitCode).IsEqualTo(expectedExitCode);
        await Assert.That(text.ExitCode).IsEqualTo(json.ExitCode);
        await Assert.That(HasUnsafeCharacter(json.StandardOutput)).IsFalse();

        // Parsing fails when anything precedes or follows the document.
        var document = JsonDocument.Parse(json.StandardOutput);
        await AssertSummaryAsync(document);
        var blocking = document
            .RootElement.GetProperty("result")
            .GetProperty("counts")
            .GetProperty("blocking")
            .GetInt32();
        await Assert
            .That(json.StandardError.TrimEnd())
            .IsEqualTo(
                expectedExitCode == 0
                    ? string.Empty
                    : $"error: Strict audit found {blocking} violation{(blocking == 1 ? string.Empty : "s")}."
            );
        return document;
    }

    private static async Task<CliResult> AssertFailureAsync(
        TestWorkspace workspace,
        string error,
        string option
    )
    {
        var text = await CliProcess.InvokeAsync(workspace.Path, "audit", option);
        var json = await CliProcess.InvokeAsync(
            workspace.Path,
            "audit",
            option,
            "--format",
            "json"
        );

        await Assert.That(json.ExitCode).IsEqualTo(1);
        await Assert.That(text.ExitCode).IsEqualTo(json.ExitCode);
        await Assert.That(json.StandardError).Contains(error);
        using var document = JsonDocument.Parse(json.StandardOutput);
        await Assert
            .That(document.RootElement.GetProperty("result").ValueKind)
            .IsEqualTo(JsonValueKind.Null);
        await Assert.That(document.RootElement.GetProperty("findings").GetArrayLength()).IsZero();
        await AssertSummaryAsync(document);
        return json;
    }

    private static async Task AssertSummaryAsync(JsonDocument document)
    {
        var findings = document.RootElement.GetProperty("findings").EnumerateArray().ToArray();
        var summary = document.RootElement.GetProperty("summary");
        await Assert
            .That(summary.GetProperty("totalFindings").GetInt32())
            .IsEqualTo(findings.Length);
        foreach (var severity in summary.GetProperty("bySeverity").EnumerateObject())
        {
            await Assert
                .That(severity.Value.GetInt32())
                .IsEqualTo(
                    findings.Count(finding =>
                        string.Equals(
                            finding.GetProperty("severity").GetString(),
                            severity.Name,
                            StringComparison.Ordinal
                        )
                    )
                );
        }
    }

    private static async Task AssertScanAsync(
        JsonDocument document,
        bool complete,
        int recorded,
        int inspected
    )
    {
        var integrity = document.RootElement.GetProperty("result").GetProperty("integrity");
        await Assert.That(integrity.GetProperty("complete").GetBoolean()).IsEqualTo(complete);
        await Assert.That(integrity.GetProperty("targetsRecorded").GetInt32()).IsEqualTo(recorded);
        await Assert
            .That(integrity.GetProperty("targetsInspected").GetInt32())
            .IsEqualTo(inspected);
        await Assert.That(integrity.GetProperty("targets").GetArrayLength()).IsEqualTo(inspected);
    }

    private static async Task AssertCountsAsync(
        JsonDocument document,
        int blocking,
        int reportOnly,
        int waived
    )
    {
        var counts = document.RootElement.GetProperty("result").GetProperty("counts");
        await Assert.That(counts.GetProperty("blocking").GetInt32()).IsEqualTo(blocking);
        await Assert.That(counts.GetProperty("reportOnly").GetInt32()).IsEqualTo(reportOnly);
        await Assert.That(counts.GetProperty("waived").GetInt32()).IsEqualTo(waived);
    }

    private static string? GetEnforcement(JsonDocument document) =>
        document
            .RootElement.GetProperty("result")
            .GetProperty("policy")
            .GetProperty("enforcement")
            .GetString();

    private static string[] DescribeFindings(JsonDocument document) =>
        [
            .. document
                .RootElement.GetProperty("findings")
                .EnumerateArray()
                .Select(finding =>
                    $"{finding.GetProperty("code")} {finding.GetProperty("severity")} {finding.GetProperty("disposition")} {finding.GetProperty("subject").GetProperty("id")}"
                ),
        ];

    private static string[] DescribeTargets(JsonDocument document) =>
        [
            .. document
                .RootElement.GetProperty("result")
                .GetProperty("integrity")
                .GetProperty("targets")
                .EnumerateArray()
                .Select(target =>
                {
                    var owner = target.GetProperty("owner");
                    return $"{owner.GetProperty("kind")} {owner.GetProperty("name")}@{owner.GetProperty("version")} {target.GetProperty("targetPath")} {target.GetProperty("status")}";
                }),
        ];

    private static void ModifyPackTarget(TestWorkspace workspace) =>
        File.WriteAllText(Path.Combine(workspace.Path, "pack.txt"), "modified");

    private static void ModifyLinkTarget(TestWorkspace workspace) =>
        File.WriteAllText(Path.Combine(workspace.Path, "linked", "link.txt"), "modified");

    private static void ReplacePackTargetWithDirectory(TestWorkspace workspace)
    {
        var target = Path.Combine(workspace.Path, "pack.txt");
        File.Delete(target);
        Directory.CreateDirectory(target);
    }

    private static bool HasUnsafeCharacter(string value) =>
        value
            .ReplaceLineEndings(string.Empty)
            .Any(character =>
                char.IsControl(character)
                || char.GetUnicodeCategory(character) is UnicodeCategory.Format
            );

    private static void AppendWaivedPolicy(
        TestWorkspace workspace,
        string expiresOn,
        string reason = "Catalog migration"
    ) =>
        StrictAuditWorkspace.AppendPolicy(
            workspace.Path,
            $"""
            version: 1
            enforcement: block
            sources:
              deny:
                - type: local
                  path: catalog
            waivers:
              - rule: source-denied
                subject: local:catalog
                reason: {reason}
                expiresOn: {expiresOn}
            """
        );
}
