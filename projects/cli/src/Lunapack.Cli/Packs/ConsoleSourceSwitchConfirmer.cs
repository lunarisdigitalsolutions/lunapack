using Lunapack.Cli.Application;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Packs;

internal sealed class ConsoleSourceSwitchConfirmer(CliConsole console) : ISourceSwitchConfirmer
{
    public bool Confirm(LockedSourceUpdateSelector.SourceSwitch sourceSwitch) =>
        console.IsInteractive
        && console.Confirm(
            $"Update pack '{sourceSwitch.PackId}' from '{sourceSwitch.CurrentSource}' to '{sourceSwitch.SelectedSource}'? "
                + "Content will come from a different source. Trust for the old source won't authorize scripts from the new source.",
            defaultValue: false
        );
}
