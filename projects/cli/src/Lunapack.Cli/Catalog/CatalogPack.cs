using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Oci;
using NuGet.Versioning;

namespace Lunapack.Cli.Catalog;

internal sealed record CatalogPack(
    string SourcePath,
    string PackDirectory,
    int SourceOrder,
    PackManifest Manifest,
    NuGetVersion Version,
    string SourceName,
    ConfiguredSourceIdentity SourceIdentity,
    GitSourceProvenance? GitSource = null,
    string? RepositoryPath = null,
    OciSourceProvenance? OciSource = null,
    long ManifestByteCount = 0
)
{
    public string? LocalManifestSha256 { get; init; }

    /// <summary>
    /// Earlier IDs confirmed by redirects in their own repositories. OCI packs need this confirmation
    /// because each ID is a separate repository that another pack must not take over.
    /// </summary>
    public IReadOnlyList<string> ConfirmedReplaces { get; init; } = [];

    public IReadOnlyList<string> EffectiveReplaces =>
        OciSource is null ? Manifest.Replaces ?? [] : ConfirmedReplaces;

    public CatalogPack(
        string sourcePath,
        string packDirectory,
        int sourceOrder,
        PackManifest manifest,
        NuGetVersion version,
        GitSourceProvenance? gitSource = null,
        string? repositoryPath = null
    )
        : this(
            sourcePath,
            packDirectory,
            sourceOrder,
            manifest,
            version,
            $"source-{sourceOrder}",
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
