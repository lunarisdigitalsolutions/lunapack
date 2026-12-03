using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Sources.Local;

internal sealed class LocalProjectSourceValidator : IProjectSourceValidator
{
    public ProjectSourceKind Kind => ProjectSourceKind.Local;

    public bool IsValidIdentity(ConfiguredSourceIdentity identity) =>
        ProjectSourcePathRules.IsCanonicalAbsolutePath(identity.Path)
        && identity.Url is null
        && identity.Ref is null;

    public void Validate(ProjectConfiguration.Source source, List<string> issues)
    {
        var local =
            source as ProjectConfiguration.LocalSource
            ?? throw new ArgumentException("A local source is required.", nameof(source));
        if (
            !string.Equals(
                local.Type,
                ProjectConfigurationSourceTypes.Local,
                StringComparison.Ordinal
            ) || !ProjectSourcePathRules.IsRelativePath(local.Path)
        )
        {
            issues.Add("Local sources must have type 'local' and a relative path.");
        }
    }

    public void ValidatePolicySelector(
        ProjectPolicy.SourceSelector selector,
        string collection,
        List<string> issues
    )
    {
        if (
            selector.Url is not null
            || selector.Path is { }
                && !ProjectSourcePathRules.IsSafeProjectRelativePath(selector.Path)
        )
        {
            issues.Add(
                $"Project policy local {collection} selector must use an optional safe relative path."
            );
        }
    }
}
