using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources;

internal sealed record ConfiguredSourceIdentity
{
    public string? Path { get; set; }

    public string? Ref { get; set; }

    public required string Type { get; set; }

    public string? Url { get; set; }

    public static ConfiguredSourceIdentity Create(ProjectConfiguration.Source source) =>
        ProjectSourceIdentityProviders.Default.Get(source).CreateIdentity(source);

    public static ConfiguredSourceIdentity CreateLocal(string path) =>
        new() { Type = "local", Path = ProjectPath.Normalize(path) };

    public static ConfiguredSourceIdentity CreateGit(string url, string? reference, string? path) =>
        new()
        {
            Type = "git",
            Url = url.Trim().TrimEnd('/'),
            Ref = reference?.Trim(),
            Path = ProjectPath.NormalizeOptional(path)?.Trim('/'),
        };

    public static ConfiguredSourceIdentity CreateOci(string url, string? path)
    {
        var normalized = SourceIdentityNormalizer.NormalizeOciLocation(url, path);
        if (!normalized.IsSuccess)
        {
            throw new ArgumentException(
                normalized.Error ?? "OCI source identity is invalid.",
                nameof(url)
            );
        }

        var location = normalized.Value;
        return new ConfiguredSourceIdentity
        {
            Type = "oci",
            Url = location.Url,
            Path = location.Path,
        };
    }

    public static ManifestOperationResult<ConfiguredSourceIdentity> CreateForIgnore(
        IFileSystem fileSystem,
        string canonicalProjectDirectory,
        ProjectConfiguration.Source source
    ) =>
        ProjectSourceIdentityProviders
            .Default.Get(source)
            .CreateIdentityForIgnore(fileSystem, canonicalProjectDirectory, source);

    public static ManifestOperationResult<ConfiguredSourceIdentity> CreateForTrust(
        IFileSystem fileSystem,
        string projectDirectory,
        ProjectConfiguration.Source source
    ) =>
        ProjectSourceIdentityProviders
            .Default.Get(source)
            .CreateIdentityForTrust(fileSystem, projectDirectory, source);
}
