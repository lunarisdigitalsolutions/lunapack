using System.Globalization;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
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
    CliConsole console,
    IOperationSnapshotSecurity? snapshotSecurity = null
)
{
    private const int DefaultTimeoutSeconds = 300;
    private readonly IOperationSnapshotSecurity _snapshotSecurity = snapshotSecurity
        ?? new OperationSnapshotSecurity();

    public async Task<ManifestOperationResult<ExternalSourceMaterialization>> MaterializeAsync(
        string projectDirectory,
        ExternalSourceRequirementPlan plan,
        ResourceLimits? resourceLimits = null,
        CancellationToken cancellationToken = default
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        LunapackTemporaryWorkspace? workspace = null;
        var workspaceTransferred = false;
        try
        {
            workspace = LunapackTemporaryWorkspace.Create(
                fileSystem,
                CacheLocationKind.Operations,
                cleanupPath =>
                {
                    _snapshotSecurity.PrepareForDelete(fileSystem, cleanupPath);
                    GitTemporaryWorkspace.Delete(fileSystem, cleanupPath);
                },
                cancellationToken
            );
            var workspacePath = workspace.Path;
            _snapshotSecurity.ApplyDirectory(workspacePath);
            var materialized = new Dictionary<string, MaterializedRoot>(StringComparer.Ordinal);
            var roots = new List<(string PackId, ExternalContentRoot Root)>();
            foreach (var group in plan.Groups)
            {
                var materializedGroup = await console.SourceProgress.TrackAsync(
                    group.WorkspaceSourceName,
                    SourcePhase.ResolveGitRef,
                    () =>
                        MaterializeGroupAsync(
                            projectDirectory,
                            group,
                            workspacePath,
                            materialized,
                            effectiveResourceLimits,
                            cancellationToken
                        ),
                    cancellationToken
                );
                if (materializedGroup.Value is not { } groupContent)
                {
                    return ManifestOperationResult<ExternalSourceMaterialization>.Failure(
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
            return ManifestOperationResult<ExternalSourceMaterialization>.Failure(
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
                FormatGitFailure(group.WorkspaceSourceName, "ref resolution", resolution.Error)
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
        console.Debug($"Materializing external source '{group.WorkspaceSourceName}'.");
        console.SourceProgress.SetPhase(SourcePhase.FetchGitContent);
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
            transportMode,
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

        console.SourceProgress.SetPhase(SourcePhase.CheckoutGitContent);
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
                FormatGitFailure(group.WorkspaceSourceName, "checkout", checkout.Error)
            );
        }

        console.SourceProgress.SetPhase(SourcePhase.ValidateGitContent);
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
            (
                "init",
                new[] { "init", "--quiet", workspace },
                GitTransportMode.SecureOnly,
                (string?)null
            ),
            (
                "remote setup",
                ["-C", workspace, "remote", "add", "--", "origin", group.Source.Url],
                GitTransportMode.SecureOnly,
                null
            ),
            (
                "commit fetch",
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
                "sparse checkout setup",
                ["-C", workspace, "sparse-checkout", "init", "--no-cone"],
                GitTransportMode.SecureOnly,
                null
            ),
            (
                "sparse checkout setup",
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
        foreach (var (step, command, commandTransportMode, repositoryUrl) in commands)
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
                return FormatGitFailure(group.WorkspaceSourceName, step, result.Error);
            }
        }

        return null;
    }

    private static string FormatGitFailure(string sourceName, string step, string? error)
    {
        var message = GitSourceFailureFormatter.Format(sourceName, error, "Git operation failed.");

        // Authentication guidance already names the source, whether it was formatted here or by
        // the ref resolver.
        return message.Contains($"Git source '{sourceName.Trim()}'", StringComparison.Ordinal)
            ? message
            : $"External source '{sourceName}' Git {step} failed: {message}";
    }

    private async Task<ManifestOperationResult<bool>> PreflightSnapshotAsync(
        ExternalSourceRequirementGroup group,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        GitTransportMode transportMode,
        ResourceLimits resourceLimits,
        CancellationToken cancellationToken
    )
    {
        console.SourceProgress.SetPhase(SourcePhase.ListGitFiles);
        var enumeration = await EnumerateSnapshotAsync(
            group,
            resolvedCommit,
            workspace,
            timeout,
            resourceLimits,
            includeSizes: false,
            cancellationToken
        );
        if (enumeration.Value is not { } records)
        {
            return ManifestOperationResult<bool>.Failure(
                enumeration.Error ?? "Unable to enumerate external source snapshot.",
                enumeration.ErrorKind
            );
        }

        console.SourceProgress.SetPhase(SourcePhase.FetchGitContent);
        var fetch = await FetchBlobsAsync(
            group,
            workspace,
            timeout,
            transportMode,
            records,
            cancellationToken
        );
        if (!fetch.IsSuccess)
        {
            return fetch;
        }

        console.SourceProgress.SetPhase(SourcePhase.ValidateGitContent);
        var sizes = await EnumerateSnapshotAsync(
            group,
            resolvedCommit,
            workspace,
            timeout,
            resourceLimits,
            includeSizes: true,
            cancellationToken
        );
        return sizes.IsSuccess
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                sizes.Error ?? "Unable to enumerate external source snapshot.",
                sizes.ErrorKind
            );
    }

    private async Task<ManifestOperationResult<bool>> FetchBlobsAsync(
        ExternalSourceRequirementGroup group,
        string workspace,
        TimeSpan timeout,
        GitTransportMode transportMode,
        string records,
        CancellationToken cancellationToken
    )
    {
        var entries = records.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var blobs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in entries)
        {
            var separator = record.IndexOf('\t', StringComparison.Ordinal);
            var parts = (separator < 0 ? string.Empty : record[..separator]).Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries
            );
            if (
                parts.Length != 3
                || (parts[2].Length != 40 && parts[2].Length != 64)
                || !parts[2].All(Uri.IsHexDigit)
            )
            {
                return ManifestOperationResult<bool>.Failure(
                    "Invalid external source Git tree entry."
                );
            }
            if (string.Equals(parts[1], "blob", StringComparison.Ordinal))
            {
                blobs.Add(parts[2]);
            }
        }

        console.Debug(
            $"Materializing external source '{group.WorkspaceSourceName}': {entries.Length} files."
        );
        if (blobs.Count > 0)
        {
            var fetched = await processRunner.RunBinaryAsync(
                [
                    "-C",
                    workspace,
                    "-c",
                    "fetch.negotiationAlgorithm=noop",
                    "fetch",
                    "origin",
                    "--no-tags",
                    "--no-write-fetch-head",
                    "--recurse-submodules=no",
                    "--filter=blob:none",
                    "--stdin",
                ],
                string.Join('\n', blobs) + "\n",
                timeout,
                64 * 1024,
                "External source blob fetch output",
                transportMode,
                group.Source.Url,
                cancellationToken
            );
            if (!fetched.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(
                    FormatGitFailure(group.WorkspaceSourceName, "blob fetch", fetched.Error),
                    fetched.ErrorKind
                );
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private async Task<ManifestOperationResult<string>> EnumerateSnapshotAsync(
        ExternalSourceRequirementGroup group,
        string resolvedCommit,
        string workspace,
        TimeSpan timeout,
        ResourceLimits resourceLimits,
        bool includeSizes,
        CancellationToken cancellationToken
    )
    {
        const long outputByteLimit = 64L * 1024 * 1024;
        const long recordByteLimit = 1L * 1024 * 1024;
        List<string> arguments = ["-C", workspace, "ls-tree", "-r"];
        if (includeSizes)
        {
            arguments.Add("-l");
        }
        arguments.AddRange(["-z", resolvedCommit, "--", group.Source.Path ?? "."]);
        var listed = await processRunner.RunBoundedRecordsAsync(
            arguments,
            timeout,
            resourceLimits.FilesPerPack,
            "External source snapshot enumeration",
            0,
            outputByteLimit,
            recordByteLimit,
            GitTransportMode.SecureOnly,
            null,
            cancellationToken
        );
        if (listed.Value is not { } output)
        {
            return ManifestOperationResult<string>.Failure(
                FormatGitFailure(group.WorkspaceSourceName, "tree enumeration", listed.Error),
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
                return ManifestOperationResult<string>.Failure(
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
                return ManifestOperationResult<string>.Failure(
                    observed.Error ?? "External source snapshot exceeds its configured limits.",
                    observed.ErrorKind
                );
            }
        }

        return ManifestOperationResult<string>.Success(output.StandardOutput);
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

    private sealed record MaterializedRoot(string Directory);

    private sealed record MaterializedGroup(MaterializedRoot Root, string ResolvedCommit);
}
