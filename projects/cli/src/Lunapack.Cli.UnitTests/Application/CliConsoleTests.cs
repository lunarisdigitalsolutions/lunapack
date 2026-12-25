using Lunapack.Cli.Application;
using Lunapack.Cli.Packs;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Application;

public sealed class CliConsoleTests
{
    [Test]
    public async Task RunWithStatusAsync_WhenOutputIsPlain_DoesNotRenderProgress()
    {
        var terminal = new SpectreTestConsole();
        terminal.Profile.Capabilities.Interactive = true;
        terminal.Profile.Capabilities.Ansi = false;
        var console = new CliConsole(terminal, CliLogLevel.Info);

        var result = await console.RunWithStatusAsync("Searching", () => Task.FromResult(42));

        await Assert.That(result).IsEqualTo(42);
        await Assert.That(terminal.Output).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Prompt_WhenStringParameterRequired_UsesDisplayMetadataAndTypedInput()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Input.PushTextWithEnter("Prompted Corporation");
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);

        var value = console.Prompt(
            new PackParameterPrompt(
                "companyName",
                new PackParameterDefinition(
                    PackParameterType.String,
                    true,
                    [],
                    "Company name",
                    "Legal entity name."
                )
            )
        );

        await Assert.That(value).IsEqualTo("Prompted Corporation");
        await Assert.That(ansiConsole.Output).Contains("Company name");
        await Assert.That(ansiConsole.Output).Contains("Legal entity name.");
    }

    [Test]
    public async Task Prompt_WhenStringParameterHasDefault_AcceptsDefaultOnEnter()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Input.PushTextWithEnter(string.Empty);
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);

        var value = console.Prompt(
            new PackParameterPrompt(
                "companyName",
                new PackParameterDefinition(PackParameterType.String, true, [], Default: "Lunaris")
            )
        );

        await Assert.That(value).IsEqualTo("Lunaris");
    }

    [Test]
    [Arguments(true, "[Y/n] (Y)")]
    [Arguments(false, "[y/N] (N)")]
    public async Task Confirm_WhenEnterIsPressed_ReturnsDisplayedDefault(
        bool defaultValue,
        string expectedChoices
    )
    {
        var terminal = new SpectreTestConsole();
        terminal.Input.PushKey(ConsoleKey.Enter);
        var console = new CliConsole(terminal, CliLogLevel.Info);

        var confirmed = console.Confirm("Continue?", defaultValue);

        await Assert.That(confirmed).IsEqualTo(defaultValue);
        await Assert.That(terminal.Output).Contains($"Continue? {expectedChoices}");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Confirm_WhenKeyIsUnreadable_Declines(bool defaultValue)
    {
        var console = new CliConsole(
            new UnreadableInputConsole(new SpectreTestConsole()),
            CliLogLevel.Info
        );

        await Assert.That(console.Confirm("Continue?", defaultValue)).IsFalse();
    }

    [Test]
    [Arguments(true, "true")]
    [Arguments(false, "false")]
    public async Task Prompt_WhenBooleanAnswerIsUnreadable_KeepsParameterDefault(
        bool defaultValue,
        string expected
    )
    {
        var console = new CliConsole(
            new UnreadableInputConsole(new SpectreTestConsole()),
            CliLogLevel.Info
        );

        var value = console.Prompt(
            new PackParameterPrompt(
                "enabled",
                new PackParameterDefinition(PackParameterType.Bool, true, [], Default: defaultValue)
            )
        );

        await Assert.That(value).IsEqualTo(expected);
    }

    [Test]
    public async Task PromptValues_WhenMultiSelectEnumRequired_ReturnsSelectedValues()
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = true;
        ansiConsole.Input.PushKey(ConsoleKey.Spacebar);
        ansiConsole.Input.PushKey(ConsoleKey.DownArrow);
        ansiConsole.Input.PushKey(ConsoleKey.Spacebar);
        ansiConsole.Input.PushKey(ConsoleKey.Enter);
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);

        var values = console.PromptValues(
            new PackParameterPrompt(
                "features",
                new PackParameterDefinition(
                    PackParameterType.Enum,
                    true,
                    ["api", "docker"],
                    Multiple: true
                )
            )
        );

        await Assert.That(values).IsEquivalentTo(["api", "docker"]);
    }

    [Test]
    public async Task SemanticInfo_WhenMinimumLevelIsWarning_IsSuppressed()
    {
        var ansiConsole = new SpectreTestConsole();
        var console = new CliConsole(ansiConsole, CliLogLevel.Warning);

        console.Success("Installed");
        console.Accent("Next steps");

        await Assert.That(ansiConsole.Output).IsEmpty();
    }

    [Test]
    public async Task Write_WhenMessageContainsTerminalControls_UsesVisibleEscapes()
    {
        var ansiConsole = new SpectreTestConsole();
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        const string unsafeText =
            "before\u001b[2J\u0007\r\n\u2028\u2029\u202e\u200f\U0001F600\U000E0001after";

        console.Info(unsafeText);
        console.Warning(unsafeText);

        await Assert.That(ansiConsole.Output).DoesNotContain("\u001b");
        await Assert.That(ansiConsole.Output).DoesNotContain("\u0007");
        await Assert.That(ansiConsole.Output).DoesNotContain("\r");
        await Assert.That(ansiConsole.Output).DoesNotContain("\u2028");
        await Assert.That(ansiConsole.Output).DoesNotContain("\u202e");
        await Assert.That(ansiConsole.Output).Contains("u001b");
        await Assert.That(ansiConsole.Output).Contains("u202e");
        await Assert.That(ansiConsole.Output).Contains("\U0001F600");
        await Assert.That(ansiConsole.Output).Contains("U000e0001");
        await Assert.That(ansiConsole.Output).DoesNotContain("\U000E0001");
    }

    [Test]
    public async Task FailLines_WhenMessageContainsMultipleLines_WritesEachAsAnError()
    {
        var ansiConsole = new SpectreTestConsole();
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);

        var exitCode = console.FailLines(
            $"Original failure{Environment.NewLine}Rollback failed for 'target.txt'."
        );

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(ansiConsole.Output).Contains("error: Original failure");
        await Assert.That(ansiConsole.Output).Contains("error: Rollback failed for 'target.txt'.");
        await Assert.That(ansiConsole.Output).DoesNotContain("u000d");
        await Assert.That(ansiConsole.Output).DoesNotContain("u000a");
    }
}
