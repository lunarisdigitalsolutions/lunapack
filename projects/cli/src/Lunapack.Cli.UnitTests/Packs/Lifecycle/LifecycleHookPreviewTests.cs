using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Packs.Lifecycle;

public sealed class LifecycleHookPreviewTests
{
    [Test]
    [Arguments("prompt", false, false, nameof(LifecycleHookDisposition.ConfirmationRequired))]
    [Arguments("prompt", false, true, nameof(LifecycleHookDisposition.Allowed))]
    [Arguments("run", false, false, nameof(LifecycleHookDisposition.Allowed))]
    [Arguments("skip", false, true, nameof(LifecycleHookDisposition.Skipped))]
    [Arguments("run", true, false, nameof(LifecycleHookDisposition.Blocked))]
    [Arguments("skip", true, false, nameof(LifecycleHookDisposition.Blocked))]
    public async Task GetDisposition_WhenHookIsScript_FollowsDenialModeAndTrust(
        string scriptMode,
        bool isDenied,
        bool isTrusted,
        string expected
    )
    {
        var hook = CreateHook(LifecycleHook.PreInstall, "script");
        var lifecycle = new LifecycleDryRunPlan(
            ScriptExecutionMode.Parse(scriptMode).RequireValue(),
            [hook],
            [],
            [],
            isDenied ? [ScriptDenialOrigin.Project] : [],
            new Dictionary<LifecycleHookInvocation, IReadOnlyList<TrustScope>>
            {
                [hook] = isTrusted ? [TrustScope.Project] : [],
            }
        );

        await Assert
            .That(LifecycleHookPreview.GetDisposition(lifecycle, hook).ToString())
            .IsEqualTo(expected);
    }

    [Test]
    public async Task GetDisposition_WhenHookIsInstruction_IgnoresScriptDenial()
    {
        var hook = CreateHook(LifecycleHook.PostUpdate, "instruction");
        var lifecycle = new LifecycleDryRunPlan(
            ScriptExecutionMode.Skip,
            [],
            [hook],
            [],
            [ScriptDenialOrigin.Project]
        );

        await Assert
            .That(LifecycleHookPreview.GetDisposition(lifecycle, hook))
            .IsEqualTo(LifecycleHookDisposition.Shown);
    }

    [Test]
    public async Task Create_WhenPlanHasHooks_ListsExecutionOrderThenSuppressedEvents()
    {
        var first = CreateHook(LifecycleHook.PreInstall, "script", "zeta");
        var second = CreateHook(LifecycleHook.PostInstall, "instruction", "alpha") with
        {
            Position = 2,
        };
        var suppressed = new PackLifecyclePlan.Entry(
            PackLifecyclePlan.ChangeKind.Install,
            CreatePack("alpha"),
            null,
            false,
            new HashSet<string>(["preInstall", "postUpdate"], StringComparer.Ordinal)
        );

        var hooks = LifecycleHookPreview.Create(
            new LifecycleDryRunPlan(ScriptExecutionMode.Run, [first], [second], [suppressed])
        );

        await Assert
            .That(hooks)
            .IsEquivalentTo(
                [
                    new LifecycleHookPreview(
                        "zeta",
                        "1.0.0",
                        "preInstall",
                        1,
                        "script",
                        LifecycleHookDisposition.Allowed,
                        null
                    ),
                    new LifecycleHookPreview(
                        "alpha",
                        "1.0.0",
                        "postInstall",
                        2,
                        "instruction",
                        LifecycleHookDisposition.Shown,
                        null
                    ),
                    new LifecycleHookPreview(
                        "alpha",
                        "1.0.0",
                        "postUpdate",
                        null,
                        null,
                        LifecycleHookDisposition.Suppressed,
                        null
                    ),
                    new LifecycleHookPreview(
                        "alpha",
                        "1.0.0",
                        "preInstall",
                        null,
                        null,
                        LifecycleHookDisposition.Suppressed,
                        null
                    ),
                ],
                TUnit.Assertions.Enums.CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments("scriptsSkipped()", "skip", nameof(LifecycleHookConditionState.Met))]
    [Arguments("scriptsSkipped()", "run", nameof(LifecycleHookConditionState.NotMet))]
    [Arguments(
        "previousScriptState() == \"failed\"",
        "run",
        nameof(LifecycleHookConditionState.RuntimeDependent)
    )]
    public async Task GetConditionState_WhenConditionUsesScriptState_ReportsWhatIsKnown(
        string condition,
        string scriptMode,
        string expected
    )
    {
        var hook = CreateHook(LifecycleHook.PreInstall, "instruction") with
        {
            RuntimeCondition = ManagedFileConditionParser
                .ParseLifecycle(
                    condition,
                    new Dictionary<string, PackParameterDefinition>(StringComparer.Ordinal)
                )
                .RequireValue(),
        };
        var lifecycle = new LifecycleDryRunPlan(
            ScriptExecutionMode.Parse(scriptMode).RequireValue(),
            [hook],
            [],
            []
        );

        await Assert
            .That(LifecycleHookPreview.GetConditionState(lifecycle, hook).ToString())
            .IsEqualTo(expected);
    }

    private static LifecycleHookInvocation CreateHook(
        LifecycleHook hook,
        string type,
        string packId = "example"
    ) => new(CreatePack(packId), hook, new PackManifest.PackHook { Type = type }, null);

    private static DiscoveredPack CreatePack(string id) =>
        new(
            "source",
            $"source/{id}",
            new PackManifest { Id = id, Version = "1.0.0" },
            "local",
            ConfiguredSourceIdentity.CreateLocal("source")
        );
}
