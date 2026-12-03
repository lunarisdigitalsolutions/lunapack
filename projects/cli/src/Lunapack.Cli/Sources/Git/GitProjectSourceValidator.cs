using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Git;

internal sealed class GitProjectSourceValidator : IProjectSourceValidator
{
    public ProjectSourceKind Kind => ProjectSourceKind.Git;

    public bool IsValidIdentity(ConfiguredSourceIdentity identity) =>
        !string.IsNullOrEmpty(identity.Url)
        && (identity.Ref is null || GitRefSafety.IsSafe(identity.Ref))
        && (
            identity.Path is null || ProjectSourcePathRules.IsSafeProjectRelativePath(identity.Path)
        );

    public void Validate(ProjectConfiguration.Source source, List<string> issues)
    {
        var git =
            source as ProjectConfiguration.GitSource
            ?? throw new ArgumentException("A Git source is required.", nameof(source));
        var repository = SourceIdentityNormalizer.NormalizeRepository(git.Url);
        var isInvalid =
            !string.Equals(git.Type, ProjectConfigurationSourceTypes.Git, StringComparison.Ordinal)
            || string.IsNullOrEmpty(git.Url)
            || (git.Ref is not null && !GitRefSafety.IsSafe(git.Ref))
            || (git.Path is not null && !ProjectSourcePathRules.IsSafeProjectRelativePath(git.Path))
            || git.TimeoutSeconds is < 1 or > 300;
        if (isInvalid)
        {
            issues.Add("Git sources must define a URL and valid optional ref, path, and timeout.");
        }

        if (!repository.IsSuccess)
        {
            issues.Add($"Git source '{source.Name}' URL is invalid.");
        }
    }

    public void ValidatePolicySelector(
        ProjectPolicy.SourceSelector selector,
        string collection,
        List<string> issues
    )
    {
        var invalidRepository =
            selector.Url is not null
            && !SourceIdentityNormalizer.NormalizeRepository(selector.Url).IsSuccess;
        var invalidPath =
            selector.Path is not null
            && !ProjectSourcePathRules.IsSafeProjectRelativePath(selector.Path);
        if (invalidRepository || invalidPath)
        {
            issues.Add(
                $"Project policy Git {collection} selector must use a valid optional repository and path."
            );
        }
    }
}
