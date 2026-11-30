using System.Globalization;
using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.ExternalSources;

internal sealed class ExternalSourceMaterializer(
    IFileSystem fileSystem,
    IGitProcessRunner processRunner,
    GitRefResolver gitRefResolver,
    GitTransportPolicy transportPolicy,
    IOperationSnapshotSecurity? snapshotSecurity = null
)
{
    private const int DefaultTimeoutSeconds = 300;
    private readonly IOperationSnapshotSecurity _snapshotSecurity =
        snapshotSecurity ?? new OperationSnapshotSecurity();

    public async Task<ManifestOperationResult<ExternalSourceMaterialization>> MaterializeAsync(
        string projectDirectory,
        ExternalSourceRequirementPlan plan,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var workspacePath = LunapackTemporaryPaths.CreateOperationsWorkspace(fileSystem);
        LunapackTemporaryWorkspace? workspace = null;
        var workspaceTransferred = false;
        try
        {
            workspace = LunapackTemporaryWorkspace.Create(
                fileSystem,
                CacheLocationKind.Operations,
                workspacePath,
                cleanupPath =>
                {
                    _snapshotSecurity.PrepareForDelete(fileSystem, cleanupPath);
                    GitTemporaryWorkspace.Delete(fileSystem, cleanupPath);
                },
                cancellationToken
            );
            fileSystem.Directory.CreateDirectory(workspacePath);
            _snapshotSecurity.ApplyDirectory(workspacePath);
            var materialized = new Dictionary<string, MaterializedRoot>(StringComparer.Ordinal);
            var roots = new List<(string PackId, ExternalContentRoot Root)>();
            foreach (var group in plan.Groups)
            {
                var materializedGroup = await MaterializeGroupAsync(
                    projectDirectory,
                    group,
                    workspacePath,
                    materialized,
                    effectiveResourceLimits,
                    cancellationToken
                );
                if (materializedGroup.Value is not { } groupContent)
                {
                    return Failure(
                        workspacePath,
                        materializedGroup.Error
                            ?? $"Unable to materialize source '{group.WorkspaceSourceName}'.",
                        materializedGroup.ErrorKind
                    );
                }

                AddRoots(roots, group, groupContent);
            }

            var materialization = new ExternalSourceMaterialization(
                new ExternalContentRoots(roots),
                workspace
            );
            workspaceTransferred = true;
            return ManifestOperationResult<ExternalSourceMaterialization>.Success(materialization);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return Failure(
                workspacePath,
                $"Unable to materialize external sources: {exception.Message}"
            );
        }
        finally
        {
            if (!workspaceTransferred)
            {
                workspace?.Dispose();
            }
        }
    }

    private static void AddRoots(
        List<(string PackId, ExternalContentRoot Root)> roots,
        ExternalSourceRequirementGroup group,
        MaterializedGroup materializedGroup
    ) =>
        roots.AddRange(
            group.Uses.Select(use =>
                (
                    use.PackId,
                    new ExternalContentRoot(
                        use.Alias,
                        materializedGroup.Root.Directory,
                        group.WorkspaceSourceName,
                        group.Fingerprint.Value,
                        group.Fingerprint.Ref ?? string.Empty,
                        materializedGroup.ResolvedCommit
                    )
                )
            )
        );

    private async Task<ManifestOperationResult<MaterializedGroup>> MaterializeGroupAsync(
        string projectDirectory,
        ExternalSourceRequirementGroup group,
        string workspace,
        IDictionary<string, MaterializedRoot> materialized,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var authorization = await transportPolicy.AuthorizeAsync(
            projectDirectory,
            group.Source.Url,
            group.WorkspaceSourceName
        );
        if (!authorization.IsSuccess)
        {
            return ManifestOperationResult<MaterializedGroup>.Failure(
                authorization.Error ?? $"Unable to authorize source '{group.WorkspaceSourceName}'."
            );
        }
        var transportMode = authorization.Value;

        var resolution = await gitRefResolver.ResolveAsync(
            group.Source,
            cachedDefaultBranch: null,
            cancellationToken,
            transportMode
        );
        if (resolution.Value is not { } resolved)
        {
            return ManifestOperationResult<MaterializedGroup>.Failure(
                resolution.Error ?? $"Unable to resolve source '{group.WorkspaceSourceName}'."
            );
        }

        var cacheKey = $"{group.Fingerprint.Value}@{resolved.ResolvedCommit}";
        if (!materialized.TryGetValue(cacheKey, out var root))
        {
            var gitWorkspace = fileSystem.Path.Combine(
                workspace,
                materialized.Count.ToString(CultureInfo.InvariantCulture)
            );
            var result = await MaterializeRootAsync(
                group,
                resolved.ResolvedCommit,
                gitWorkspace,
                transportMode,
                resourceLimits,
                cancellationToken
            );
            if (result.Value is not { } createdRoot)
            {
                return ManifestOperationResult<MaterializedGroup>.Failure(
                    result.Error ?? $"Unable to materialize source '{group.WorkspaceSourceName}'.",
                    result.ErrorKind
                );
            }

            root = createdRoot;
            materialized.Add(cacheKey, root);
        }

        return ManifestOperationResult<MaterializedGroup>.Success(
            new MaterializedGroup(root, resolved.ResolvedCommit)
        );
    }

    private async Task<ManifestOperationResult<MaterializedRoot>> MaterializeRootAsync(
        ExternalSourceRequirementGroup group,
        string resolvedCommit,
        string workspace,
        GitTransportMode transportMode,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        var timeout = TimeSpan.FromSeconds(group.Source.TimeoutSeconds ?? DefaultTimeoutSeconds);
        var preparationError = await PrepareWorkspaceAsync(
            group,
            resolvedCommit,
            workspace,
            timeout,
            transportMode,
            cancellationToken
        );
        if (preparationError is not null)
        {
            return ManifestOperationResult<MaterializedRoot>.Failure(preparationError);
        }

        var preflight = await PreflightSnapshotAsync(
            group,
            resolvedCommit,
            workspace,
            timeout,
            resourceLimits,
            cancellationToken
        );
        if (!preflight.IsSuccess)
        {
            return ManifestOperationResult<MaterializedRoot>.Failure(
                preflight.Error ?? "External source snapshot exceeds its configured limits.",
                preflight.ErrorKind
            );
        }

        var checkout = await processRunner.RunAsync(
            ["-C", workspace, "checkout", "--quiet", "--detach", "FETCH_HEAD"],
            timeout,
            transportMode,
            group.Source.Url,
            cancellationToken
        );
        if (!checkout.IsSuccess)
        {
            return ManifestOperationResult<MaterializedRoot>.Failure(
                checkout.Error ?? "External source Git checkout failed."
            );
        }

        var root = GetContentRoot(workspace, group.Source.Path);
        if (!fileSystem.Directory.Exists(root))
        {
            return ManifestOperationResult<MaterializedRoot>.Failure(
                $"External source '{group.WorkspaceSourceName}' base path '{group.Fingerprint.Path}' is unavailable."
            );
        }

        var containment = ValidatePhysicalContainment(
            root,
            group.WorkspaceSourceName,
            resourceLimits
        );
        return containment.IsSuccess
            ? ManifestOperationResult<MaterializedRoot>.Success(new MaterializedRoot(root))
            : ManifestOperationResult<MaterializedRoot>.Failure(
                containment.Error ?? "External source contains an unsafe symbolic link."
            );
    }

    private async Task<string?> PrepareWorkspaceAsync(
        ExternalSourceRequirementGroup group,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        GitTransportMode transportMode,
        CancellationToken cancellationToken
    )
    {
        fileSystem.Directory.CreateDirectory(workspace);
        var commands = new[]
        {
            (new[] { "init", "--quiet", workspace }, GitTransportMode.SecureOnly, (string?)null),
            (
                ["-C", workspace, "remote", "add", "--", "origin", group.Source.Url],
                GitTransportMode.SecureOnly,
                null
            ),
            (
                new[]
                {
                    "-C",
                    workspace,
                    "fetch",
                    "--depth=1",
                    "--filter=blob:none",
                    "origin",
                    resolvedCommit,
                },
                transportMode,
                group.Source.Url
            ),
            (
                ["-C", workspace, "sparse-checkout", "init", "--no-cone"],
                GitTransportMode.SecureOnly,
                null
            ),
            (
                [
                    "-C",
                    workspace,
                    "sparse-checkout",
                    "set",
                    "--no-cone",
                    "--",
                    CreateSparsePattern(group.Source.Path),
                ],
                GitTransportMode.SecureOnly,
                null
            ),
        };
        foreach (var (command, commandTransportMode, repositoryUrl) in commands)
        {
            var result = await processRunner.RunAsync(
                command,
                timeout,
                commandTransportMode,
                repositoryUrl,
                cancellationToken
            );
            if (!result.IsSuccess)
            {
                return GitSourceFailureFormatter.Format(
                    group.WorkspaceSourceName,
                    result.Error,
                    "External source Git materialization failed."
                );
            }
        }

        return null;
    }

    private async Task<ManifestOperationResult<bool>> PreflightSnapshotAsync(
        ExternalSourceRequirementGroup group,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        const long outputByteLimit = 64L * 1024 * 1024;
        const long recordByteLimit = 1L * 1024 * 1024;
        var listed = await processRunner.RunBoundedRecordsAsync(
            [
                "-C",
                workspace,
                "ls-tree",
                "-r",
                "-l",
                "-z",
                resolvedCommit,
                "--",
                group.Source.Path ?? ".",
            ],
            timeout,
            resourceLimits.FilesPerPack,
            "External source snapshot enumeration",
            0,
            outputByteLimit,
            recordByteLimit,
            cancellationToken
        );
        if (listed.Value is not { } output)
        {
            return ManifestOperationResult<bool>.Failure(
                listed.Error ?? "Unable to enumerate external source snapshot.",
                listed.ErrorKind
            );
        }

        var budget = new PackSnapshotBudget(group.WorkspaceSourceName, resourceLimits);
        var sourcePath = ProjectPath.NormalizeOptional(group.Source.Path)?.Trim('/');
        var prefix =
            string.IsNullOrEmpty(sourcePath)
            || string.Equals(sourcePath, ".", StringComparison.Ordinal)
                ? string.Empty
                : $"{sourcePath}/";
        foreach (
            var record in output.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries)
        )
        {
            var separator = record.IndexOf('\t', StringComparison.Ordinal);
            var metadata = separator < 0 ? string.Empty : record[..separator];
            var repositoryPath = separator < 0 ? record : record[(separator + 1)..];
            if (!repositoryPath.StartsWith(prefix, StringComparison.Ordinal))
            {
                return ManifestOperationResult<bool>.Failure(
                    $"External source snapshot entry '{repositoryPath}' is outside source path '{group.Source.Path}'."
                );
            }

            var parts = metadata.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var size = 0L;
            if (
                parts.Length >= 4
                && !long.TryParse(
                    parts[3],
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out size
                )
            )
            {
                size = 0;
            }

            var observed = budget.AddFilePath(repositoryPath[prefix.Length..], size);
            if (!observed.IsSuccess)
            {
                return observed;
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<bool> ValidatePhysicalContainment(
        string root,
        string sourceName,
        ResourceLimits resourceLimits
    )
    {
        var canonicalRoot = fileSystem.Path.GetFullPath(root);
        var budget = new PackSnapshotBudget(sourceName, resourceLimits);
        var paths = fileSystem.Directory.EnumerateFileSystemEntries(
            root,
            "*",
            SearchOption.AllDirectories
        );
        foreach (var path in paths)
        {
            var isDirectory = fileSystem.Directory.Exists(path);
            if (fileSystem.File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                var target = isDirectory
                    ? Directory.ResolveLinkTarget(path, returnFinalTarget: true)
                    : File.ResolveLinkTarget(path, returnFinalTarget: true);
                if (target is null || !IsWithin(canonicalRoot, target.FullName))
                {
                    return ManifestOperationResult<bool>.Failure(
                        $"External source link '{ProjectPath.Normalize(fileSystem.Path.GetRelativePath(root, path))}' resolves outside its source root."
                    );
                }
            }

            var observed = isDirectory
                ? budget.AddDirectory()
                : budget.AddFile(fileSystem.FileInfo.New(path).Length);
            if (!observed.IsSuccess)
            {
                return observed;
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private bool IsWithin(string root, string path)
    {
        var candidate = fileSystem.Path.GetFullPath(path);
        var comparison =
            fileSystem.Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        var rootPrefix =
            fileSystem.Path.TrimEndingDirectorySeparator(root)
            + fileSystem.Path.DirectorySeparatorChar;
        return string.Equals(candidate, root, comparison)
            || candidate.StartsWith(rootPrefix, comparison);
    }

    private static string CreateSparsePattern(string? path) =>
        string.IsNullOrEmpty(path) ? "/*" : $"/{path.Trim('/')}/**";

    private string GetContentRoot(string workspace, string? path) =>
        string.IsNullOrEmpty(path)
            ? workspace
            : fileSystem.Path.Combine([
                workspace,
                .. path.Split('/', StringSplitOptions.RemoveEmptyEntries),
            ]);

    private ManifestOperationResult<ExternalSourceMaterialization> Failure(
        string workspace,
        string error
    )
    {
        return Failure(workspace, error, ManifestOperationErrorKind.General);
    }

    private ManifestOperationResult<ExternalSourceMaterialization> Failure(
        string workspace,
        string error,
        ManifestOperationErrorKind errorKind
    )
    {
        _snapshotSecurity.PrepareForDelete(fileSystem, workspace);
        GitTemporaryWorkspace.Delete(fileSystem, workspace);
        return ManifestOperationResult<ExternalSourceMaterialization>.Failure(error, errorKind);
    }

    private sealed record MaterializedRoot(string Directory);

    private sealed record MaterializedGroup(MaterializedRoot Root, string ResolvedCommit);
}
