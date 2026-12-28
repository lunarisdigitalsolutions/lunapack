using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.PatchExport;

internal sealed class LockedPackPatchBaseline(
    IFileSystem fileSystem,
    PackInstallationPlanner planner
)
{
    public IEnumerable<(
        ProjectLockFile.ManagedFile File,
        ManifestOperationResult<string> Source
    )> Map(
        DiscoveredPack pack,
        IReadOnlyList<ProjectLockFile.ManagedFile> edits,
        ResourceLimits limits
    ) =>
        pack.LocalManifestSha256 is not null
            ? edits.Select(file =>
                (
                    file,
                    file.LocalCopySourcePath is { } path
                        ? ManifestOperationResult<string>.Success(path)
                        : ManifestOperationResult<string>.Failure(
                            "the lock has no verified verbatim source path; templates are not exported. Share the edit manually if appropriate."
                        )
                )
            )
            : MapImmutableRelease(pack, edits, limits);

    private IEnumerable<(
        ProjectLockFile.ManagedFile File,
        ManifestOperationResult<string> Source
    )> MapImmutableRelease(
        DiscoveredPack pack,
        IReadOnlyList<ProjectLockFile.ManagedFile> edits,
        ResourceLimits limits
    )
    {
        var declaredTargets = edits.Select(GetDeclaredTarget).ToHashSet(StringComparer.Ordinal);
        var targetDirectories = declaredTargets
            .SelectMany(GetParentPaths)
            .ToHashSet(StringComparer.Ordinal);
        var candidates = new List<ManagedFilePlanCandidate>();
        var unresolved = new Dictionary<(string Target, bool Directory), string>();
        var selectionBudget = new ManagedFileSelectionBudget(limits);
        foreach (var mapping in pack.Manifest.ManagedFiles)
        {
            var target = ProjectPath.Normalize(mapping.Target).TrimEnd('/');
            var selector = PackManagedFileSelector.Create(mapping).Value;
            var isDirectory = selector?.Kind is not PackManagedFileSelectorKind.File;
            if (!(isDirectory ? targetDirectories : declaredTargets).Contains(target))
            {
                continue;
            }

            if (selector?.IsExternal == true)
            {
                unresolved[(target, isDirectory)] =
                    "the baseline may use an external source; share this edit with the external source owner directly.";
                continue;
            }

            try
            {
                var expanded = planner.ExpandPackLocalMapping(pack, mapping, selectionBudget);
                if (expanded.Value is { } files)
                {
                    candidates.AddRange(
                        files.Where(file =>
                            declaredTargets.Contains(ProjectPath.Normalize(file.DeclaredTarget))
                        )
                    );
                    continue;
                }
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Treat an unreadable or aliased selector as unresolved, even if another selector matches.
            }

            unresolved[(target, isDirectory)] =
                "the locked source mapping cannot be read safely; restore the original pack files and remove any symbolic links.";
        }

        var byTarget = candidates.ToLookup(
            candidate => ProjectPath.Normalize(candidate.DeclaredTarget),
            StringComparer.Ordinal
        );
        foreach (var file in edits)
        {
            var target = GetDeclaredTarget(file);
            var unresolvedReason = unresolved.GetValueOrDefault((target, false))
                ?? GetParentPaths(target)
                    .Select(parent => unresolved.GetValueOrDefault((parent, true)))
                    .FirstOrDefault(reason => reason is not null);
            yield return (file, ResolveSource(pack, file, byTarget[target], unresolvedReason));
        }
    }

    private ManifestOperationResult<string> ResolveSource(
        DiscoveredPack pack,
        ProjectLockFile.ManagedFile file,
        IEnumerable<ManagedFilePlanCandidate> candidates,
        string? unresolvedReason
    )
    {
        var matches = candidates.Take(2).ToArray();
        if (unresolvedReason is not null || matches.Length != 1)
        {
            return ManifestOperationResult<string>.Failure(
                unresolvedReason
                    ?? (
                        matches.Length == 0
                            ? "the locked baseline mapping was not found; restore the original pack manifest and files."
                            : "the locked baseline mapping is ambiguous; ask the pack author to identify the original source file."
                    )
            );
        }

        var match = matches[0];
        var isTemplate = match.TemplateMode is not ManagedFileTemplateMode.None;
        if (isTemplate || match.Strategy.Type is not "copy")
        {
            return ManifestOperationResult<string>.Failure(
                isTemplate
                    ? "templates are not exported; describe the desired change to the pack author without sharing rendered values."
                    : "only verbatim copy files are exported; describe the merge change to the pack author."
            );
        }

        if (
            file.Strategy is { } recorded
            && !string.Equals(recorded.Method, match.Strategy.Method, StringComparison.Ordinal)
        )
        {
            return ManifestOperationResult<string>.Failure(
                "the source copy strategy differs from the lock; restore the original pack manifest."
            );
        }

        var sourcePath = fileSystem.Path.GetRelativePath(pack.PackDirectory, match.SourcePath);
        if (fileSystem.Path.DirectorySeparatorChar == '/' && sourcePath.Contains('\\'))
        {
            return ManifestOperationResult<string>.Failure(
                "the source filename contains a backslash; rename it in the pack before sharing edits."
            );
        }

        return ManifestOperationResult<string>.Success(ProjectPath.Normalize(sourcePath));
    }

    private static string GetDeclaredTarget(ProjectLockFile.ManagedFile file) =>
        ProjectPath.Normalize(file.DeclaredTargetPath ?? file.TargetPath);

    private static IEnumerable<string> GetParentPaths(string target)
    {
        for (
            var separator = target.LastIndexOf('/');
            separator > 0;
            separator = target.LastIndexOf('/', separator - 1)
        )
        {
            yield return target[..separator];
        }
    }
}
