using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Catalog;

internal sealed record DiscoveredPack(
    string SourcePath,
    string PackDirectory,
    PackManifest Manifest,
    string SourceName,
    ConfiguredSourceIdentity SourceIdentity,
    GitSourceProvenance? GitSource = null,
    string? RepositoryPath = null,
    OciSourceProvenance? OciSource = null
)
{
    public string? LocalManifestSha256 { get; init; }

    /// <summary>
    /// The manifest as published, when <see cref="Manifest"/> has references to renamed packs rewritten.
    /// </summary>
    public PackManifest? DeclaredManifest { get; init; }

    /// <summary>The redirect that led to this pack, when it was requested by an earlier ID.</summary>
    public PackRename? Rename { get; init; }

    public PackSourceSelection? SourceSelection { get; init; }

    public DiscoveredPack(
        string sourcePath,
        string packDirectory,
        PackManifest manifest,
        GitSourceProvenance? gitSource = null,
        string? repositoryPath = null
    )
        : this(
            sourcePath,
            packDirectory,
            manifest,
            "source",
            CreateIdentity(sourcePath, gitSource),
            gitSource,
            repositoryPath
        ) { }

    private static ConfiguredSourceIdentity CreateIdentity(
        string sourcePath,
        GitSourceProvenance? gitSource
    ) =>
        gitSource is null
            ? ConfiguredSourceIdentity.CreateLocal(sourcePath)
            : ConfiguredSourceIdentity.CreateGit(gitSource.Url, gitSource.Ref, gitSource.Path);
}
