using Lunapack.Cli.Application.Paths;

namespace Lunapack.Cli.Sources;

internal static class ProjectSourcePathRules
{
    public static bool IsCanonicalAbsolutePath(string? value)
    {
        if (string.IsNullOrEmpty(value) || !Path.IsPathFullyQualified(value))
        {
            return false;
        }

        try
        {
            var canonicalPath = ProjectPath.Normalize(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(value))
            );
            var suppliedPath = ProjectPath.Normalize(Path.TrimEndingDirectorySeparator(value));
            return string.Equals(canonicalPath, suppliedPath, StringComparison.Ordinal);
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static bool IsRelativePath(string? value) =>
        !string.IsNullOrEmpty(value)
        && !IsAbsolutePath(value)
        && !ProjectPath.ContainsUnsafePathCharacters(value);

    public static bool IsSafeProjectRelativePath(string? value)
    {
        if (
            string.IsNullOrEmpty(value)
            || IsAbsolutePath(value)
            || ProjectPath.ContainsUnsafePathCharacters(value)
        )
        {
            return false;
        }

        return !value
            .Split(['/', '\\'], StringSplitOptions.None)
            .Contains("..", StringComparer.Ordinal);
    }

    public static bool IsAbsolutePath(string value) =>
        value.StartsWith('/')
        || value.StartsWith('\\')
        || (value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':');
}
