using System.Text.RegularExpressions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using Spectre.Console;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Application;

/// <summary>
/// Security-relevant confirmations need an explicit yes.
/// </summary>
public sealed class SecurityConfirmationTests
{
    private const string SourceApproval = "Add required external sources?";
    private const string TrustGrant = "Grant this lifecycle script trust?";
    private const string SourceSwitch = "Update pack 'example' from";

    [Test]
    [Arguments(SourceApproval, ConsoleKey.Enter, false)]
    [Arguments(SourceApproval, ConsoleKey.N, false)]
    [Arguments(SourceApproval, ConsoleKey.Spacebar, false)]
    [Arguments(SourceApproval, ConsoleKey.Y, true)]
    [Arguments(TrustGrant, ConsoleKey.Enter, false)]
    [Arguments(TrustGrant, ConsoleKey.N, false)]
    [Arguments(TrustGrant, ConsoleKey.Spacebar, false)]
    [Arguments(TrustGrant, ConsoleKey.Y, true)]
    [Arguments(SourceSwitch, ConsoleKey.Enter, false)]
    [Arguments(SourceSwitch, ConsoleKey.N, false)]
    [Arguments(SourceSwitch, ConsoleKey.Spacebar, false)]
    [Arguments(SourceSwitch, ConsoleKey.Y, true)]
    public async Task Confirm_WhenKeyIsPressed_AcceptsOnlyYes(
        string prompt,
        ConsoleKey key,
        bool expected
    )
    {
        var terminal = CreateTerminal();
        terminal.Input.PushKey(key);

        var confirmed = await ConfirmAsync(prompt, terminal);

        await Assert.That(confirmed).IsEqualTo(expected);
        await Assert.That(terminal.Output).Contains(prompt);
        await Assert.That(terminal.Output).Contains("[y/N] (N)");
    }

    [Test]
    [Arguments(SourceApproval)]
    [Arguments(TrustGrant)]
    [Arguments(SourceSwitch)]
    public async Task Confirm_WhenKeyIsUnreadable_Declines(string prompt)
    {
        var terminal = CreateTerminal();

        var confirmed = await ConfirmAsync(prompt, new UnreadableInputConsole(terminal));

        await Assert.That(confirmed).IsFalse();
        await Assert.That(terminal.Output).Contains(prompt);
    }

    [Test]
    public async Task Confirm_SourceSwitch_ShowsIdentitiesAndSecurityConsequence()
    {
        var terminal = CreateTerminal();
        terminal.Profile.Width = 60;
        terminal.Input.PushKey(ConsoleKey.Enter);

        var confirmed = await ConfirmAsync(SourceSwitch, terminal);

        var output = Regex.Replace(
            terminal.Output,
            @"\x1B\[[0-?]*[ -/]*[@-~]",
            "",
            RegexOptions.NonBacktracking
        );
        output = Regex.Replace(output, @"\s+", " ", RegexOptions.NonBacktracking);
        await Assert.That(confirmed).IsFalse();
        await Assert.That(output).Contains("Update pack 'example' from");
        await Assert.That(output).Contains("Path = first");
        await Assert.That(output).Contains("Path = second");
        await Assert.That(output).Contains("Content will come from a different source.");
        await Assert
            .That(output)
            .Contains("Trust for the old source won't authorize scripts from the new source.");
    }

    private static SpectreTestConsole CreateTerminal()
    {
        var terminal = new SpectreTestConsole();
        terminal.Profile.Capabilities.Interactive = true;
        terminal.Profile.Width = 200;
        return terminal;
    }

    private static async Task<bool> ConfirmAsync(string prompt, IAnsiConsole terminal)
    {
        var console = new CliConsole(terminal, CliLogLevel.Info);
        return prompt switch
        {
            SourceApproval => await new ConsoleExternalSourceApprover(console).ApproveAsync(
                [CreateRequirement()],
                CancellationToken.None
            ),
            TrustGrant => new ConsoleTrustConfirmer(console).Confirm("DANGER: exact trust scope"),
            SourceSwitch => new ConsoleSourceSwitchConfirmer(console).Confirm(
                new LockedSourceUpdateSelector.SourceSwitch(
                    "example",
                    ConfiguredSourceIdentity.CreateLocal("first"),
                    ConfiguredSourceIdentity.CreateLocal("second")
                )
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(prompt), prompt, "Unknown prompt."),
        };
    }

    private static ExternalSourceRequirementGroup CreateRequirement() =>
        new(
            new SourceFingerprint
            {
                Type = SourceFingerprint.GitType,
                Identity = "example.test/engineering/packs",
                Ref = "refs/heads/main",
                Path = "/packs",
            },
            new ProjectConfiguration.GitSource
            {
                Name = "engineering",
                Url = "https://example.test/engineering/packs.git",
                Ref = "refs/heads/main",
                Path = "packs",
            },
            [new ExternalSourceRequirementUse("foundation", "1.0.0", "shared", "Shared files", 2)],
            "engineering",
            IsExisting: false,
            IdentifierConflict: null
        );
}
