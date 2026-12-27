using Lunapack.Cli.Application;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Packs;

internal sealed class ConsoleSourceSwitchConfirmer(CliConsole console) : ISourceSwitchConfirmer
{
    public bool Confirm(LockedSourceUpdateSelector.SourceSwitch sourceSwitch) =>
        console.IsInteractive
        && console.Confirm(
            $"Update pack '{sourceSwitch.PackId}' from '{sourceSwitch.CurrentSource}' to '{sourceSwitch.SelectedSource}'? "
                + "Content will come from a different source. Trust does not transfer between distinct trust identities; the selected source may already be trusted.",
            defaultValue: false
        );
}
