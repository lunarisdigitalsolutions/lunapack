using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Packs;

internal interface IPackUpdatePrompter
{
    bool CanPrompt => true;

    bool Confirm(AvailablePackUpdate update);
}
