using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciProjectSourceValidator : IProjectSourceValidator
{
    public ProjectSourceKind Kind => ProjectSourceKind.Oci;

    public bool IsValidIdentity(ConfiguredSourceIdentity identity)
    {
        if (identity.Url is null || identity.Ref is not null)
        {
            return false;
        }

        var normalized = SourceIdentityNormalizer.NormalizeOciLocation(identity.Url, identity.Path);
        return normalized.Value is { } location
            && string.Equals(location.Url, identity.Url, StringComparison.Ordinal)
            && string.Equals(location.Path, identity.Path, StringComparison.Ordinal);
    }

    public void Validate(ProjectConfiguration.Source source, List<string> issues)
    {
        var oci =
            source as ProjectConfiguration.OciSource
            ?? throw new ArgumentException("An OCI source is required.", nameof(source));
        var location = SourceIdentityNormalizer.NormalizeOciLocation(oci.Url, oci.Path);
        var invalid =
            !string.Equals(oci.Type, ProjectConfigurationSourceTypes.Oci, StringComparison.Ordinal)
            || !location.IsSuccess
            || (
                oci.Username is { } username
                && (string.IsNullOrWhiteSpace(username) || username.Any(char.IsControl))
            );
        if (invalid)
        {
            issues.Add(
                $"OCI source '{source.Name}' must define an HTTPS registry URL and valid optional repository path and username."
            );
        }
    }

    public void ValidatePolicySelector(
        ProjectPolicy.SourceSelector selector,
        string collection,
        List<string> issues
    )
    {
        var hasInvalidPath = false;
        if (selector.Path is { } selectorPath)
        {
            var slashPath = ProjectPath.Normalize(selectorPath);
            var normalizedPath = SourceIdentityNormalizer.NormalizeOciRepositoryPath(selectorPath);
            hasInvalidPath =
                !normalizedPath.IsSuccess
                || normalizedPath.Value is null
                || !string.Equals(normalizedPath.Value, slashPath, StringComparison.Ordinal);
        }

        var hasInvalidUrl =
            selector.Url is not null
            && !SourceIdentityNormalizer
                .NormalizeOciLocation(selector.Url, selector.Path)
                .IsSuccess;
        if (hasInvalidPath || hasInvalidUrl)
        {
            issues.Add(
                $"Project policy OCI {collection} selector must use a valid optional HTTPS registry and repository path."
            );
        }
    }
}
