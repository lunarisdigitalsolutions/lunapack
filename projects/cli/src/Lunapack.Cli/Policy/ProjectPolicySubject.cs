using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Policy;

internal static class ProjectPolicySubject
{
    public static bool IsCanonical(string rule, string subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return false;
        }

        return rule switch
        {
            ProjectPolicy.RuleCodes.SourceDenied or ProjectPolicy.RuleCodes.SourceNotAllowed =>
                IsCanonicalLocation(subject),
            ProjectPolicy.RuleCodes.GitCommitPinRequired => IsCanonicalGitLocation(subject),
            ProjectPolicy.RuleCodes.ScriptModeNotAllowed => subject
                is "script-mode:prompt"
                    or "script-mode:run"
                    or "script-mode:skip",
            _ => false,
        };
    }

    private static bool IsCanonicalLocation(string subject)
    {
        if (subject.StartsWith("local:", StringComparison.Ordinal))
        {
            var path = subject["local:".Length..];
            var normalized = SourceIdentityNormalizer.NormalizeLocalSourcePath(path);
            return normalized.Value is { } canonical
                && string.Equals(subject, $"local:{canonical}", StringComparison.Ordinal);
        }

        return IsCanonicalGitLocation(subject) || IsCanonicalOciLocation(subject);
    }

    private static bool IsCanonicalGitLocation(string subject)
    {
        const string prefix = "git:";
        if (!subject.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var pathSeparator = subject.IndexOf('#', prefix.Length);
        if (pathSeparator <= prefix.Length)
        {
            return false;
        }

        var repository = subject[prefix.Length..pathSeparator];
        var path = subject[(pathSeparator + 1)..];
        if (!path.StartsWith('/') || subject.IndexOf('#', pathSeparator + 1) >= 0)
        {
            return false;
        }

        var normalizedRepository = repository.StartsWith("file://", StringComparison.Ordinal)
            ? NormalizeFileRepository(repository)
            : SourceIdentityNormalizer.NormalizeRepository($"https://{repository}");
        var normalizedPath = SourceIdentityNormalizer.NormalizeBasePath(path[1..]);
        if (
            normalizedRepository.Value is not { } canonicalRepository
            || normalizedPath.Value is not { } canonicalPath
        )
        {
            return false;
        }

        return string.Equals(
            subject,
            $"git:{canonicalRepository}#{canonicalPath}",
            StringComparison.Ordinal
        );
    }

    private static ManifestOperationResult<string> NormalizeFileRepository(string repository)
    {
        var path = repository["file://".Length..];
        var normalized = SourceIdentityNormalizer.NormalizeLocalSourcePath(path);
        return normalized.Value is { } canonical
            ? ManifestOperationResult<string>.Success($"file://{canonical}")
            : ManifestOperationResult<string>.Failure(
                normalized.Error ?? "Git file repository path is invalid."
            );
    }

    private static bool IsCanonicalOciLocation(string subject)
    {
        const string prefix = "oci:";
        if (!subject.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var pathSeparator = subject.IndexOf('#', prefix.Length);
        if (
            pathSeparator <= prefix.Length
            || subject.IndexOf('#', pathSeparator + 1) >= 0
            || pathSeparator + 1 >= subject.Length
        )
        {
            return false;
        }

        var origin = subject[prefix.Length..pathSeparator];
        var encodedPath = subject[(pathSeparator + 1)..];
        var repositoryPath = string.Equals(encodedPath, "/", StringComparison.Ordinal)
            ? null
            : encodedPath;
        var normalized = SourceIdentityNormalizer.NormalizeOciLocation(origin, repositoryPath);
        return normalized.Value is { } location
            && string.Equals(
                subject,
                $"oci:{location.Url}#{location.Path ?? "/"}",
                StringComparison.Ordinal
            );
    }
}
