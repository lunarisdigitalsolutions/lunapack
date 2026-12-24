using Lunapack.Cli.Packs.ManagedFiles;

namespace Lunapack.Cli.Packs.Planning;

internal sealed record PackInstallationPlan(IReadOnlyList<PlannedManagedFile> ManagedFiles)
{
    public IReadOnlySet<string> IgnoredDeclaredTargets { get; init; } =
        new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets the project-relative targets that existed without a LunaPack owner and that a
    /// strategy left unchanged. They are not managed files and get no lock entry.
    /// </summary>
    public IReadOnlyList<string> SkippedExistingTargets { get; init; } = [];

    public IReadOnlyList<ManagedFileRemapping> Remappings { get; init; } = [];

    public IReadOnlyList<ManagedFileTemplateDiagnostic> Diagnostics { get; init; } = [];

    public long RenderedOutputBytes { get; init; }
}
