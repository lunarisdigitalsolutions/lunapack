using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.PatchExport;

internal sealed class PackPatchExporter(
    IFileSystem fileSystem,
    IProjectStateStore stateStore,
    PackCatalog catalog,
    GitPackMaterializer materializer,
    PackInstallationPlanner planner
)
{
    private const int MaximumFileBytes = 1024 * 1024;
    private readonly LockedPackPatchBaseline _baseline = new(fileSystem, planner);

    public async Task<int> ExportAsync(
        string projectDirectory,
        string? packId,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var workspaceRoot = fileSystem.Path.GetPathRoot(projectDirectory)
                ?? throw new IOException("Unable to identify the workspace root.");
            EnsureNoAliasesBelow(workspaceRoot, projectDirectory);
            foreach (
                var name in new[]
                {
                    ProjectStateStore.ConfigurationFileName,
                    ProjectStateStore.LockFileName,
                }
            )
            {
                ProjectMutationPathSecurity.EnsureNoAliases(
                    fileSystem,
                    projectDirectory,
                    fileSystem.Path.Combine(projectDirectory, name)
                );
            }
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            error.WriteLine(
                "Unable to read the workspace safely. Use a workspace with regular configuration and lock files and no symbolic links at those paths."
            );
            return 1;
        }

        var loaded = await stateStore.LoadAsync(projectDirectory);
        if (loaded.Value is not { } state)
        {
            error.WriteLine(
                "Unable to read workspace state. Check lunapack.yml and lunapack-lock.yml in the workspace."
            );
            return 1;
        }

        var packs = state
            .LockFile.Packs.Where(pack =>
                packId is null || string.Equals(pack.Id, packId, StringComparison.Ordinal)
            )
            .OrderBy(pack => pack.Id, StringComparer.Ordinal)
            .ToArray();
        if (packId is not null && packs.Length == 0)
        {
            error.WriteLine(
                $"Pack '{packId}' is not installed. Use 'luna audit' to find installed pack IDs."
            );
            return 1;
        }

        var owners = ManagedRootInventory.CreateOwnershipMap(state.LockFile, fileSystem);
        var byteLimit = Math.Min(MaximumFileBytes, state.EffectiveResourceLimits.RenderedFileBytes);
        var catalogBudget = new CatalogManifestBudget(state.EffectiveResourceLimits);
        foreach (var pack in packs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var edits = FindEdits(projectDirectory, pack, owners, byteLimit, error);
            if (edits.Count == 0)
            {
                continue;
            }

            await ExportPackAsync(
                projectDirectory,
                state,
                pack,
                edits,
                byteLimit,
                catalogBudget,
                output,
                error,
                cancellationToken
            );
        }

        return 0;
    }

    private async Task ExportPackAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack pack,
        List<ProjectLockFile.ManagedFile> edits,
        long byteLimit,
        CatalogManifestBudget catalogBudget,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        var resolved = await ResolveBaselineAsync(projectDirectory, state, pack, catalogBudget);
        if (resolved.Value is not { } baseline)
        {
            foreach (var edit in edits)
            {
                Skip(error, pack, edit, resolved.Error);
            }

            return;
        }

        if (baseline.GitSource is null && baseline.OciSource is null)
        {
            ExportPack(projectDirectory, state, pack, baseline, edits, byteLimit, output, error);
            return;
        }

        var materialized = await materializer.MaterializeAsync(
            projectDirectory,
            new ResolvedPackGraph([baseline]),
            state.Configuration,
            state.EffectiveResourceLimits,
            cancellationToken
        );
        if (materialized.Value is not { } snapshot)
        {
            foreach (var edit in edits)
            {
                Skip(
                    error,
                    pack,
                    edit,
                    "the pinned release content cannot be read; restore access to the locked commit or digest."
                );
            }

            return;
        }

        await using (snapshot)
        {
            ExportPack(
                projectDirectory,
                state,
                pack,
                snapshot.Graph.Packs[0],
                edits,
                byteLimit,
                output,
                error
            );
        }
    }

    private List<ProjectLockFile.ManagedFile> FindEdits(
        string projectDirectory,
        ProjectLockFile.ResolvedPack pack,
        Dictionary<string, List<ManagedRootOwner>> owners,
        long byteLimit,
        TextWriter error
    )
    {
        var edits = new List<ProjectLockFile.ManagedFile>();
        foreach (
            var file in pack.ManagedFiles.OrderBy(file => file.TargetPath, StringComparer.Ordinal)
        )
        {
            var current = ReadFile(
                projectDirectory,
                file.TargetPath,
                byteLimit,
                "project file",
                "local deletion or missing file; restore the project target before exporting edits."
            );
            if (current.Value is not { } contents)
            {
                Skip(error, pack, file, current.Error);
                continue;
            }

            if (MatchesDigest(contents, file.Sha256))
            {
                continue;
            }

            var reason = GetUnsupportedReason(file, owners, contents);
            if (reason is not null)
            {
                Skip(error, pack, file, reason);
                continue;
            }

            edits.Add(file);
        }

        return edits;
    }

    private static string? GetUnsupportedReason(
        ProjectLockFile.ManagedFile file,
        Dictionary<string, List<ManagedRootOwner>> owners,
        byte[] contents
    )
    {
        if (owners[file.TargetPath].Count != 1)
        {
            return "shared target; identify the intended owner and share the change manually.";
        }

        if (file.Content is not null || file.Strategy is { Type: not "copy" })
        {
            return "merge strategy; describe the desired change to the pack author.";
        }

        if (
            file.SourceAlias is not null
            || file.SourceFingerprint is not null
            || file.SourceName is not null
            || file.SourcePath is not null
        )
        {
            return "external source; share the edit with the external source owner directly.";
        }

        return UnifiedPackPatch.DecodeText(contents) is null
            ? "binary or non-UTF-8 project file; share the change manually if appropriate."
            : null;
    }

    private async Task<ManifestOperationResult<DiscoveredPack>> ResolveBaselineAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack pack,
        CatalogManifestBudget catalogBudget
    )
    {
        if (
            pack.SourceIdentity is null
            || (pack.SourceIdentity.Type is "git" && pack.GitSource is null)
            || (pack.SourceIdentity.Type is "oci" && pack.OciSource is null)
        )
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                "the lock has no exact source pin; recover a lock file that records the original source and release."
            );
        }

        if (
            pack.SourceIdentity is { Type: "local", Path: { } path }
            && !CanReadLocalRelease(projectDirectory, path, pack.PackPath)
        )
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                "the locked local pack or manifest is missing or unsafe; restore it at the recorded path without symbolic links."
            );
        }

        var resolved = await catalog.ResolveLockedAsync(
            projectDirectory,
            state.Configuration,
            pack,
            state.EffectiveResourceLimits,
            catalogBudget,
            requireExactRelease: true
        );
        if (
            resolved.Value is not { } baseline
            || baseline.SourceIdentity != pack.SourceIdentity
            || !string.Equals(
                baseline.GitSource?.ResolvedCommit,
                pack.GitSource?.ResolvedCommit,
                StringComparison.OrdinalIgnoreCase
            )
            || !string.Equals(
                baseline.OciSource?.ManifestDigest,
                pack.OciSource?.ManifestDigest,
                StringComparison.Ordinal
            )
            || !string.Equals(
                baseline.OciSource?.ContentDigest,
                pack.OciSource?.ContentDigest,
                StringComparison.Ordinal
            )
        )
        {
            return ManifestOperationResult<DiscoveredPack>.Failure(
                "the exact locked release is unavailable; restore or unignore its configured source and recorded version, path, and pin."
            );
        }

        return resolved;
    }

    private bool CanReadLocalRelease(string projectDirectory, string sourcePath, string packPath)
    {
        try
        {
            var sourceRoot = fileSystem.Path.GetFullPath(sourcePath, projectDirectory);
            var packDirectory = fileSystem.Path.GetFullPath(packPath, sourceRoot);
            var fromWorkspace = fileSystem.Path.GetRelativePath(projectDirectory, sourceRoot);
            var insideWorkspace = ProjectPath
                .NormalizeProjectRelativePath(fileSystem, projectDirectory, fromWorkspace)
                .IsSuccess;
            var boundary = insideWorkspace
                ? projectDirectory
                : fileSystem.Path.GetPathRoot(sourceRoot);
            if (boundary is null)
            {
                return false;
            }

            EnsureNoRootAlias(sourceRoot);
            EnsureNoAliasesBelow(boundary, sourceRoot);
            EnsureNoAliasesBelow(sourceRoot, packDirectory);
            var manifest = fileSystem.Path.Combine(packDirectory, PackManifestStore.FileName);
            ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, packDirectory, manifest);
            return fileSystem.File.Exists(manifest);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return false;
        }
    }

    private void ExportPack(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack pack,
        DiscoveredPack baseline,
        IReadOnlyList<ProjectLockFile.ManagedFile> edits,
        long byteLimit,
        TextWriter output,
        TextWriter error
    )
    {
        try
        {
            EnsureNoRootAlias(baseline.SourcePath);
            EnsureNoAliasesBelow(baseline.SourcePath, baseline.PackDirectory);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            foreach (var edit in edits)
            {
                Skip(
                    error,
                    pack,
                    edit,
                    "the locked pack directory is missing or unsafe; restore it without symbolic links."
                );
            }

            return;
        }

        var mappings = _baseline.Map(baseline, edits, state.EffectiveResourceLimits).ToArray();
        var sourceClaims = mappings
            .Where(mapping => mapping.Source.Value is not null)
            .ToLookup(
                mapping => mapping.Source.Value,
                ProjectPath.ProjectRelativePathComparer(fileSystem)
            );
        foreach (var (file, source) in mappings)
        {
            if (source.Value is not { } sourcePath)
            {
                Skip(error, pack, file, source.Error);
                continue;
            }

            if (sourceClaims[sourcePath].Count() > 1)
            {
                Skip(
                    error,
                    pack,
                    file,
                    "multiple local edits map to one pack file; reconcile the edits before sharing."
                );
                continue;
            }

            var exported = ExportFile(
                projectDirectory,
                pack,
                baseline,
                file,
                sourcePath,
                byteLimit,
                output
            );
            if (exported is not null)
            {
                Skip(error, pack, file, exported);
            }
        }
    }

    private string? ExportFile(
        string projectDirectory,
        ProjectLockFile.ResolvedPack pack,
        DiscoveredPack baseline,
        ProjectLockFile.ManagedFile file,
        string sourcePath,
        long byteLimit,
        TextWriter output
    )
    {
        var source = ReadFile(
            baseline.PackDirectory,
            sourcePath,
            byteLimit,
            "baseline file",
            "the locked baseline file is missing; restore the original pack file."
        );
        if (source.Value is not { } original)
        {
            return source.Error;
        }

        if (!MatchesDigest(original, file.Sha256))
        {
            return "baseline bytes do not match the locked digest; restore the exact original pack file.";
        }

        var current = ReadFile(
            projectDirectory,
            file.TargetPath,
            byteLimit,
            "project file",
            "local deletion or missing file; restore the project target before exporting edits."
        );
        if (current.Value is not { } edited)
        {
            return current.Error;
        }

        if (MatchesDigest(edited, file.Sha256))
        {
            return null;
        }

        if (
            UnifiedPackPatch.DecodeText(original) is not { } from
            || UnifiedPackPatch.DecodeText(edited) is not { } to
        )
        {
            return "binary or non-UTF-8 file; share the change manually if appropriate.";
        }

        var provenance = $"# LunaPack: {pack.Id}@{pack.Version}\n";
        if (pack.GitSource is { } git)
        {
            provenance += $"# LunaPack-Commit: {git.ResolvedCommit}\n";
        }
        if (pack.OciSource is { } oci)
        {
            provenance += $"# LunaPack-Manifest-Digest: {oci.ManifestDigest}\n";
        }
        provenance += $"# LunaPack-Baseline-SHA256: {file.Sha256.ToLowerInvariant()}\n";

        return UnifiedPackPatch.TryWrite(output, sourcePath, provenance, from, to)
            ? null
            : "the line diff exceeds the export work limit; split the edits or share them manually.";
    }

    private ManifestOperationResult<byte[]> ReadFile(
        string directory,
        string path,
        long byteLimit,
        string inputName,
        string missingReason
    )
    {
        try
        {
            if (!IsSafeFilePath(path))
            {
                return ManifestOperationResult<byte[]>.Failure(
                    $"the {inputName} path is unsafe; use regular workspace and pack paths."
                );
            }

            using var stream = ProjectFileReader.OpenRead(fileSystem, directory, path);
            var read = BoundedFileReader.ReadBytes(stream, byteLimit, inputName);
            return read.Value is null
                ? ManifestOperationResult<byte[]>.Failure(
                    $"{read.Error} Share the change manually if appropriate."
                )
                : read;
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return ManifestOperationResult<byte[]>.Failure(missingReason);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            return ManifestOperationResult<byte[]>.Failure(
                $"the {inputName} could not be read safely; check permissions and remove symbolic links or reparse points."
            );
        }
    }

    private void EnsureNoRootAlias(string directory)
    {
        if (fileSystem.File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("The read root cannot be a symbolic link or reparse point.");
        }
    }

    private void EnsureNoAliasesBelow(string directory, string child)
    {
        if (fileSystem.Path.GetRelativePath(directory, child) is not ".")
        {
            ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, directory, child);
        }
    }

    private static bool IsSafeFilePath(string path) =>
        !path.Contains(':')
        && !ProjectPath.ContainsUnsafePathCharacters(path)
        && path.Split('/')
            .All(segment =>
                segment is not ("" or "." or "..")
                && !string.Equals(
                    segment.TrimEnd(' ', '.'),
                    ".git",
                    StringComparison.OrdinalIgnoreCase
                )
                && (!OperatingSystem.IsWindows() || IsSafeWindowsSegment(segment))
            );

    private static bool IsSafeWindowsSegment(string segment)
    {
        if (
            segment.EndsWith(' ')
            || segment.EndsWith('.')
            || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        )
        {
            return false;
        }

        var basename = segment.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return basename
                is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "GIT~1")
            && !(
                basename.Length == 4
                && (
                    basename.StartsWith("COM", StringComparison.Ordinal)
                    || basename.StartsWith("LPT", StringComparison.Ordinal)
                )
                && "0123456789¹²³".Contains(basename[3])
            );
    }

    private static bool IsReadFailure(Exception exception) =>
        exception
            is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or NotSupportedException;

    private static bool MatchesDigest(byte[] contents, string sha256) =>
        string.Equals(
            Convert.ToHexString(SHA256.HashData(contents)),
            sha256,
            StringComparison.OrdinalIgnoreCase
        );

    private static void Skip(
        TextWriter error,
        ProjectLockFile.ResolvedPack pack,
        ProjectLockFile.ManagedFile file,
        string? reason
    ) => error.WriteLine($"Skipped {pack.Id}@{pack.Version} '{file.TargetPath}': {reason}");
}
