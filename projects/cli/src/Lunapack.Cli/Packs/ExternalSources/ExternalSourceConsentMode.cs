namespace Lunapack.Cli.Packs.ExternalSources;

/// <summary>
/// Decides what happens when a pack graph needs an external source that the project does not
/// configure yet.
/// </summary>
internal enum ExternalSourceConsentMode
{
    /// <summary>Require approval. Every operation that changes the project uses this mode.</summary>
    Require,

    /// <summary>Report the source as a proposal without asking for approval.</summary>
    Preview,

    /// <summary>Stop before the source content is fetched, without asking for approval.</summary>
    Detect,
}
