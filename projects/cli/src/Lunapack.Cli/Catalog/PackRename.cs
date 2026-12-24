using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Catalog;

/// <summary>Records that <c>OldId@Version</c> is now published as <c>NewId@Version</c>.</summary>
internal sealed record PackRename(
    string OldId,
    string NewId,
    string Version,
    string SourceName,
    ConfiguredSourceIdentity SourceIdentity
)
{
    public string Describe() =>
        $"Pack '{OldId}@{Version}' was renamed to '{NewId}@{Version}' in source '{SourceName}'.";
}
