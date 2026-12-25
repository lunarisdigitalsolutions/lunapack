using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Packs.Manifest;
using NuGet.Versioning;

namespace Lunapack.Cli.Packs;

internal sealed record PackReference(string Id, string? Version)
{
    public static ManifestOperationResult<PackReference> Parse(string value)
    {
        var versionSeparator = value.LastIndexOf('@');
        if (versionSeparator < 0)
        {
            return ManifestOperationResult<PackReference>.Success(new PackReference(value, null));
        }

        var hasPackId = versionSeparator > 0;
        var hasVersion = versionSeparator < value.Length - 1;
        if (!hasPackId || !hasVersion)
        {
            return ManifestOperationResult<PackReference>.Failure(
                $"Pack reference '{value}' must use the form id@version."
            );
        }

        return ManifestOperationResult<PackReference>.Success(
            new PackReference(value[..versionSeparator], value[(versionSeparator + 1)..])
        );
    }

    /// <summary>
    /// Describes why a value cannot name any pack or link, or returns <see langword="null"/>.
    /// Pack manifests and link definitions only allow IDs with this syntax, and a version that
    /// is not a NuGet version never matches a release.
    /// </summary>
    public static string? FindSyntaxError(string value)
    {
        var parsed = Parse(value);
        if (parsed.Value is not { } reference)
        {
            return parsed.Error;
        }

        // The pack-ID pattern tolerates one trailing line feed.
        if (!ManifestModelValidator.IsPackId(reference.Id) || reference.Id.EndsWith('\n'))
        {
            var hint = StartsWithUnicodeDash(value)
                ? " Options start with '-' or '--', not with a typographic dash."
                : string.Empty;
            return $"Invalid pack reference '{value}'.{hint}";
        }

        return reference.Version is null || NuGetVersion.TryParse(reference.Version, out _)
            ? null
            : $"Invalid pack reference '{value}'. Version '{reference.Version}' is not a valid semantic version.";
    }

    private static bool StartsWithUnicodeDash(string value) =>
        value.Length > 0 && value[0] is (>= '\u2010' and <= '\u2015') or '\u2212';
}
