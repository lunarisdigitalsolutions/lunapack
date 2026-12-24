namespace Lunapack.Cli.Catalog;

/// <summary>Asks whether an installed release was renamed.</summary>
/// <param name="Id">The installed pack ID.</param>
/// <param name="Version">The installed pack version.</param>
/// <param name="IsFloating">
/// Whether the pack follows its latest release, so a newer release under the same ID wins over the rename.
/// </param>
internal sealed record PackRedirectRequest(string Id, string Version, bool IsFloating);
