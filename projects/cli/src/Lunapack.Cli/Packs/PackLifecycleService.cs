using System.Diagnostics;
using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ContentScreening;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Instructions;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.ManagedFiles.Strategies;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs;

internal sealed class PackLifecycleService(
    IFileSystem fileSystem,
    CompositePackGraphResolver graphResolver,
    PackInstallationPlanner installationPlanner,
    PackUpdatePlanner updatePlanner,
    PackUpdateTransaction updateTransaction,
    IProjectStateStore projectStateStore,
    CliConsole console,
    GitTransportPolicy transportPolicy,
    LifecycleHookPolicyStore configuredHookPolicyStore,
    GitPackMaterializer? configuredGitPackMaterializer = null,
    LifecycleHookPlanner? configuredHookPlanner = null,
    LifecycleHookAuthorizer? configuredHookAuthorizer = null,
    LifecycleHookExecutor? configuredHookExecutor = null,
    ExternalSourceRequirementPlanner? configuredExternalSourceRequirementPlanner = null,
    ExternalSourceMaterializer? configuredExternalSourceMaterializer = null,
    ExternalSourceConsentCoordinator? configuredExternalSourceConsentCoordinator = null,
    ConfiguredSourceIgnoreService? configuredSourceIgnoreService = null,
    ProjectPolicyEvaluator? configuredPolicyEvaluator = null
)
{
    private readonly GitPackMaterializer _gitPackMaterializer = configuredGitPackMaterializer
        ?? new GitPackMaterializer(fileSystem, new GitProcessRunner(), console, transportPolicy);
    private readonly CliConsole _console = console;
    private readonly ProjectPolicyEvaluator _policyEvaluator = configuredPolicyEvaluator
        ?? new ProjectPolicyEvaluator();
    private readonly ConfiguredSourceIgnoreService? _sourceIgnoreService =
        configuredSourceIgnoreService;
    private readonly LifecycleHookPolicyStore _hookPolicyStore = configuredHookPolicyStore;
    private readonly LifecycleHookPlanner _hookPlanner = configuredHookPlanner ?? new(fileSystem);
    private readonly LifecycleHookAuthorizer _hookAuthorizer = configuredHookAuthorizer
        ?? new(
            new UserSettingsStore(fileSystem),
            new TrustPolicy(fileSystem),
            new LifecycleCommandResolver(fileSystem),
            new ConsoleLifecycleHookConfirmer(console)
        );
    private readonly LifecycleHookExecutor _hookExecutor = configuredHookExecutor
        ?? new(fileSystem, console);
    private readonly ExternalSourceRequirementPlanner _externalSourceRequirementPlanner =
        configuredExternalSourceRequirementPlanner
        ?? new(
            new GitRefResolver(new GitProcessRunner()),
            transportPolicy,
            configuredPolicyEvaluator ?? new ProjectPolicyEvaluator()
        );
    private readonly ExternalSourceMaterializer _externalSourceMaterializer =
        configuredExternalSourceMaterializer
        ?? new(
            fileSystem,
            new GitProcessRunner(),
            new GitRefResolver(new GitProcessRunner()),
            transportPolicy,
            console
        );
    private readonly ExternalSourceConsentCoordinator _externalSourceConsentCoordinator =
        configuredExternalSourceConsentCoordinator
        ?? new(
            console.IsInteractive
                ? new ConsoleExternalSourceApprover(console)
                : new DenyExternalSourceApprover(),
            console.IsInteractive
                ? new ConsoleExternalSourceIdentifierPrompter(console)
                : new DenyExternalSourceIdentifierPrompter()
        );

    private readonly PackUninstallPlanner _uninstallPlanner = new(fileSystem);

    private const string InvalidStateMessage = "Resulting project state cannot be persisted.";

    private readonly PackRenameMigrator _renameMigrator = new(graphResolver.PackCatalog, console);

    private async Task<ManifestOperationResult<ProjectState>> LoadMigratedStateAsync(
        string projectDirectory,
        bool requireRegistryChecks = false,
        bool warnUnavailable = false,
        IReadOnlyList<ProjectConfiguration.RequestedPack>? requestedRoots = null,
        PackPlanTrace? trace = null
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        return loadedState.Value is { } state
            ? await MigrateStateAsync(
                projectDirectory,
                state,
                requireRegistryChecks,
                warnUnavailable,
                requestedRoots,
                trace
            )
            : loadedState;
    }

    private async Task<ManifestOperationResult<ProjectState>> MigrateStateAsync(
        string projectDirectory,
        ProjectState state,
        bool requireRegistryChecks = false,
        bool warnUnavailable = false,
        IReadOnlyList<ProjectConfiguration.RequestedPack>? requestedRoots = null,
        PackPlanTrace? trace = null
    )
    {
        trace?.State = state;
        var migration = AreSourcesAllowed(state)
            ? await _renameMigrator.MigrateAsync(
                projectDirectory,
                state,
                requireRegistryChecks,
                warnUnavailable,
                requestedRoots
            )
            : ManifestOperationResult<ProjectState>.Success(state);
        trace?.State = migration.Value ?? state;
        return migration;
    }

    /// <summary>
    /// Checks project policy without reporting it. A blocked source must not be contacted for
    /// renames; the calling command reports the policy result itself.
    /// </summary>
    private bool AreSourcesAllowed(ProjectState state) =>
        _policyEvaluator.EvaluateConfiguration(state.Configuration).Value
            is { HasBlockingFindings: false };

    private void WriteRenames(IReadOnlyList<PackRename> renames)
    {
        foreach (var rename in renames)
        {
            _console.Info(rename.Describe());
        }
    }

    private async Task CarryRenamedTrustAsync(
        string projectDirectory,
        IReadOnlyList<PackRename> renames
    )
    {
        var carried = await _hookAuthorizer.SaveRenamedTrustAsync(projectDirectory, renames);
        if (!carried.IsSuccess)
        {
            var commands = renames
                .Select(rename => $"'luna trust pack {rename.NewId} --source {rename.SourceName}'")
                .Distinct(StringComparer.Ordinal);
            _console.Warning(
                $"The project was updated, but script approvals for renamed packs could not be carried over: {carried.Error} Luna asks again before it runs their scripts. To restore an earlier approval, run {string.Join(" or ", commands)}."
            );
        }
    }

    public async Task<int> InstallAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        Action<TimeSpan>? onManagedFileChangesApplied = null,
        Action<PackUpdatePlan>? onUpdateApplied = null,
        Action<PackSourceSelection>? onSourceSelected = null,
        CancellationToken cancellationToken = default
    )
    {
        _console.Info($"Installing pack '{installationRequest.PackReference.Id}'.");
        var preparation = await PrepareInstallationAsync(
            projectDirectory,
            installationRequest,
            ExternalSourceConsentMode.Require
        );
        if (preparation.Value is PreparedInstall.DependencyPromotion promotion)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var saved = await projectStateStore.SaveConfigurationAsync(
                projectDirectory,
                promotion.State
            );
            if (!saved.IsSuccess)
            {
                return _console.Fail(saved.Error);
            }

            _console.Info(
                $"Added installed dependency '{promotion.SelectedRelease.Id}' as a requested pack."
            );
            return 0;
        }

        if (preparation.Value is not PreparedPackInstallation preparedInstallation)
        {
            return _console.Fail(preparation.Error);
        }

        WriteRenames(preparedInstallation.State.Renames);
        WriteManagedFileTemplateDiagnostics(preparedInstallation.InstallationPlan);
        WriteManagedFileRemappings(preparedInstallation.UpdatePlan.Remappings);

        await using (preparedInstallation.Materialization)
        await using (preparedInstallation.ExternalMaterialization)
        {
            var screening = ScreenPlannedContent(
                preparedInstallation.UpdatePlan,
                installationRequest.AllowHiddenCharacters
            );
            if (!screening.IsSuccess)
            {
                return _console.Fail(screening.Error);
            }

            var hooks = await AuthorizeHooksAsync(
                projectDirectory,
                preparedInstallation.State,
                preparedInstallation.Configuration,
                preparedInstallation.Graph,
                preparedInstallation.Parameters,
                installationRequest.ScriptMode,
                installationRequest.SkipInstructions
            );
            if (hooks.Value is not { } authorizedHooks)
            {
                return _console.Fail(hooks.Error);
            }

            var exitCode = await ApplyUpdateAndSaveAsync(
                preparedInstallation.State,
                preparedInstallation.Configuration,
                preparedInstallation.Graph,
                preparedInstallation.InstallationPlan,
                preparedInstallation.UpdatePlan,
                projectDirectory,
                preserveExistingLock: true,
                authorizedHooks,
                onManagedFileChangesApplied,
                onUpdateApplied,
                cancellationToken
            );
            if (exitCode == 0 && preparedInstallation.SourceSelection is { } sourceSelection)
            {
                onSourceSelected?.Invoke(sourceSelection);
            }

            return exitCode;
        }
    }

    public async Task<ManifestOperationResult<PackInstallDryRunResult>> DryRunInstallAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest
    )
    {
        var preparation = await PrepareInstallationAsync(
            projectDirectory,
            installationRequest,
            ExternalSourceConsentMode.Preview
        );
        if (preparation.Value is PreparedInstall.DependencyPromotion promotion)
        {
            return ManifestOperationResult<PackInstallDryRunResult>.Success(
                new PackInstallDryRunResult(
                    promotion.SelectedRelease,
                    new PackUpdatePlan([]),
                    IsDependencyPromotion: true
                )
            );
        }

        if (preparation.Value is not PreparedPackInstallation preparedInstallation)
        {
            return ManifestOperationResult<PackInstallDryRunResult>.FailureFrom(
                preparation,
                "Unable to plan pack installation."
            );
        }

        return await PreviewPreparedInstallAsync(
            projectDirectory,
            installationRequest,
            preparedInstallation
        );
    }

    private async Task<
        ManifestOperationResult<PackInstallDryRunResult>
    > PreviewPreparedInstallAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        PreparedPackInstallation preparedInstallation
    )
    {
        installationRequest.Trace?.UpdatePlan = preparedInstallation.UpdatePlan;
        WriteManagedFileTemplateDiagnostics(preparedInstallation.InstallationPlan);

        await using (preparedInstallation.Materialization)
        await using (preparedInstallation.ExternalMaterialization)
        {
            var screening = ScreenPlannedContent(
                preparedInstallation.UpdatePlan,
                installationRequest.AllowHiddenCharacters
            );
            if (!screening.IsSuccess)
            {
                return ManifestOperationResult<PackInstallDryRunResult>.FailureFrom(
                    screening,
                    PackContentScreeningPolicy.BlockingMessage
                );
            }

            var lifecycle = await CreateDryRunLifecyclePlanAsync(
                projectDirectory,
                preparedInstallation.Configuration,
                preparedInstallation.State.Renames,
                PackLifecyclePlanner.Plan(
                    preparedInstallation.Graph,
                    preparedInstallation.State.LockFile
                ),
                preparedInstallation.Parameters,
                installationRequest.ScriptMode,
                installationRequest.SkipInstructions
            );
            if (lifecycle.Value is not { } dryRunLifecycle)
            {
                return ManifestOperationResult<PackInstallDryRunResult>.FailureFrom(
                    lifecycle,
                    "Unable to plan lifecycle hooks."
                );
            }

            var plan = preparedInstallation.UpdatePlan with
            {
                Lifecycle = dryRunLifecycle,
                ExternalSources = preparedInstallation.ExternalSources,
            };
            installationRequest.Trace?.UpdatePlan = plan;

            var preflight = await PreflightPreviewAsync(projectDirectory, preparedInstallation);
            if (!preflight.IsSuccess)
            {
                return ManifestOperationResult<PackInstallDryRunResult>.FailureFrom(
                    preflight,
                    InvalidStateMessage
                );
            }

            return ManifestOperationResult<PackInstallDryRunResult>.Success(
                new PackInstallDryRunResult(
                    preparedInstallation.SelectedRelease,
                    plan,
                    preparedInstallation.SourceSelection
                )
            );
        }
    }

    public async Task<ManifestOperationResult<bool>> IsRequestedRootInstalledAsync(
        string projectDirectory,
        PackReference packReference
    )
    {
        var savedState = await projectStateStore.LoadAsync(projectDirectory);
        if (savedState.Value is { } saved)
        {
            if (IsRequestedRoot(saved, packReference))
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            if (FindLockedPack(saved, packReference) is not null)
            {
                return ManifestOperationResult<bool>.Success(false);
            }
        }

        var loadedState = await LoadMigratedStateAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<bool>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        packReference = PackRenameMigrator.Translate(packReference, state.Renames);
        return ManifestOperationResult<bool>.Success(
            state.Configuration.Packs.Exists(pack =>
                string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
            )
        );
    }

    public async Task<ManifestOperationResult<string>> GetInstalledVersionAsync(
        string projectDirectory,
        string packId
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<string>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        var installedPack = state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, packId, StringComparison.Ordinal)
        );
        return installedPack is null
            ? ManifestOperationResult<string>.Failure(
                $"Installed pack '{packId}' is missing from the lock file."
            )
            : ManifestOperationResult<string>.Success(installedPack.Version);
    }

    public async Task<int> MoveManagedFileAsync(
        string projectDirectory,
        string sourcePath,
        string targetPath,
        bool saveRemapping = false
    )
    {
        var moveRequest = CreateManagedFileMoveRequest(projectDirectory, sourcePath, targetPath);
        if (moveRequest.Value is not { } request)
        {
            return _console.Fail(moveRequest.Error);
        }

        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return _console.Fail(loadedState.Error);
        }

        var selection = FindManagedFileMoveSelection(state.LockFile, request);
        if (selection.Value is not { } managedFiles)
        {
            return _console.Fail(selection.Error);
        }

        return await ApplyManagedFileMovesAndSaveAsync(
            projectDirectory,
            state,
            state.LockFile,
            managedFiles,
            request,
            saveRemapping
        );
    }

    private ManifestOperationResult<ManagedFileMoveRequest> CreateManagedFileMoveRequest(
        string projectDirectory,
        string sourcePath,
        string targetPath
    )
    {
        var source = ProjectPath.NormalizeProjectRelativePath(
            fileSystem,
            projectDirectory,
            sourcePath
        );
        if (source.Value is not { } normalizedSource)
        {
            return ManifestOperationResult<ManagedFileMoveRequest>.Failure(
                $"Invalid managed file source '{sourcePath}': {source.Error}"
            );
        }

        var target = ProjectPath.NormalizeProjectRelativePath(
            fileSystem,
            projectDirectory,
            targetPath
        );
        if (target.Value is not { } normalizedTarget)
        {
            return ManifestOperationResult<ManagedFileMoveRequest>.Failure(
                $"Invalid managed file target '{targetPath}': {target.Error}"
            );
        }

        return string.Equals(normalizedSource, normalizedTarget, StringComparison.Ordinal)
            ? ManifestOperationResult<ManagedFileMoveRequest>.Failure(
                "Managed file source and target must differ."
            )
            : ManifestOperationResult<ManagedFileMoveRequest>.Success(
                new ManagedFileMoveRequest(normalizedSource, normalizedTarget)
            );
    }

    private static ManifestOperationResult<ManagedFileMoveSelection> FindManagedFileMoveSelection(
        ProjectLockFile lockFile,
        ManagedFileMoveRequest request
    )
    {
        var managedFiles = lockFile
            .Packs.SelectMany(pack => pack.ManagedFiles)
            .Select(file => new ManagedMoveFile(
                file.DeclaredTargetPath,
                file.TargetPath,
                targetPath => file.TargetPath = targetPath
            ))
            .Concat(
                lockFile
                    .Links.Values.SelectMany(link => link.Files)
                    .Select(file => new ManagedMoveFile(
                        file.DeclaredTargetPath,
                        file.TargetPath,
                        targetPath => file.TargetPath = targetPath
                    ))
            )
            .ToList();
        var exactOwners = managedFiles
            .Where(file =>
                string.Equals(
                    ProjectPath.Normalize(file.TargetPath),
                    request.SourcePath,
                    StringComparison.Ordinal
                )
            )
            .ToList();
        if (exactOwners.Count > 1)
        {
            return ManifestOperationResult<ManagedFileMoveSelection>.Failure(
                $"Managed file source '{request.SourcePath}' must be owned by exactly one lock record."
            );
        }

        if (exactOwners.Count == 1)
        {
            var move = new ManagedFileMove(exactOwners[0], request.SourcePath, request.TargetPath);
            return ValidateManagedFileMoveTargets(managedFiles, [move], isDirectory: false);
        }

        var sourcePrefix = $"{request.SourcePath}/";
        var directoryMoves = managedFiles
            .Where(file =>
                ProjectPath
                    .Normalize(file.TargetPath)
                    .StartsWith(sourcePrefix, StringComparison.Ordinal)
            )
            .Select(file =>
            {
                var normalizedTarget = ProjectPath.Normalize(file.TargetPath);
                return new ManagedFileMove(
                    file,
                    normalizedTarget,
                    $"{request.TargetPath}/{normalizedTarget[sourcePrefix.Length..]}"
                );
            })
            .ToList();
        if (directoryMoves.Count == 0)
        {
            return ManifestOperationResult<ManagedFileMoveSelection>.Failure(
                $"Managed file source '{request.SourcePath}' must identify one lock record or a directory containing managed files."
            );
        }

        var directoriesContainOneAnother =
            request.TargetPath.StartsWith(sourcePrefix, StringComparison.Ordinal)
            || request.SourcePath.StartsWith($"{request.TargetPath}/", StringComparison.Ordinal);
        if (directoriesContainOneAnother)
        {
            return ManifestOperationResult<ManagedFileMoveSelection>.Failure(
                "Managed directory source and target must not contain one another."
            );
        }

        return ValidateManagedFileMoveTargets(managedFiles, directoryMoves, isDirectory: true);
    }

    private static ManifestOperationResult<ManagedFileMoveSelection> ValidateManagedFileMoveTargets(
        IReadOnlyList<ManagedMoveFile> managedFiles,
        IReadOnlyList<ManagedFileMove> moves,
        bool isDirectory
    )
    {
        var hasDuplicateTargets =
            moves.Select(move => move.TargetPath).Distinct(StringComparer.Ordinal).Count()
            != moves.Count;
        if (hasDuplicateTargets)
        {
            return ManifestOperationResult<ManagedFileMoveSelection>.Failure(
                "Managed file move produces duplicate targets."
            );
        }

        var selectedFiles = moves
            .Select(move => move.ManagedFile)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        var ownedTargets = managedFiles
            .Where(file => !selectedFiles.Contains(file))
            .Select(file => ProjectPath.Normalize(file.TargetPath))
            .ToHashSet(StringComparer.Ordinal);
        var conflict = moves.FirstOrDefault(move => ownedTargets.Contains(move.TargetPath));
        return conflict is null
            ? ManifestOperationResult<ManagedFileMoveSelection>.Success(
                new ManagedFileMoveSelection(moves, isDirectory)
            )
            : ManifestOperationResult<ManagedFileMoveSelection>.Failure(
                $"Managed file target '{conflict.TargetPath}' is already owned."
            );
    }

    private async Task<int> ApplyManagedFileMovesAndSaveAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile lockFile,
        ManagedFileMoveSelection selection,
        ManagedFileMoveRequest request,
        bool saveRemapping
    )
    {
        var createdDirectories = new List<string>();
        var movedOperations = new List<ManagedFileMoveOperation>();
        try
        {
            var operations = selection
                .Moves.Select(move => CreateManagedFileMoveOperation(projectDirectory, move))
                .ToList();
            EnsureMovePathsAreSafe(projectDirectory, operations);

            var operationError = ValidateManagedFileMoveOperations(operations);
            if (operationError is not null)
            {
                return _console.Fail(operationError);
            }

            foreach (var operation in operations.Where(operation => operation.SourceExists))
            {
                createdDirectories.AddRange(CreateTargetDirectories(operation.TargetFilePath));
                fileSystem.File.Move(operation.SourceFilePath, operation.TargetFilePath);
                movedOperations.Add(operation);
            }

            foreach (var move in selection.Moves)
            {
                move.ManagedFile.SetTargetPath(move.TargetPath);
            }

            var configuration = saveRemapping
                ? AddSavedMoveRemapping(state.Configuration, selection, request)
                : ManifestOperationResult<ProjectConfiguration>.Success(state.Configuration);
            if (configuration.Value is not { } nextConfiguration)
            {
                RestoreManagedFileMoves(movedOperations, createdDirectories);
                RestoreManagedFileMoveTargets(selection.Moves);
                return _console.Fail(configuration.Error);
            }

            var savedState = await projectStateStore.SaveAsync(
                projectDirectory,
                state with
                {
                    Configuration = nextConfiguration,
                    LockFile = lockFile,
                }
            );
            if (savedState.IsSuccess)
            {
                if (selection.IsDirectory)
                {
                    try
                    {
                        RemoveEmptyMovedDirectories(projectDirectory, request.SourcePath);
                    }
                    catch (Exception exception)
                        when (exception is IOException or UnauthorizedAccessException)
                    {
                        _console.Warning(
                            $"Unable to remove empty source directories: {exception.Message}"
                        );
                    }
                }

                return 0;
            }

            RestoreManagedFileMoves(movedOperations, createdDirectories);
            RestoreManagedFileMoveTargets(selection.Moves);
            return _console.Fail(savedState.Error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            RestoreManagedFileMoves(movedOperations, createdDirectories);
            RestoreManagedFileMoveTargets(selection.Moves);
            return _console.Fail($"Unable to move managed files: {exception.Message}");
        }
    }

    private void EnsureMovePathsAreSafe(
        string projectDirectory,
        IReadOnlyList<ManagedFileMoveOperation> operations
    )
    {
        foreach (var operation in operations)
        {
            ProjectMutationPathSecurity.EnsureNoAliases(
                fileSystem,
                projectDirectory,
                operation.SourceFilePath
            );
            ProjectMutationPathSecurity.EnsureNoAliases(
                fileSystem,
                projectDirectory,
                operation.TargetFilePath
            );
        }
    }

    private string? ValidateManagedFileMoveOperations(
        IReadOnlyList<ManagedFileMoveOperation> operations
    )
    {
        var invalidOperation = operations.FirstOrDefault(operation =>
            operation.SourceExists == fileSystem.File.Exists(operation.TargetFilePath)
        );
        if (invalidOperation is not null)
        {
            return $"Managed file move for '{invalidOperation.Move.SourcePath}' requires an existing source and missing target, or a missing source and existing target.";
        }

        return operations.Select(operation => operation.SourceExists).Distinct().Count() > 1
            ? "Managed directory move requires every file to be moved or every lock record to be rebound."
            : null;
    }

    private ManagedFileMoveOperation CreateManagedFileMoveOperation(
        string projectDirectory,
        ManagedFileMove move
    )
    {
        var sourceFilePath = fileSystem.Path.GetFullPath(move.SourcePath, projectDirectory);
        return new ManagedFileMoveOperation(
            move,
            sourceFilePath,
            fileSystem.Path.GetFullPath(move.TargetPath, projectDirectory),
            fileSystem.File.Exists(sourceFilePath)
        );
    }

    private static ManifestOperationResult<ProjectConfiguration> AddSavedMoveRemapping(
        ProjectConfiguration configuration,
        ManagedFileMoveSelection selection,
        ManagedFileMoveRequest request
    )
    {
        var remapping = configuration.Remap ?? new ProjectConfiguration.Remapping();
        var directories = new Dictionary<string, string>(
            remapping.Directories,
            StringComparer.Ordinal
        );
        var files = new Dictionary<string, string>(remapping.Files, StringComparer.Ordinal);
        if (!selection.IsDirectory)
        {
            var declaredTarget = selection.Moves[0].ManagedFile.DeclaredTargetPath;
            files[ProjectPath.Normalize(declaredTarget ?? request.SourcePath)] = request.TargetPath;
        }
        else
        {
            var declaredSource = FindDeclaredMoveDirectory(selection.Moves, request.SourcePath);
            if (declaredSource is null)
            {
                return ManifestOperationResult<ProjectConfiguration>.Failure(
                    "Managed directory remapping cannot be derived from lock-file declared targets."
                );
            }

            directories[declaredSource] = request.TargetPath;
        }

        return ManifestOperationResult<ProjectConfiguration>.Success(
            configuration with
            {
                Remap = new ProjectConfiguration.Remapping
                {
                    Directories = directories,
                    Files = files,
                },
            }
        );
    }

    private static string? FindDeclaredMoveDirectory(
        IReadOnlyList<ManagedFileMove> moves,
        string sourceDirectory
    )
    {
        var sourcePrefix = $"{sourceDirectory}/";
        var declaredDirectories = moves
            .Select(move =>
            {
                var declaredTarget = ProjectPath.Normalize(
                    move.ManagedFile.DeclaredTargetPath ?? string.Empty
                );
                var relativePath = move.SourcePath[sourcePrefix.Length..];
                var suffix = $"/{relativePath}";
                return declaredTarget.EndsWith(suffix, StringComparison.Ordinal)
                    ? declaredTarget[..^suffix.Length]
                    : null;
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return declaredDirectories.Count == 1 ? declaredDirectories[0] : null;
    }

    private void RestoreManagedFileMoves(
        IReadOnlyList<ManagedFileMoveOperation> movedOperations,
        IReadOnlyList<string> createdDirectories
    )
    {
        foreach (var operation in movedOperations.Reverse())
        {
            if (fileSystem.File.Exists(operation.TargetFilePath))
            {
                fileSystem.File.Move(operation.TargetFilePath, operation.SourceFilePath);
            }
        }

        foreach (var directory in createdDirectories.Distinct(StringComparer.Ordinal).Reverse())
        {
            var directoryIsEmpty =
                fileSystem.Directory.Exists(directory)
                && !fileSystem.Directory.EnumerateFileSystemEntries(directory).Any();
            if (directoryIsEmpty)
            {
                fileSystem.Directory.Delete(directory);
            }
        }
    }

    private static void RestoreManagedFileMoveTargets(IReadOnlyList<ManagedFileMove> moves)
    {
        foreach (var move in moves)
        {
            move.ManagedFile.SetTargetPath(move.SourcePath);
        }
    }

    private void RemoveEmptyMovedDirectories(string projectDirectory, string sourceDirectory)
    {
        var sourcePath = fileSystem.Path.GetFullPath(sourceDirectory, projectDirectory);
        ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, projectDirectory, sourcePath);
        if (!fileSystem.Directory.Exists(sourcePath))
        {
            return;
        }

        var directories = fileSystem
            .Directory.EnumerateDirectories(sourcePath, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path.Length);
        foreach (var directory in directories)
        {
            if (!fileSystem.Directory.EnumerateFileSystemEntries(directory).Any())
            {
                fileSystem.Directory.Delete(directory);
            }
        }

        if (!fileSystem.Directory.EnumerateFileSystemEntries(sourcePath).Any())
        {
            fileSystem.Directory.Delete(sourcePath);
        }
    }

    public async Task<
        ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>
    > FindUnresolvedRequiredParametersAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        bool includeOptional = false
    )
    {
        var loadedState = await LoadMigratedStateAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        var requestedPack = PackRenameMigrator.Translate(
            installationRequest.PackReference,
            state.Renames
        );
        var requestedPackIsInstalled = state.Configuration.Packs.Exists(pack =>
            string.Equals(pack.Id, requestedPack.Id, StringComparison.Ordinal)
        );
        if (requestedPackIsInstalled)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                $"Pack '{requestedPack.Id}' is already installed."
            );
        }

        var graph = await ResolveUninstalledGraphAsync(
            projectDirectory,
            state.Configuration,
            requestedPack,
            state.LockFile,
            state.EffectiveResourceLimits
        );
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.FindPromptable(
                resolvedGraph,
                state.Configuration,
                installationRequest with
                {
                    PackReference = PackRenameMigrator.Translate(requestedPack, resolvedGraph),
                },
                includeOptional
            )
            : ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                graph.Error ?? "Unable to resolve pack graph.",
                graph.ErrorKind
            );
    }

    public async Task<
        ManifestOperationResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>
    > PromptInstallParametersAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        bool includeOptional,
        PackParameterPromptCallback promptParameters
    )
    {
        var savedState = await projectStateStore.LoadAsync(projectDirectory);
        if (
            savedState.Value is { } saved
            && FindLockedDependency(saved, installationRequest.PackReference) is not null
        )
        {
            // The lock does not record previous parameter inputs. Keep the explicit inputs for
            // promotion validation and do not prompt for values that would require rendering.
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.Success(installationRequest.GetParameterValues());
        }

        var loadedState = savedState.Value is { } current
            ? await MigrateStateAsync(projectDirectory, current, trace: installationRequest.Trace)
            : savedState;
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(loadedState, "Unable to load project state.");
        }

        var requestedPack = PackRenameMigrator.Translate(
            installationRequest.PackReference,
            state.Renames
        );
        var graph = await ResolveUninstalledGraphAsync(
            projectDirectory,
            state.Configuration,
            requestedPack,
            state.LockFile,
            state.EffectiveResourceLimits
        );
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.Prompt(
                resolvedGraph,
                state.Configuration,
                installationRequest with
                {
                    PackReference = PackRenameMigrator.Translate(requestedPack, resolvedGraph),
                },
                includeOptional,
                _console.IsInteractive,
                promptParameters
            )
            : ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(graph, "Unable to resolve pack graph.", graph.ErrorKind);
    }

    private async Task<ManifestOperationResult<ResolvedPackGraph>> ResolveUninstalledGraphAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        PackReference packReference,
        ProjectLockFile lockFile,
        ResourceLimits resourceLimits
    )
    {
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            configuration,
            packReference.Id,
            packReference.Version,
            lockFile,
            resourceLimits: resourceLimits
        );
        graph = ClassifyGraph(graph, packReference.Id);
        if (graph.Value is not { } resolvedGraph)
        {
            return ManifestOperationResult<ResolvedPackGraph>.FailureFrom(
                graph,
                "Unable to resolve pack graph.",
                graph.ErrorKind
            );
        }

        var uninstalledPacks = new List<DiscoveredPack>();
        foreach (var pack in resolvedGraph.Packs)
        {
            var installedPack = lockFile.Packs.Find(lockPack =>
                string.Equals(lockPack.Id, pack.Manifest.Id, StringComparison.Ordinal)
            );
            if (installedPack is null)
            {
                uninstalledPacks.Add(pack);
                continue;
            }

            var installedVersionConflicts = !string.Equals(
                installedPack.Version,
                pack.Manifest.Version,
                StringComparison.Ordinal
            );
            if (installedVersionConflicts)
            {
                return ManifestOperationResult<ResolvedPackGraph>.Failure(
                    $"Pack '{pack.Manifest.Id}' is already installed as version '{installedPack.Version}', which conflicts with version '{pack.Manifest.Version}'.",
                    new PackPlanRejection(
                        PackPlanRejectionKind.PackVersionConflict,
                        pack.Manifest.Id
                    )
                );
            }
        }

        return ManifestOperationResult<ResolvedPackGraph>.Success(
            resolvedGraph with
            {
                Packs = uninstalledPacks,
            }
        );
    }

    /// <param name="packId">The requested pack, or null when several packs are resolved.</param>
    private static ManifestOperationResult<ResolvedPackGraph> ClassifyGraph(
        ManifestOperationResult<ResolvedPackGraph> graph,
        string? packId
    ) =>
        graph.ErrorKind switch
        {
            ManifestOperationErrorKind.PackNotFound => graph with
            {
                Rejection = new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, packId),
            },
            ManifestOperationErrorKind.PackNotDirectlyInstallable => graph with
            {
                Rejection = new PackPlanRejection(
                    PackPlanRejectionKind.PackNotDirectlyInstallable,
                    packId
                ),
            },
            _ => graph,
        };

    public async Task<int> UpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        Action<PackUpdatePlan>? onUpdateApplied = null,
        CancellationToken cancellationToken = default
    )
    {
        var preparation = await PrepareUpdateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            ExternalSourceConsentMode.Require
        );
        if (preparation.Value is not { } preparedUpdate)
        {
            return _console.Fail(preparation.Error);
        }

        WriteRenames(preparedUpdate.State.Renames);
        WriteManagedFileTemplateDiagnostics(preparedUpdate.InstallationPlan);
        WriteManagedFileRemappings(preparedUpdate.UpdatePlan.Remappings);

        await using (preparedUpdate.Materialization)
        await using (preparedUpdate.ExternalMaterialization)
        {
            var screening = ScreenPlannedContent(
                preparedUpdate.UpdatePlan,
                updateRequest.AllowHiddenCharacters
            );
            if (!screening.IsSuccess)
            {
                return _console.Fail(screening.Error);
            }

            var hooks = await AuthorizeHooksAsync(
                projectDirectory,
                preparedUpdate.State,
                preparedUpdate.Configuration,
                preparedUpdate.Graph,
                preparedUpdate.Parameters,
                updateRequest.ScriptMode,
                updateRequest.SkipInstructions
            );
            if (hooks.Value is not { } authorizedHooks)
            {
                return _console.Fail(hooks.Error);
            }

            return await ApplyUpdateAndSaveAsync(
                preparedUpdate.State,
                preparedUpdate.Configuration,
                preparedUpdate.Graph,
                preparedUpdate.InstallationPlan,
                preparedUpdate.UpdatePlan,
                projectDirectory,
                authorizedHooks: authorizedHooks,
                onUpdateApplied: onUpdateApplied,
                cancellationToken: cancellationToken
            );
        }
    }

    public async Task<
        ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>
    > FindUpdateParametersAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    )
    {
        var loadedState = await LoadMigratedStateAsync(
            projectDirectory,
            requireRegistryChecks: true,
            requestedRoots: selectedRequestedRoots
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                loadedState.Error ?? "Unable to load project state."
            );
        }

        var policy = EnforceProjectPolicy(state.Configuration, updateRequest.ScriptMode);
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                policy.Error ?? "Project policy blocked update parameter planning."
            );
        }

        var nextConfiguration = state.Configuration with { Packs = [.. selectedRequestedRoots] };
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            nextConfiguration,
            selectedRequestedRoots,
            state.LockFile,
            resourceLimits: state.EffectiveResourceLimits
        );
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.FindPromptable(
                resolvedGraph,
                nextConfiguration,
                updateRequest,
                includeOptional: true
            )
            : ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>.Failure(
                graph.Error ?? "Unable to resolve pack graph.",
                graph.ErrorKind
            );
    }

    public async Task<
        ManifestOperationResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>
    > PromptUpdateParametersAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        PackParameterPromptCallback promptParameters
    )
    {
        var loadedState = await LoadMigratedStateAsync(
            projectDirectory,
            requireRegistryChecks: true,
            requestedRoots: selectedRequestedRoots,
            trace: updateRequest.Trace
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(loadedState, "Unable to load project state.");
        }

        var policy = EnforceProjectPolicy(
            state.Configuration,
            updateRequest.ScriptMode,
            updateRequest.Trace
        );
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(policy, "Project policy blocked update parameter prompting.");
        }

        var nextConfiguration = state.Configuration with { Packs = [.. selectedRequestedRoots] };
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            nextConfiguration,
            selectedRequestedRoots,
            state.LockFile,
            resourceLimits: state.EffectiveResourceLimits
        );
        graph = ClassifyGraph(graph, null);
        return graph.Value is { } resolvedGraph
            ? PackParameterResolver.Prompt(
                resolvedGraph,
                nextConfiguration,
                updateRequest,
                includeOptional: true,
                _console.IsInteractive,
                promptParameters
            )
            : ManifestOperationResult<
                IReadOnlyDictionary<string, IReadOnlyList<string>>
            >.FailureFrom(graph, "Unable to resolve pack graph.", graph.ErrorKind);
    }

    public Task<ManifestOperationResult<PackUpdatePlan>> DryRunUpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        Func<PackUpdatePlan, bool>? savesState = null
    ) =>
        PlanUpdateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            ExternalSourceConsentMode.Preview,
            savesState
        );

    /// <summary>
    /// Plans an update to find out whether it changes anything. When the update needs a source
    /// that is not approved yet, this fails with
    /// <see cref="ManifestOperationErrorKind.ExternalSourceApprovalRequired"/> before the content
    /// of that source is fetched.
    /// </summary>
    public Task<ManifestOperationResult<PackUpdatePlan>> CheckUpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    ) =>
        PlanUpdateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            ExternalSourceConsentMode.Detect
        );

    private async Task<ManifestOperationResult<PackUpdatePlan>> PlanUpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        ExternalSourceConsentMode consentMode,
        Func<PackUpdatePlan, bool>? savesState = null
    )
    {
        var preparation = await PrepareUpdateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            consentMode
        );
        if (preparation.Value is not { } preparedUpdate)
        {
            return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                preparation,
                "Unable to plan pack update.",
                preparation.ErrorKind
            );
        }

        updateRequest.Trace?.UpdatePlan = preparedUpdate.UpdatePlan;
        WriteManagedFileTemplateDiagnostics(preparedUpdate.InstallationPlan);

        await using (preparedUpdate.Materialization)
        await using (preparedUpdate.ExternalMaterialization)
        {
            var screening = ScreenPlannedContent(
                preparedUpdate.UpdatePlan,
                updateRequest.AllowHiddenCharacters
            );
            if (!screening.IsSuccess)
            {
                return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                    screening,
                    PackContentScreeningPolicy.BlockingMessage
                );
            }

            var lifecycle = await CreateDryRunLifecyclePlanAsync(
                projectDirectory,
                preparedUpdate.Configuration,
                preparedUpdate.State.Renames,
                PackLifecyclePlanner.Plan(preparedUpdate.Graph, preparedUpdate.State.LockFile),
                preparedUpdate.Parameters,
                updateRequest.ScriptMode,
                updateRequest.SkipInstructions
            );
            if (lifecycle.Value is not { } dryRunLifecycle)
            {
                return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                    lifecycle,
                    "Unable to plan lifecycle hooks."
                );
            }

            var plan = preparedUpdate.UpdatePlan with
            {
                Lifecycle = dryRunLifecycle,
                ExternalSources = preparedUpdate.ExternalSources,
            };
            updateRequest.Trace?.UpdatePlan = plan;
            var isPreview = consentMode == ExternalSourceConsentMode.Preview;
            if (isPreview && savesState?.Invoke(plan) is not false)
            {
                var preflight = await TryPreflightUpdateAsync(
                    projectDirectory,
                    preparedUpdate.State,
                    preparedUpdate.Configuration,
                    preparedUpdate.Graph,
                    preparedUpdate.InstallationPlan,
                    plan,
                    preserveExistingLock: false
                );
                if (!preflight.IsSuccess)
                {
                    return ManifestOperationResult<PackUpdatePlan>.FailureFrom(
                        preflight,
                        InvalidStateMessage
                    );
                }
            }

            return ManifestOperationResult<PackUpdatePlan>.Success(plan);
        }
    }

    private async Task<ManifestOperationResult<PreparedInstall>> PrepareInstallationAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        ExternalSourceConsentMode consentMode
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                loadedState.Error ?? "Unable to load project state.",
                loadedState.ErrorKind
            );
        }

        installationRequest.Trace?.State = state;
        if (FindLockedDependency(state, installationRequest.PackReference) is { } lockedPack)
        {
            return await PrepareDependencyPromotionAsync(
                projectDirectory,
                state,
                lockedPack,
                installationRequest
            );
        }

        var graphPreparation = await PrepareInstallationGraphAsync(
            projectDirectory,
            state,
            installationRequest
        );
        if (graphPreparation.Value is not { } preparedGraph)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                graphPreparation,
                "Unable to materialize Git packs."
            );
        }

        await using (preparedGraph)
        {
            installationRequest = installationRequest with
            {
                PackReference = PackRenameMigrator.Translate(
                    installationRequest.PackReference,
                    preparedGraph.Materialization.Graph,
                    preparedGraph.State.Renames
                ),
            };
            var updatePlanningRequest = installationRequest with
            {
                PlanningMode = PackManagedFilePlanningMode.Update,
            };
            var sourcePreparation = await PrepareExternalSourceMaterializationAsync(
                projectDirectory,
                preparedGraph.Materialization.Graph,
                preparedGraph.Configuration,
                updatePlanningRequest,
                installationRequest.AcceptSources,
                consentMode,
                preparedGraph.State.EffectiveResourceLimits
            );
            if (sourcePreparation.Value is not { } preparedSources)
            {
                return ManifestOperationResult<PreparedInstall>.FailureFrom(
                    sourcePreparation,
                    "Unable to materialize external sources."
                );
            }

            await using (preparedSources)
            {
                return CreatePreparedInstallation(
                    projectDirectory,
                    installationRequest.PackReference,
                    updatePlanningRequest,
                    preparedGraph,
                    preparedSources
                );
            }
        }
    }

    private async Task<ManifestOperationResult<PreparedInstall>> PrepareDependencyPromotionAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack lockedPack,
        PackInstallationRequest request
    )
    {
        var evaluation = _policyEvaluator.EvaluateState(state, request.ScriptMode);
        if (evaluation.Value is not { } findings)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                evaluation,
                "Unable to evaluate project policy."
            );
        }

        request.Trace?.IsPolicyComplete = true;
        var policy = ProjectPolicyReporter.Enforce(_console, findings);
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                policy,
                "Project policy blocked dependency promotion."
            );
        }

        request.Trace?.AddPolicy(findings);
        if (
            request.PackReference.Version is { } version
            && !string.Equals(version, lockedPack.Version, StringComparison.Ordinal)
        )
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                $"Pack '{lockedPack.Id}' is already installed as a dependency at version '{lockedPack.Version}', which conflicts with version '{version}'. Run 'luna install {lockedPack.Id}' to keep the installed version, or update the packs that require it first.",
                new PackPlanRejection(PackPlanRejectionKind.PackVersionConflict, lockedPack.Id)
            );
        }

        var conflictingOption = FindPromotionOptionConflict(request, lockedPack);
        if (conflictingOption is not null)
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                $"Cannot use {conflictingOption} when promoting installed dependency '{lockedPack.Id}'. Run 'luna install {lockedPack.Id}' to keep the existing installation. Change its settings separately after promotion."
            );
        }

        var eligible = await ValidatePromotionReleaseAsync(projectDirectory, state, lockedPack);
        if (!eligible.IsSuccess)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                eligible,
                "Unable to validate the locked release.",
                eligible.ErrorKind
            );
        }

        var configuration = state.Configuration with
        {
            Packs =
            [
                .. state.Configuration.Packs,
                new ProjectConfiguration.RequestedPack
                {
                    Id = lockedPack.Id,
                    Version = request.PackReference.Version,
                    Destination = lockedPack.Destination,
                },
            ],
        };
        var nextState = state with { Configuration = configuration };
        var validation = await projectStateStore.ValidateForSaveAsync(projectDirectory, nextState);
        return validation.IsSuccess
            ? ManifestOperationResult<PreparedInstall>.Success(
                new PreparedInstall.DependencyPromotion(
                    nextState,
                    new PackReference(lockedPack.Id, lockedPack.Version)
                )
            )
            : ManifestOperationResult<PreparedInstall>.Failure(
                $"Cannot promote installed dependency '{lockedPack.Id}': {validation.Error}",
                new PackPlanRejection(PackPlanRejectionKind.InvalidState)
            ) with
            {
                ErrorKind = validation.ErrorKind,
            };
    }

    private async Task<ManifestOperationResult<bool>> ValidatePromotionReleaseAsync(
        string projectDirectory,
        ProjectState state,
        ProjectLockFile.ResolvedPack lockedPack
    )
    {
        var resolution = await graphResolver.PackCatalog.ResolveLockedAsync(
            projectDirectory,
            state.Configuration,
            lockedPack,
            resourceLimits: state.EffectiveResourceLimits,
            requireExactRelease: true
        );
        if (resolution.Value is not { } release)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Cannot promote installed dependency '{lockedPack.Id}': {resolution.Error} Restore the recorded source and release, then retry.",
                new PackPlanRejection(PackPlanRejectionKind.PackUnavailable, lockedPack.Id)
            ) with
            {
                ErrorKind = resolution.ErrorKind,
            };
        }

        return release.Manifest.DirectInstallable
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                $"Pack '{lockedPack.Id}@{lockedPack.Version}' is not directly installable (directInstallable is false). Keep using it through the pack that requires it.",
                new PackPlanRejection(
                    PackPlanRejectionKind.PackNotDirectlyInstallable,
                    lockedPack.Id
                )
            );
    }

    private static string? FindPromotionOptionConflict(
        PackInstallationRequest request,
        ProjectLockFile.ResolvedPack lockedPack
    ) =>
        request.Destination is not null
        && !string.Equals(request.Destination, lockedPack.Destination, StringComparison.Ordinal)
            ? "--destination"
        : request.TargetRemapping is { HasMappings: true } || request.SaveRemapping
            ? "--remap-directory, --remap-file, or --save-remap"
        : request.GetParameterValues().Count > 0 ? "--parameter"
        : request.PromptParameters ? "--prompt-parameters"
        : !request.UseProjectVariables ? "--no-variables"
        : request.SkippedVariables.Count > 0 ? "--skip-variable"
        : request.AdoptExisting ? "--adopt-existing"
        : null;

    private static ProjectLockFile.ResolvedPack? FindLockedPack(
        ProjectState state,
        PackReference packReference
    ) =>
        state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
        );

    private static ProjectLockFile.ResolvedPack? FindLockedDependency(
        ProjectState state,
        PackReference packReference
    ) => IsRequestedRoot(state, packReference) ? null : FindLockedPack(state, packReference);

    private static bool IsRequestedRoot(ProjectState state, PackReference packReference) =>
        state.Configuration.Packs.Exists(request =>
            string.Equals(request.Id, packReference.Id, StringComparison.Ordinal)
        );

    private static ManifestOperationResult<ProjectState> ApplyResolvedRenames(
        ProjectState state,
        IReadOnlyList<PackRename> renames
    )
    {
        var conflict = PackRenameMigrator.FindUncoveredInstall(state, renames)
            ?? PackRenameMigrator.FindLinkCollision(state, renames);
        if (conflict is not null)
        {
            return ManifestOperationResult<ProjectState>.Failure(conflict);
        }

        var renamed = PackRenameMigrator.AddRenames(state, renames);
        return ManifestOperationResult<ProjectState>.Success(
            renamed with
            {
                Configuration = PackRenameMigrator.RewriteTrust(renamed.Configuration, renames),
            }
        );
    }

    private async Task<
        ManifestOperationResult<PreparedPackGraphMaterialization>
    > PrepareInstallationGraphAsync(
        string projectDirectory,
        ProjectState savedState,
        PackInstallationRequest installationRequest
    )
    {
        var trace = installationRequest.Trace;
        var loadedState = await MigrateStateAsync(
            projectDirectory,
            savedState,
            warnUnavailable: true,
            trace: trace
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                loadedState,
                "An error occurred"
            );
        }

        var policy = EnforceProjectPolicy(
            state.Configuration,
            installationRequest.ScriptMode,
            trace
        );
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                policy,
                "Project policy blocked installation planning."
            );
        }

        var packReference = PackRenameMigrator.Translate(
            installationRequest.PackReference,
            state.Renames
        );
        if (IsRequestedRoot(state, packReference))
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' is already installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackAlreadyInstalled, packReference.Id)
            );
        }

        if (FindLockedPack(state, packReference) is not null)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' was found through a rename of an installed dependency. Run 'luna update' to apply the rename before adding it as a requested pack."
            );
        }

        var graph = await ResolveUninstalledGraphAsync(
            projectDirectory,
            state.Configuration,
            packReference,
            state.LockFile,
            state.EffectiveResourceLimits
        );
        if (graph.Value is not { } resolvedGraph)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                graph,
                "Unable to resolve pack graph."
            );
        }

        return await MaterializeInstallationGraphAsync(
            projectDirectory,
            installationRequest,
            state,
            resolvedGraph,
            PackRenameMigrator.Translate(packReference, resolvedGraph)
        );
    }

    private async Task<
        ManifestOperationResult<PreparedPackGraphMaterialization>
    > MaterializeInstallationGraphAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        ProjectState state,
        ResolvedPackGraph resolvedGraph,
        PackReference packReference
    )
    {
        if (resolvedGraph.Renames.Count > 0 && IsRequestedRoot(state, packReference))
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' is already installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackAlreadyInstalled, packReference.Id)
            );
        }

        if (FindLockedDependency(state, packReference) is not null)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                $"Pack '{packReference.Id}' is already installed as a dependency under its new ID. Run 'luna install {packReference.Id}' to promote the locked release."
            );
        }

        var renamedState = ApplyResolvedRenames(state, resolvedGraph.Renames);
        if (renamedState.Value is not { } nextState)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                renamedState.Error ?? "Unable to apply pack renames."
            );
        }

        state = nextState;
        installationRequest.Trace?.State = state;
        var nextConfiguration = state.Configuration with
        {
            Packs =
            [
                .. state.Configuration.Packs,
                new ProjectConfiguration.RequestedPack
                {
                    Destination = installationRequest.Destination,
                    Id = packReference.Id,
                    Remap = installationRequest.SaveRemapping
                        ? installationRequest.TargetRemapping?.MergeInto(null)
                        : null,
                    Version = packReference.Version,
                },
            ],
        };
        var materializationResult = await _gitPackMaterializer.MaterializeAsync(
            projectDirectory,
            resolvedGraph,
            nextConfiguration,
            state.EffectiveResourceLimits
        );
        if (materializationResult.Value is not { } materialization)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.Failure(
                materializationResult.Error ?? "Unable to materialize Git packs."
            );
        }

        return ManifestOperationResult<PreparedPackGraphMaterialization>.Success(
            new PreparedPackGraphMaterialization(state, nextConfiguration, materialization)
        );
    }

    private async Task<
        ManifestOperationResult<PreparedExternalSourceMaterialization>
    > PrepareExternalSourceMaterializationAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        PackInstallationRequest planningRequest,
        bool acceptSources,
        ExternalSourceConsentMode consentMode,
        ResourceLimits resourceLimits
    )
    {
        var selectionParameterResolution = PackParameterResolver.ResolveForSelection(
            graph,
            configuration,
            planningRequest
        );
        if (selectionParameterResolution.Value is not { } selectionParameters)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                selectionParameterResolution,
                "Unable to resolve pack parameters."
            );
        }

        var graphSelection = graph.Select(selectionParameters);
        if (graphSelection.Value is not { } selectedGraph)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                graphSelection,
                "Unable to select conditional pack references."
            );
        }

        planningRequest.Trace?.Graph = selectedGraph;

        var parameterResolution = PackParameterResolver.Resolve(
            selectedGraph,
            configuration,
            planningRequest
        );
        if (parameterResolution.Value is not { } resolvedParameters)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                parameterResolution,
                "Unable to resolve pack parameters."
            );
        }

        var externalSources = await PrepareExternalSourcesAsync(
            projectDirectory,
            selectedGraph,
            configuration,
            resolvedParameters,
            acceptSources,
            consentMode,
            planningRequest.Trace
        );
        if (externalSources.Value is not { } preparedSources)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                externalSources,
                "Unable to prepare external sources.",
                externalSources.ErrorKind
            );
        }

        var externalMaterialization = await _externalSourceMaterializer.MaterializeAsync(
            projectDirectory,
            preparedSources.Requirements,
            resourceLimits
        );
        if (externalMaterialization.Value is not { } materialization)
        {
            return ManifestOperationResult<PreparedExternalSourceMaterialization>.FailureFrom(
                externalMaterialization,
                "Unable to materialize external sources."
            );
        }

        return ManifestOperationResult<PreparedExternalSourceMaterialization>.Success(
            new PreparedExternalSourceMaterialization(
                selectedGraph,
                resolvedParameters,
                preparedSources,
                materialization
            )
        );
    }

    private ManifestOperationResult<PreparedInstall> CreatePreparedInstallation(
        string projectDirectory,
        PackReference packReference,
        PackInstallationRequest planningRequest,
        PreparedPackGraphMaterialization preparedGraph,
        PreparedExternalSourceMaterialization preparedSources
    )
    {
        var installationPlan = PlanNewPackInstallation(
            projectDirectory,
            planningRequest,
            preparedGraph,
            preparedSources
        );
        if (installationPlan.Value is not { } plan)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                installationPlan,
                "Unable to plan pack installation."
            );
        }

        var updatePlan = updatePlanner.Plan(
            projectDirectory,
            preparedGraph.State.LockFile,
            plan,
            removeUnplannedManagedFiles: false
        );
        if (updatePlan.Value is not { } plannedUpdate)
        {
            return ManifestOperationResult<PreparedInstall>.FailureFrom(
                updatePlan,
                "Unable to plan managed-file update."
            );
        }

        var selectedPack = preparedSources.Graph.Packs.SingleOrDefault(pack =>
            string.Equals(pack.Manifest.Id, packReference.Id, StringComparison.Ordinal)
        );
        if (selectedPack is null)
        {
            return ManifestOperationResult<PreparedInstall>.Failure(
                $"Resolved graph does not contain requested pack '{packReference.Id}'."
            );
        }

        var materialization = preparedGraph.TransferMaterialization();
        var externalMaterialization = preparedSources.TransferMaterialization();
        return ManifestOperationResult<PreparedInstall>.Success(
            new PreparedPackInstallation(
                preparedGraph.State,
                preparedSources.Plan.CandidateConfiguration,
                preparedSources.Graph,
                plan,
                plannedUpdate with
                {
                    Renames = preparedGraph.State.Renames,
                },
                preparedSources.Parameters,
                new PackReference(selectedPack.Manifest.Id, selectedPack.Manifest.Version),
                selectedPack.SourceSelection,
                materialization,
                externalMaterialization,
                preparedSources.Plan.Requirements
            )
        );
    }

    private ManifestOperationResult<PackInstallationPlan> PlanNewPackInstallation(
        string projectDirectory,
        PackInstallationRequest planningRequest,
        PreparedPackGraphMaterialization preparedGraph,
        PreparedExternalSourceMaterialization preparedSources
    )
    {
        var installationPlan = installationPlanner.Plan(
            projectDirectory,
            preparedSources.Graph,
            preparedGraph.State.LockFile,
            preparedSources.Plan.CandidateConfiguration,
            planningRequest,
            preparedSources.Parameters,
            preparedSources.Materialization.Roots,
            preparedGraph.State.EffectiveResourceLimits
        );
        if (installationPlan.Value is not { } plan)
        {
            return ManifestOperationResult<PackInstallationPlan>.FailureFrom(
                installationPlan,
                "Unable to plan pack installation."
            );
        }

        var collision = ManagedRootInventory.FindCrossRootCollision(
            ManagedRootInventory.FromInstallationPlan(preparedSources.Graph, plan),
            preparedGraph.State.LockFile,
            fileSystem
        );
        return collision is null
            ? ManifestOperationResult<PackInstallationPlan>.Success(plan)
            : ManifestOperationResult<PackInstallationPlan>.Failure(
                collision.Describe(),
                new PackPlanRejection(
                    PackPlanRejectionKind.OwnedTarget,
                    ProjectPath.Normalize(collision.TargetPath),
                    collision.Owner
                )
            );
    }

    private void WriteManagedFileTemplateDiagnostics(PackInstallationPlan installationPlan)
    {
        foreach (var diagnostic in installationPlan.Diagnostics)
        {
            _console.Warning(
                diagnostic.ReferencedDeclaredTarget is { } target
                    ? $"Managed file target '{target}' could not be resolved while rendering '{diagnostic.CurrentEffectiveTarget}'."
                    : $"A managed file target could not be resolved while rendering '{diagnostic.CurrentEffectiveTarget}'."
            );
        }
    }

    private void WriteManagedFileRemappings(IReadOnlyList<ManagedFileRemapping> remappings)
    {
        foreach (var remapping in remappings)
        {
            _console.Info(ManagedFileRemappingFormatter.Format(remapping));
        }
    }

    private ManifestOperationResult<bool> ScreenPlannedContent(
        PackUpdatePlan updatePlan,
        bool allowHiddenCharacters
    )
    {
        var scans = updatePlan
            .Actions.Where(action =>
                action.ResultingContents is not null && action is not SkipManagedFileUpdateAction
            )
            .GroupBy(action => action.TargetPathRelativeToProject, StringComparer.Ordinal)
            .Select(group => group.Last())
            .Select(action =>
                action.ResultingContents is { } contents
                    ? PackContentScanner.Scan(action.TargetPathRelativeToProject, contents)
                    : new PackContentScanResult([], 0, false)
            )
            .ToList();
        var findings = scans.SelectMany(scan => scan.Findings);
        foreach (var finding in findings)
        {
            _console.Warning(PackContentDiagnosticFormatter.Format(finding));
        }

        var omittedFindingCount = scans.Sum(scan => scan.OmittedFindingCount);
        if (omittedFindingCount > 0)
        {
            _console.Warning(PackContentDiagnosticFormatter.FormatOmitted(omittedFindingCount));
        }

        return PackContentScreeningPolicy.Blocks(
            scans.Any(scan => scan.HasHighConfidenceFinding),
            allowHiddenCharacters
        )
            ? ManifestOperationResult<bool>.Failure(
                PackContentScreeningPolicy.BlockingMessage,
                new PackPlanRejection(
                    PackPlanRejectionKind.HiddenCharacters,
                    scans
                        .SelectMany(scan => scan.Findings)
                        .FirstOrDefault(finding =>
                            finding.Severity == PackContentFindingSeverity.HighConfidence
                        )
                        ?.Path
                )
            )
            : ManifestOperationResult<bool>.Success(true);
    }

    private async Task<ManifestOperationResult<PreparedPackUpdate>> PrepareUpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        ExternalSourceConsentMode consentMode
    )
    {
        var graphPreparation = await PrepareUpdateGraphAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest
        );
        if (graphPreparation.Value is not { } preparedGraph)
        {
            return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                graphPreparation,
                "Unable to materialize Git packs."
            );
        }

        await using (preparedGraph)
        {
            var updatePlanningRequest = updateRequest with
            {
                PlanningMode = PackManagedFilePlanningMode.Update,
            };
            var sourcePreparation = await PrepareExternalSourceMaterializationAsync(
                projectDirectory,
                preparedGraph.Materialization.Graph,
                preparedGraph.Configuration,
                updatePlanningRequest,
                updateRequest.AcceptSources,
                consentMode,
                preparedGraph.State.EffectiveResourceLimits
            );
            if (sourcePreparation.Value is not { } preparedSources)
            {
                return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                    sourcePreparation,
                    "Unable to materialize external sources.",
                    sourcePreparation.ErrorKind
                );
            }

            await using (preparedSources)
            {
                return CreatePreparedUpdate(
                    projectDirectory,
                    updatePlanningRequest,
                    preparedGraph,
                    preparedSources
                );
            }
        }
    }

    private async Task<ManifestOperationResult<ProjectState>> LoadUpdateStateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    )
    {
        var loadedState = await LoadMigratedStateAsync(
            projectDirectory,
            requireRegistryChecks: true,
            requestedRoots: selectedRequestedRoots,
            trace: updateRequest.Trace
        );
        if (loadedState.Value is not { } state)
        {
            return loadedState;
        }

        var policy = EnforceProjectPolicy(
            state.Configuration,
            updateRequest.ScriptMode,
            updateRequest.Trace
        );
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<ProjectState>.FailureFrom(
                policy,
                "Project policy blocked update planning."
            );
        }

        var driftValidation = ExternalSourceDriftValidator.Validate(state);
        if (!driftValidation.IsSuccess)
        {
            return ManifestOperationResult<ProjectState>.FailureFrom(
                driftValidation,
                "External source configuration drift was detected."
            );
        }

        return loadedState;
    }

    private async Task<
        ManifestOperationResult<PreparedPackGraphMaterialization>
    > PrepareUpdateGraphAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    )
    {
        var loadedState = await LoadUpdateStateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest
        );
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                loadedState,
                "Unable to load project state."
            );
        }

        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            state.Configuration,
            selectedRequestedRoots,
            state.LockFile,
            resourceLimits: state.EffectiveResourceLimits
        );
        graph = ClassifyGraph(graph, null);
        if (graph.Value is not { } resolvedGraph)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                graph,
                "Unable to resolve pack graph."
            );
        }

        var renamedState = ApplyResolvedRenames(state, resolvedGraph.Renames);
        if (renamedState.Value is not { } nextState)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                renamedState,
                "Unable to apply pack renames."
            );
        }

        state = nextState;
        updateRequest.Trace?.State = state;
        var nextConfiguration = state.Configuration with
        {
            Packs = PackRenameMigrator.TranslateRoots(selectedRequestedRoots, resolvedGraph),
        };

        var materializationResult = await _gitPackMaterializer.MaterializeAsync(
            projectDirectory,
            resolvedGraph,
            nextConfiguration,
            state.EffectiveResourceLimits
        );
        if (materializationResult.Value is not { } materialization)
        {
            return ManifestOperationResult<PreparedPackGraphMaterialization>.FailureFrom(
                materializationResult,
                "Unable to materialize Git packs."
            );
        }

        return ManifestOperationResult<PreparedPackGraphMaterialization>.Success(
            new PreparedPackGraphMaterialization(state, nextConfiguration, materialization)
        );
    }

    private ManifestOperationResult<PreparedPackUpdate> CreatePreparedUpdate(
        string projectDirectory,
        PackInstallationRequest planningRequest,
        PreparedPackGraphMaterialization preparedGraph,
        PreparedExternalSourceMaterialization preparedSources
    )
    {
        var installationPlan = installationPlanner.Plan(
            projectDirectory,
            preparedSources.Graph,
            preparedGraph.State.LockFile,
            preparedSources.Plan.CandidateConfiguration,
            planningRequest,
            preparedSources.Parameters,
            preparedSources.Materialization.Roots,
            preparedGraph.State.EffectiveResourceLimits
        );
        if (installationPlan.Value is not { } plan)
        {
            return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                installationPlan,
                "Unable to plan pack installation."
            );
        }

        var updatePlan = updatePlanner.Plan(
            projectDirectory,
            preparedGraph.State.LockFile,
            plan,
            removeModified: planningRequest.RemoveModified
        );
        if (updatePlan.Value is not { } plannedUpdate)
        {
            return ManifestOperationResult<PreparedPackUpdate>.FailureFrom(
                updatePlan,
                "Unable to plan managed-file update."
            );
        }

        var materialization = preparedGraph.TransferMaterialization();
        var externalMaterialization = preparedSources.TransferMaterialization();
        return ManifestOperationResult<PreparedPackUpdate>.Success(
            new PreparedPackUpdate(
                preparedGraph.State,
                preparedSources.Plan.CandidateConfiguration,
                preparedSources.Graph,
                plan,
                plannedUpdate with
                {
                    Renames = preparedGraph.State.Renames,
                },
                preparedSources.Parameters,
                materialization,
                externalMaterialization,
                preparedSources.Plan.Requirements
            )
        );
    }

    private async Task<
        ManifestOperationResult<ApprovedExternalSourcePlan>
    > PrepareExternalSourcesAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        ResolvedPackParameters parameters,
        bool acceptSources,
        ExternalSourceConsentMode consentMode,
        PackPlanTrace? trace
    )
    {
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources = null;
        if (_sourceIgnoreService is not null)
        {
            var ignoreContext = await _sourceIgnoreService.LoadAsync(projectDirectory);
            if (ignoreContext.Value is not { } context)
            {
                return ManifestOperationResult<ApprovedExternalSourcePlan>.FailureFrom(
                    ignoreContext,
                    "Unable to load local source ignore settings."
                );
            }

            ignoredSources = context.IgnoredSources;
        }

        var requirements = await _externalSourceRequirementPlanner.PlanAsync(
            projectDirectory,
            graph,
            configuration,
            parameters,
            ignoredSources: ignoredSources
        );
        if (requirements.Value is not { } plan)
        {
            return ManifestOperationResult<ApprovedExternalSourcePlan>.FailureFrom(
                requirements,
                "Unable to plan external sources."
            );
        }

        trace?.ExternalSources = plan;
        var externalPolicy = EnforceMissingExternalSourcePolicy(configuration, plan, trace);
        if (!externalPolicy.IsSuccess)
        {
            return ManifestOperationResult<ApprovedExternalSourcePlan>.FailureFrom(
                externalPolicy,
                "Project policy blocked external source planning."
            );
        }

        return consentMode switch
        {
            ExternalSourceConsentMode.Preview => ExternalSourceConsentCoordinator.Preview(
                plan,
                configuration
            ),
            ExternalSourceConsentMode.Detect => ExternalSourceConsentCoordinator.Detect(
                plan,
                configuration
            ),
            _ => await _externalSourceConsentCoordinator.ApproveAsync(
                plan,
                configuration,
                acceptSources
            ),
        };
    }

    private ManifestOperationResult<bool> EnforceProjectPolicy(
        ProjectConfiguration configuration,
        ScriptExecutionMode? scriptMode,
        PackPlanTrace? trace = null
    )
    {
        var evaluation = _policyEvaluator.EvaluateConfiguration(configuration, scriptMode);
        if (evaluation.Value is not { } policyEvaluation)
        {
            return ManifestOperationResult<bool>.Failure(
                evaluation.Error ?? "Unable to evaluate project policy."
            );
        }

        trace?.AddPolicy(policyEvaluation);
        return ProjectPolicyReporter.Enforce(_console, policyEvaluation);
    }

    private ManifestOperationResult<bool> EnforceMissingExternalSourcePolicy(
        ProjectConfiguration configuration,
        ExternalSourceRequirementPlan plan,
        PackPlanTrace? trace
    )
    {
        var evaluations = new List<ProjectPolicyEvaluation>();
        foreach (var group in plan.Groups.Where(group => !group.IsExisting))
        {
            var evaluation = _policyEvaluator.EvaluateSource(
                configuration,
                group.Source,
                $"external source {group.WorkspaceSourceName}",
                group.Fingerprint.Ref
            );
            if (evaluation.Value is not { } policyEvaluation)
            {
                return ManifestOperationResult<bool>.Failure(
                    evaluation.Error ?? "Unable to evaluate external source policy."
                );
            }

            evaluations.Add(policyEvaluation);
        }

        var combined = ProjectPolicyEvaluation.Combine([.. evaluations]);
        trace?.AddPolicy(combined);
        trace?.IsPolicyComplete = true;
        return ProjectPolicyReporter.Enforce(_console, combined);
    }

    public async Task<int> UninstallAsync(
        string projectDirectory,
        PackInstallationRequest hookRequest,
        Action<TimeSpan>? onManagedFileChangesApplied = null,
        CancellationToken cancellationToken = default
    )
    {
        _console.Info($"Uninstalling pack '{hookRequest.PackReference.Id}'.");
        var preparation = await PrepareUninstallAsync(
            projectDirectory,
            hookRequest,
            isPreview: false
        );
        if (preparation.Value is not { } prepared)
        {
            return _console.Fail(preparation.Error);
        }

        await using var materialization = prepared.Materialization;
        AuthorizedLifecycleHooks? authorizedHooks = null;
        if (prepared.Hooks is { } hookPlan)
        {
            var hooks = await AuthorizeLifecyclePlanAsync(
                projectDirectory,
                prepared.State.Configuration,
                prepared.State.Renames,
                hookPlan.Lifecycle,
                hookPlan.Parameters,
                hookRequest.ScriptMode,
                hookRequest.SkipInstructions
            );
            if (hooks.Value is null)
            {
                return _console.Fail(hooks.Error);
            }

            authorizedHooks = hooks.Value;
        }

        var exitCode = await DeleteAndSaveAsync(
            prepared.State,
            prepared.Plan.NextState,
            [.. prepared.Plan.Files.Where(file => file.Kind is not null)],
            projectDirectory,
            authorizedHooks,
            onManagedFileChangesApplied,
            cancellationToken
        );
        if (exitCode == 0)
        {
            await CarryRenamedTrustAsync(projectDirectory, prepared.State.Renames);
            foreach (var sourceName in prepared.Plan.UnusedExternalSources)
            {
                _console.Info(
                    $"External source '{sourceName}' has no remaining consumers. Remove it with 'luna sources rm {sourceName}'."
                );
            }
        }

        return exitCode;
    }

    public async Task<ManifestOperationResult<PackUninstallPlan>> DryRunUninstallAsync(
        string projectDirectory,
        PackInstallationRequest hookRequest
    )
    {
        var preparation = await PrepareUninstallAsync(
            projectDirectory,
            hookRequest,
            isPreview: true
        );
        if (preparation.Value is not { } prepared)
        {
            return ManifestOperationResult<PackUninstallPlan>.FailureFrom(
                preparation,
                "Unable to plan pack removal."
            );
        }

        await using var materialization = prepared.Materialization;
        if (FindUnsafeRemovalPath(projectDirectory, prepared.Plan) is { } unsafePathError)
        {
            return ManifestOperationResult<PackUninstallPlan>.Failure(unsafePathError);
        }

        var validation = await projectStateStore.ValidateForSaveAllowingUnavailableSourcesAsync(
            projectDirectory,
            prepared.Plan.NextState
        );
        if (!validation.IsSuccess)
        {
            return ManifestOperationResult<PackUninstallPlan>.Failure(
                validation.Error ?? InvalidStateMessage,
                new PackPlanRejection(PackPlanRejectionKind.InvalidState)
            );
        }

        if (prepared.Hooks is not { } hookPlan)
        {
            return ManifestOperationResult<PackUninstallPlan>.Success(prepared.Plan);
        }

        var lifecycle = await CreateDryRunLifecyclePlanAsync(
            projectDirectory,
            prepared.State.Configuration,
            prepared.State.Renames,
            hookPlan.Lifecycle,
            hookPlan.Parameters,
            hookRequest.ScriptMode,
            hookRequest.SkipInstructions
        );
        return lifecycle.Value is { } dryRunLifecycle
            ? ManifestOperationResult<PackUninstallPlan>.Success(
                prepared.Plan with
                {
                    Lifecycle = dryRunLifecycle,
                }
            )
            : ManifestOperationResult<PackUninstallPlan>.FailureFrom(
                lifecycle,
                "Unable to plan lifecycle hooks."
            );
    }

    /// <summary>
    /// Repeats the path check that the removal makes for each file, so that a preview does not
    /// promise a removal that the command refuses.
    /// </summary>
    private string? FindUnsafeRemovalPath(string projectDirectory, PackUninstallPlan plan)
    {
        try
        {
            foreach (var file in plan.Files.Where(file => file.Kind is not null))
            {
                ProjectMutationPathSecurity.EnsureNoAliases(
                    fileSystem,
                    projectDirectory,
                    fileSystem.Path.GetFullPath(file.ManagedFile.TargetPath, projectDirectory)
                );
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return $"Unable to uninstall pack: {exception.Message}";
        }
    }

    private async Task<ManifestOperationResult<PreparedPackUninstall>> PrepareUninstallAsync(
        string projectDirectory,
        PackInstallationRequest hookRequest,
        bool isPreview
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                loadedState,
                "Unable to load project state."
            );
        }

        // Uninstalling must stay possible when a rename cannot be applied.
        var migration = AreSourcesAllowed(state)
            ? await _renameMigrator.MigrateAsync(
                projectDirectory,
                state,
                requireRegistryChecks: false
            )
            : loadedState;
        if (migration.Value is { } migratedState)
        {
            state = migratedState;
            if (!isPreview)
            {
                WriteRenames(state.Renames);
            }
        }
        else
        {
            _console.Warning(migration.Error ?? "Unable to apply pack renames.");
        }

        var packReference = PackRenameMigrator.Translate(hookRequest.PackReference, state.Renames);
        hookRequest.Trace?.State = state;
        var policy = EnforceProjectPolicy(
            state.Configuration,
            hookRequest.ScriptMode,
            hookRequest.Trace
        );
        hookRequest.Trace?.IsPolicyComplete = true;
        if (!policy.IsSuccess)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                policy,
                "Project policy blocked the uninstall."
            );
        }

        var rootRequest = ValidateUninstallRequest(state, packReference);
        if (rootRequest.Value is not { } requestedRoot)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                rootRequest,
                $"Pack '{packReference.Id}' is not installed."
            );
        }

        var planning = _uninstallPlanner.Plan(
            projectDirectory,
            state,
            requestedRoot,
            inspectRetainedFiles: isPreview,
            hookRequest.Trace
        );
        return planning.Value is { } plan
            ? await PrepareUninstallHooksAsync(
                projectDirectory,
                state,
                hookRequest with
                {
                    PackReference = packReference,
                },
                plan
            )
            : ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                planning,
                "Unable to plan pack removal."
            );
    }

    private async Task<ManifestOperationResult<PreparedPackUninstall>> PrepareUninstallHooksAsync(
        string projectDirectory,
        ProjectState state,
        PackInstallationRequest hookRequest,
        PackUninstallPlan plan
    )
    {
        var materialization = await TryMaterializeUninstallGraphAsync(
            projectDirectory,
            state,
            plan.RequestedRoot
        );
        if (!materialization.IsSuccess)
        {
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                materialization,
                "Unable to securely materialize uninstall hooks."
            );
        }

        if (materialization.Value is not { } snapshot)
        {
            return ManifestOperationResult<PreparedPackUninstall>.Success(
                new PreparedPackUninstall(
                    state,
                    plan with
                    {
                        AreHooksUnavailable = true,
                    },
                    null,
                    null
                )
            );
        }

        var lifecyclePlan = PackLifecyclePlanner.PlanRemoval(
            snapshot.Graph,
            state.LockFile,
            plan.RemovedPacks.Select(pack => pack.Id).ToHashSet(StringComparer.Ordinal)
        );
        if (!HasUninstallHooks(lifecyclePlan))
        {
            return ManifestOperationResult<PreparedPackUninstall>.Success(
                new PreparedPackUninstall(state, plan, null, snapshot)
            );
        }

        var parameters = ResolveUninstallHookParameters(
            snapshot.Graph,
            state.Configuration,
            hookRequest,
            lifecyclePlan
        );
        if (parameters.Value is not { } resolvedParameters)
        {
            await snapshot.DisposeAsync();
            return ManifestOperationResult<PreparedPackUninstall>.FailureFrom(
                parameters,
                "Unable to resolve uninstall hook parameters."
            );
        }

        return ManifestOperationResult<PreparedPackUninstall>.Success(
            new PreparedPackUninstall(
                state,
                plan,
                new PreparedPackUninstall.HookPlan(lifecyclePlan, resolvedParameters),
                snapshot
            )
        );
    }

    private static bool HasUninstallHooks(PackLifecyclePlan plan) =>
        plan.Changes.Any(change =>
            change.IncomingPack?.Manifest.Hooks is { } hooks
            && (hooks.PreUninstall is { Count: > 0 } || hooks.PostUninstall is { Count: > 0 })
        );

    private static ManifestOperationResult<ResolvedPackParameters> ResolveUninstallHookParameters(
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        PackInstallationRequest hookRequest,
        PackLifecyclePlan plan
    )
    {
        var requiresParameters = plan.Changes.Any(change =>
            change.IncomingPack?.Manifest.Hooks is { } hooks
            && new[] { hooks.PreUninstall, hooks.PostUninstall }
                .SelectMany(declarations => declarations ?? [])
                .Any(hook =>
                    hook.Templating == true
                    || hook.Arguments.Any(argument =>
                        argument.Contains("{{", StringComparison.Ordinal)
                    )
                )
        );
        return requiresParameters
            ? PackParameterResolver.Resolve(graph, configuration, hookRequest)
            : ManifestOperationResult<ResolvedPackParameters>.Success(
                new ResolvedPackParameters(
                    new Dictionary<string, PackParameterDefinition>(StringComparer.Ordinal),
                    new Dictionary<string, ResolvedPackParameterValue>(StringComparer.Ordinal)
                )
            );
    }

    private async Task<
        ManifestOperationResult<GitPackMaterialization?>
    > TryMaterializeUninstallGraphAsync(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration.RequestedPack requestedRoot
    )
    {
        var installedRoot = state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, requestedRoot.Id, StringComparison.Ordinal)
        );
        var graph = await graphResolver.ResolveAsync(
            projectDirectory,
            state.Configuration,
            requestedRoot.Id,
            installedRoot?.Version ?? requestedRoot.Version,
            state.LockFile,
            resolveLockedRootPacks: true,
            resourceLimits: state.EffectiveResourceLimits
        );
        if (graph.Value is not { } resolvedGraph)
        {
            if (graph.ErrorKind == ManifestOperationErrorKind.ResourceLimitExceeded)
            {
                return ManifestOperationResult<GitPackMaterialization?>.Failure(
                    graph.Error ?? "Unable to resolve uninstall resource budget.",
                    graph.ErrorKind
                );
            }

            WarnUninstallHooksUnavailable(requestedRoot.Id, graph.Error);
            return ManifestOperationResult<GitPackMaterialization?>.Success(null);
        }

        var materialization = await _gitPackMaterializer.MaterializeAsync(
            projectDirectory,
            resolvedGraph,
            state.Configuration,
            state.EffectiveResourceLimits
        );
        if (materialization.Value is not { } snapshot)
        {
            if (
                materialization.ErrorKind
                is ManifestOperationErrorKind.ResourceLimitExceeded
                    or ManifestOperationErrorKind.SourceIntegrityMismatch
            )
            {
                return ManifestOperationResult<GitPackMaterialization?>.Failure(
                    materialization.Error ?? "Unable to securely materialize uninstall hooks.",
                    materialization.ErrorKind
                );
            }

            WarnUninstallHooksUnavailable(requestedRoot.Id, materialization.Error);
            return ManifestOperationResult<GitPackMaterialization?>.Success(null);
        }

        return ManifestOperationResult<GitPackMaterialization?>.Success(snapshot);
    }

    private void WarnUninstallHooksUnavailable(string packId, string? reason)
    {
        _console.Warning(
            $"Uninstall hooks for pack '{packId}' are unavailable; continuing without them. {reason ?? "The configured source could not be loaded."}"
        );
        _console.Info(string.Empty);
    }

    private static ManifestOperationResult<ProjectConfiguration.RequestedPack> ValidateUninstallRequest(
        ProjectState state,
        PackReference packReference
    )
    {
        var rootRequest = state.Configuration.Packs.Find(request =>
            string.Equals(request.Id, packReference.Id, StringComparison.Ordinal)
        );
        if (rootRequest is null)
        {
            return ManifestOperationResult<ProjectConfiguration.RequestedPack>.Failure(
                $"Pack '{packReference.Id}' is not installed.",
                new PackPlanRejection(PackPlanRejectionKind.PackNotInstalled, packReference.Id)
            );
        }

        var installedPack = state.LockFile.Packs.Find(pack =>
            string.Equals(pack.Id, packReference.Id, StringComparison.Ordinal)
        );
        return
            packReference.Version is null
            || string.Equals(
                installedPack?.Version,
                packReference.Version,
                StringComparison.Ordinal
            )
            ? ManifestOperationResult<ProjectConfiguration.RequestedPack>.Success(rootRequest)
            : ManifestOperationResult<ProjectConfiguration.RequestedPack>.Failure(
                $"Installed pack '{packReference.Id}' is not version '{packReference.Version}'.",
                new PackPlanRejection(PackPlanRejectionKind.PackVersionConflict, packReference.Id)
            );
    }

    private ManifestOperationResult<PackUpdateTransaction.Rollback> ApplyManagedUpdate(
        string projectDirectory,
        PackUpdatePlan updatePlan,
        Action<TimeSpan>? onManagedFileChangesApplied,
        Action<PackUpdatePlan>? onUpdateApplied
    )
    {
        var mutationStartedAt = Stopwatch.GetTimestamp();
        var appliedUpdate = updateTransaction.Apply(projectDirectory, updatePlan);
        if (appliedUpdate.Value is not { } rollback)
        {
            return ManifestOperationResult<PackUpdateTransaction.Rollback>.Failure(
                appliedUpdate.Error ?? "Unable to apply pack update."
            );
        }

        onManagedFileChangesApplied?.Invoke(Stopwatch.GetElapsedTime(mutationStartedAt));
        onUpdateApplied?.Invoke(updatePlan);
        return ManifestOperationResult<PackUpdateTransaction.Rollback>.Success(rollback);
    }

    private async Task<int> ApplyUpdateAndSaveAsync(
        ProjectState state,
        ProjectConfiguration nextConfiguration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        PackUpdatePlan updatePlan,
        string projectDirectory,
        bool preserveExistingLock = false,
        AuthorizedLifecycleHooks? authorizedHooks = null,
        Action<TimeSpan>? onManagedFileChangesApplied = null,
        Action<PackUpdatePlan>? onUpdateApplied = null,
        CancellationToken cancellationToken = default
    )
    {
        var updatePreflight = await TryPreflightUpdateAsync(
            projectDirectory,
            state,
            nextConfiguration,
            graph,
            installationPlan,
            updatePlan,
            preserveExistingLock
        );
        if (!updatePreflight.IsSuccess)
        {
            return _console.Fail(updatePreflight.Error);
        }

        var preMutation = await PreparePreMutationAsync(
            projectDirectory,
            nextConfiguration,
            authorizedHooks,
            cancellationToken
        );
        if (preMutation.Value is not { } manifestSnapshot)
        {
            return _console.Fail(preMutation.Error);
        }

        var appliedUpdate = ApplyManagedUpdate(
            projectDirectory,
            updatePlan,
            onManagedFileChangesApplied,
            onUpdateApplied
        );
        if (appliedUpdate.Value is not { } rollback)
        {
            return _console.FailLines(appliedUpdate.Error);
        }

        var isCheckpointPersisted = false;
        var isPersisted = false;
        string? operationError;
        PackUpdateRollbackResult rollbackResult;
        try
        {
            (operationError, isCheckpointPersisted, isPersisted) = await CompleteUpdateAsync(
                state,
                nextConfiguration,
                graph,
                installationPlan,
                updatePlan,
                projectDirectory,
                preserveExistingLock,
                authorizedHooks,
                cancellationToken
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            operationError = $"Unable to update pack: {exception.Message}";
        }
        finally
        {
            rollbackResult = await RestoreFailedUpdateAsync(
                projectDirectory,
                state,
                isCheckpointPersisted,
                isPersisted,
                manifestSnapshot,
                rollback
            );
        }

        if (operationError is null)
        {
            await CarryRenamedTrustAsync(projectDirectory, state.Renames);
        }

        return ReportUpdateCompletion(operationError, rollbackResult, updatePlan);
    }

    private int ReportUpdateCompletion(
        string? operationError,
        PackUpdateRollbackResult rollbackResult,
        PackUpdatePlan updatePlan
    )
    {
        if (operationError is not null)
        {
            return _console.FailLines(
                PackUpdateRollbackFormatter.Format(operationError, rollbackResult)
            );
        }

        WritePreservedTargetWarnings(updatePlan);
        return 0;
    }

    private async Task<PackUpdateRollbackResult> RestoreFailedUpdateAsync(
        string projectDirectory,
        ProjectState state,
        bool isCheckpointPersisted,
        bool isPersisted,
        ManifestSnapshot manifestSnapshot,
        PackUpdateTransaction.Rollback rollback
    )
    {
        if (isPersisted)
        {
            return new PackUpdateRollbackResult([]);
        }

        if (isCheckpointPersisted)
        {
            var restoredState = await projectStateStore.SaveAsync(
                projectDirectory,
                state.BeforeRenames ?? state
            );
            if (!restoredState.IsSuccess)
            {
                _console.Error(
                    restoredState.Error
                        ?? "Unable to restore project state after lifecycle failure."
                );
            }
        }

        RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
        return rollback.TryRestore();
    }

    private void WritePreservedTargetWarnings(PackUpdatePlan updatePlan)
    {
        foreach (var action in updatePlan.Actions.OfType<PreserveManagedFileUpdateAction>())
        {
            _console.Warning(
                $"Preserved locally modified target '{action.TargetPathRelativeToProject}'; it is no longer managed by LunaPack."
            );
        }
    }

    private async Task<ManifestOperationResult<ManifestSnapshot>> PreparePreMutationAsync(
        string projectDirectory,
        ProjectConfiguration nextConfiguration,
        AuthorizedLifecycleHooks? authorizedHooks,
        CancellationToken cancellationToken
    )
    {
        var manifestSnapshot = CreateManifestSnapshot(projectDirectory);
        var execution = await ExecuteHooksAsync(
            projectDirectory,
            nextConfiguration,
            authorizedHooks?.PreMutation ?? [],
            manifestSnapshot,
            authorizedHooks?.ScriptsSkipped is true,
            cancellationToken
        );
        if (execution.IsSuccess)
        {
            return ManifestOperationResult<ManifestSnapshot>.Success(manifestSnapshot);
        }

        RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
        return ManifestOperationResult<ManifestSnapshot>.Failure(
            execution.Error ?? "Unable to execute pre-mutation lifecycle hooks."
        );
    }

    private async Task<ManifestOperationResult<bool>> TryPreflightUpdateAsync(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration nextConfiguration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        PackUpdatePlan updatePlan,
        bool preserveExistingLock
    )
    {
        var preflight = await PreflightUpdateAsync(
            projectDirectory,
            state,
            nextConfiguration,
            graph,
            installationPlan,
            updatePlan,
            preserveExistingLock
        );
        return preflight.IsSuccess
            ? ManifestOperationResult<bool>.Success(true)
            : ManifestOperationResult<bool>.Failure(
                preflight.Error ?? InvalidStateMessage,
                preflight.ErrorKind
            ) with
            {
                Rejection = new PackPlanRejection(PackPlanRejectionKind.InvalidState),
            };
    }

    private Task<ManifestOperationResult<bool>> PreflightPreviewAsync(
        string projectDirectory,
        PreparedPackInstallation installation
    ) =>
        TryPreflightUpdateAsync(
            projectDirectory,
            installation.State,
            installation.Configuration,
            installation.Graph,
            installation.InstallationPlan,
            installation.UpdatePlan,
            preserveExistingLock: true
        );

    private async Task<ManifestOperationResult<ProjectState>> PreflightUpdateAsync(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration nextConfiguration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        PackUpdatePlan updatePlan,
        bool preserveExistingLock
    )
    {
        var resultingContents = CreateResultingContents(projectDirectory, updatePlan);
        var updatedLockFile = CreateLockFile(
            nextConfiguration,
            graph,
            installationPlan,
            state.LockFile,
            resultingContents
        );
        var mergedLockFile = preserveExistingLock
            ? MergeLockFiles(state.LockFile, updatedLockFile)
            : ManifestOperationResult<ProjectLockFile>.Success(updatedLockFile);
        if (mergedLockFile.Value is not { } nextLockFile)
        {
            return ManifestOperationResult<ProjectState>.Failure(
                mergedLockFile.Error ?? "Unable to create the resulting lock file.",
                mergedLockFile.ErrorKind
            );
        }

        foreach (var (targetPath, contents) in resultingContents)
        {
            UpdateManagedFileHash(nextLockFile, targetPath, contents);
        }

        var plannedState = state with
        {
            Configuration = nextConfiguration,
            LockFile = nextLockFile,
        };
        var validation = await projectStateStore.ValidateForSaveAsync(
            projectDirectory,
            plannedState
        );
        return validation.IsSuccess
            ? ManifestOperationResult<ProjectState>.Success(plannedState)
            : ManifestOperationResult<ProjectState>.Failure(
                validation.Error ?? InvalidStateMessage,
                validation.ErrorKind
            );
    }

    private async Task<(
        string? Error,
        bool IsCheckpointPersisted,
        bool IsPersisted
    )> CompleteUpdateAsync(
        ProjectState state,
        ProjectConfiguration nextConfiguration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        PackUpdatePlan updatePlan,
        string projectDirectory,
        bool preserveExistingLock,
        AuthorizedLifecycleHooks? authorizedHooks,
        CancellationToken cancellationToken
    )
    {
        var resultingContents = CreateResultingContents(projectDirectory, updatePlan);
        var updatedLockFile = CreateLockFile(
            nextConfiguration,
            graph,
            installationPlan,
            state.LockFile,
            resultingContents
        );
        var mergedLockFile = preserveExistingLock
            ? MergeLockFiles(state.LockFile, updatedLockFile)
            : ManifestOperationResult<ProjectLockFile>.Success(updatedLockFile);
        if (mergedLockFile.Value is not { } nextLockFile)
        {
            return (mergedLockFile.Error ?? "Unable to merge project lock state.", false, false);
        }

        foreach (var (targetPath, contents) in resultingContents)
        {
            UpdateManagedFileHash(nextLockFile, targetPath, contents);
        }

        var nextState = state with { Configuration = nextConfiguration, LockFile = nextLockFile };
        var checkpoint = await projectStateStore.SaveAsync(projectDirectory, nextState);
        if (!checkpoint.IsSuccess)
        {
            return (checkpoint.Error ?? "Unable to checkpoint project state.", false, false);
        }

        var postExecution = await ExecuteHooksAsync(
            projectDirectory,
            nextConfiguration,
            authorizedHooks?.PostMutation ?? [],
            CreateManifestSnapshot(projectDirectory),
            authorizedHooks?.ScriptsSkipped is true,
            cancellationToken
        );
        if (!postExecution.IsSuccess)
        {
            return (
                postExecution.Error ?? "Unable to complete post-mutation lifecycle hooks.",
                true,
                false
            );
        }

        var savedState = await projectStateStore.SaveAsync(projectDirectory, nextState);
        return savedState.IsSuccess
            ? (null, true, true)
            : (savedState.Error ?? "Unable to save project state.", true, false);
    }

    private async Task<ManifestOperationResult<AuthorizedLifecycleHooks>> AuthorizeHooksAsync(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration configuration,
        ResolvedPackGraph graph,
        ResolvedPackParameters parameters,
        ScriptExecutionMode scriptMode,
        bool skipInstructions
    )
    {
        var lifecyclePlan = PackLifecyclePlanner.Plan(graph, state.LockFile);
        return await AuthorizeLifecyclePlanAsync(
            projectDirectory,
            configuration,
            state.Renames,
            lifecyclePlan,
            parameters,
            scriptMode,
            skipInstructions
        );
    }

    private async Task<
        ManifestOperationResult<AuthorizedLifecycleHooks>
    > AuthorizeLifecyclePlanAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<PackRename> renames,
        PackLifecyclePlan lifecyclePlan,
        ResolvedPackParameters parameters,
        ScriptExecutionMode scriptMode,
        bool skipInstructions
    )
    {
        var preHooks = _hookPlanner.PlanPreMutation(lifecyclePlan, parameters, skipInstructions);
        var postHooks = _hookPlanner.PlanPostMutation(lifecyclePlan, parameters, skipInstructions);
        if (
            preHooks.Value is not { } plannedPreHooks
            || postHooks.Value is not { } plannedPostHooks
        )
        {
            return ManifestOperationResult<AuthorizedLifecycleHooks>.Failure(
                preHooks.Error ?? postHooks.Error ?? "Unable to plan lifecycle hooks."
            );
        }

        var authorized = await _hookAuthorizer.AuthorizeWithDiagnosticsAsync(
            projectDirectory,
            configuration,
            scriptMode,
            [.. plannedPreHooks, .. plannedPostHooks],
            renames
        );
        if (authorized.Value is not { } authorization)
        {
            return ManifestOperationResult<AuthorizedLifecycleHooks>.Failure(
                authorized.Error ?? "Unable to authorize lifecycle hooks."
            );
        }

        foreach (var deniedScript in authorization.DeniedScripts)
        {
            _console.Warning(LifecycleScriptDenialFormatter.Format(deniedScript));
        }

        var hooks = authorization.DispatchHooks ?? authorization.AuthorizedHooks;

        return ManifestOperationResult<AuthorizedLifecycleHooks>.Success(
            new AuthorizedLifecycleHooks(
                [
                    .. hooks.Where(hook =>
                        hook.Invocation.Hook
                            is LifecycleHook.PreInstall
                                or LifecycleHook.PreUpdate
                                or LifecycleHook.PreUninstall
                    ),
                ],
                [
                    .. hooks.Where(hook =>
                        hook.Invocation.Hook
                            is LifecycleHook.PostInstall
                                or LifecycleHook.PostUpdate
                                or LifecycleHook.PostUninstall
                    ),
                ],
                scriptMode == ScriptExecutionMode.Skip || authorization.DeniedScripts.Count > 0
            )
        );
    }

    private async Task<ManifestOperationResult<LifecycleDryRunPlan>> CreateDryRunLifecyclePlanAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<PackRename> renames,
        PackLifecyclePlan lifecyclePlan,
        ResolvedPackParameters parameters,
        ScriptExecutionMode scriptMode,
        bool skipInstructions
    )
    {
        var preHooks = _hookPlanner.PlanPreMutation(lifecyclePlan, parameters, skipInstructions);
        var postHooks = _hookPlanner.PlanPostMutation(lifecyclePlan, parameters, skipInstructions);
        if (
            preHooks.Value is not { } plannedPreHooks
            || postHooks.Value is not { } plannedPostHooks
        )
        {
            return ManifestOperationResult<LifecycleDryRunPlan>.Failure(
                preHooks.Error ?? postHooks.Error ?? "Unable to plan lifecycle hooks."
            );
        }

        var scriptHooks = plannedPreHooks
            .Concat(plannedPostHooks)
            .Where(static hook => hook.IsScript)
            .ToArray();
        IReadOnlyList<ScriptDenialOrigin> denyingScopes = [];
        IReadOnlyDictionary<LifecycleHookInvocation, IReadOnlyList<TrustScope>> trustScopes =
            new Dictionary<LifecycleHookInvocation, IReadOnlyList<TrustScope>>();
        if (scriptHooks.Length > 0)
        {
            var policy = await _hookAuthorizer.EvaluateScriptPolicyAsync(
                projectDirectory,
                configuration,
                renames
            );
            if (policy.Value is not { } evaluation)
            {
                return ManifestOperationResult<LifecycleDryRunPlan>.Failure(
                    policy.Error ?? "Unable to evaluate lifecycle script policy."
                );
            }

            denyingScopes = evaluation.DenyingScopes;
            if (scriptMode == ScriptExecutionMode.Prompt && !evaluation.IsDenied)
            {
                trustScopes = scriptHooks.ToDictionary(
                    hook => hook,
                    hook =>
                        _hookAuthorizer.GetTrustScopes(
                            projectDirectory,
                            configuration,
                            evaluation,
                            hook
                        )
                );
            }
        }

        return ManifestOperationResult<LifecycleDryRunPlan>.Success(
            new LifecycleDryRunPlan(
                scriptMode,
                plannedPreHooks,
                plannedPostHooks,
                lifecyclePlan.Changes,
                denyingScopes,
                trustScopes
            )
        );
    }

    private async Task<LifecycleHookExecutionResult> ExecuteHooksAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<AuthorizedLifecycleHook> hooks,
        ManifestSnapshot manifestSnapshot,
        bool scriptsSkipped,
        CancellationToken cancellationToken
    )
    {
        var previousStates =
            new Dictionary<(string PackId, LifecycleHook Hook), LifecycleScriptState>();
        EffectiveLifecycleHookPolicy? effectivePolicy = null;
        foreach (var hook in hooks)
        {
            var key = (hook.Invocation.Pack.Manifest.Id, hook.Invocation.Hook);
            if (!ShouldExecuteHook(hook, key, previousStates, scriptsSkipped))
            {
                continue;
            }

            if (hook.Script is not null && effectivePolicy is null)
            {
                var policy = await ResolveLifecycleHookPolicyAsync(projectDirectory, configuration);
                if (policy.Value is not { } resolvedPolicy)
                {
                    return LifecycleHookExecutionResult.Failure(
                        policy.Error ?? "Unable to resolve lifecycle hook policy."
                    );
                }

                effectivePolicy = resolvedPolicy;
            }

            var execution = await DispatchHookAsync(
                projectDirectory,
                hook,
                effectivePolicy,
                cancellationToken
            );
            var integrity = VerifyManifestSnapshot(manifestSnapshot);
            if (!integrity.IsSuccess)
            {
                if (!execution.IsSuccess)
                {
                    return execution.WithAdditionalError(
                        integrity.Error ?? "Lifecycle hook changed project configuration."
                    );
                }

                return LifecycleHookExecutionResult.Failure(
                    integrity.Error ?? "Lifecycle hook changed project configuration."
                );
            }

            if (!execution.IsSuccess)
            {
                if (hook.Invocation.IsScript)
                {
                    previousStates[key] =
                        execution.Outcome == LifecycleHookOutcome.Cancelled
                            ? LifecycleScriptState.Cancelled
                            : LifecycleScriptState.Failed;
                }

                return execution;
            }

            if (hook.Invocation.IsScript)
            {
                previousStates[key] = LifecycleScriptState.Succeeded;
            }
        }

        return LifecycleHookExecutionResult.Success();
    }

    private static bool ShouldExecuteHook(
        AuthorizedLifecycleHook hook,
        (string PackId, LifecycleHook Hook) key,
        Dictionary<(string PackId, LifecycleHook Hook), LifecycleScriptState> previousStates,
        bool scriptsSkipped
    )
    {
        if (hook.Invocation.PlannedPreviousScriptState is { } plannedState)
        {
            previousStates[key] = plannedState;
        }

        var previousState = previousStates.GetValueOrDefault(key, LifecycleScriptState.None);
        if (
            hook.Invocation.RuntimeCondition is { } condition
            && !condition.Evaluate(
                hook.Invocation.ParameterValues
                    ?? new Dictionary<string, ResolvedPackParameterValue>(StringComparer.Ordinal),
                new(scriptsSkipped, previousState)
            )
        )
        {
            if (hook.Invocation.IsScript)
            {
                previousStates[key] = LifecycleScriptState.Ignored;
            }

            return false;
        }

        if (hook.Invocation.IsScript && hook.Script is null)
        {
            previousStates[key] = LifecycleScriptState.Skipped;
            return false;
        }

        return true;
    }

    private async Task<
        ManifestOperationResult<EffectiveLifecycleHookPolicy>
    > ResolveLifecycleHookPolicyAsync(string projectDirectory, ProjectConfiguration configuration)
    {
        var loadedSettings = await _hookPolicyStore.LoadAsync();
        if (loadedSettings.Value is not { } settings)
        {
            return ManifestOperationResult<EffectiveLifecycleHookPolicy>.Failure(
                loadedSettings.Error ?? "Unable to load lifecycle hook policy."
            );
        }

        var projectKey = CanonicalProjectPath.Resolve(fileSystem, projectDirectory);
        if (projectKey.Value is not { } canonicalProjectKey)
        {
            return ManifestOperationResult<EffectiveLifecycleHookPolicy>.Failure(
                projectKey.Error ?? "Unable to resolve the project path for lifecycle hook policy."
            );
        }

        settings.Projects.TryGetValue(canonicalProjectKey, out var localProjectPolicy);
        return ManifestOperationResult<EffectiveLifecycleHookPolicy>.Success(
            LifecycleHookPolicyResolver.Resolve(
                configuration.Trust.Scripts,
                localProjectPolicy,
                settings.Global
            )
        );
    }

    private async Task<LifecycleHookExecutionResult> DispatchHookAsync(
        string projectDirectory,
        AuthorizedLifecycleHook hook,
        EffectiveLifecycleHookPolicy? effectivePolicy,
        CancellationToken cancellationToken
    )
    {
        if (hook.Script is { } script)
        {
            if (effectivePolicy is null)
            {
                return LifecycleHookExecutionResult.Failure(
                    "Lifecycle hook execution policy was not prepared."
                );
            }

            return await _hookExecutor.ExecuteAsync(
                projectDirectory,
                script,
                effectivePolicy,
                cancellationToken
            );
        }

        if (hook.Invocation.Instruction is not { } instruction)
        {
            return LifecycleHookExecutionResult.Failure("Lifecycle instruction was not prepared.");
        }

        var verified = instruction.PackedFile.Verify(fileSystem);
        if (!verified.IsSuccess)
        {
            return LifecycleHookExecutionResult.Failure(
                verified.Error ?? "Packed lifecycle instruction integrity verification failed."
            );
        }

        var result = new InstructionPresenter(_console).Present(
            hook.Invocation.Pack.Manifest.Id,
            instruction
        );
        return result.IsSuccess
            ? LifecycleHookExecutionResult.Success()
            : LifecycleHookExecutionResult.Failure(
                result.Error ?? "Unable to present lifecycle instruction."
            );
    }

    private ManifestSnapshot CreateManifestSnapshot(string projectDirectory)
    {
        var path = fileSystem.Path.Combine(
            projectDirectory,
            ProjectStateStore.ConfigurationFileName
        );
        return new ManifestSnapshot(path, fileSystem.File.ReadAllBytes(path));
    }

    private ManifestOperationResult<bool> VerifyManifestSnapshot(ManifestSnapshot snapshot)
    {
        var manifestIsUnchanged =
            fileSystem.File.Exists(snapshot.Path)
            && fileSystem.File.ReadAllBytes(snapshot.Path).SequenceEqual(snapshot.Contents);
        if (manifestIsUnchanged)
        {
            return ManifestOperationResult<bool>.Success(true);
        }

        var projectDirectory = fileSystem.Path.GetDirectoryName(snapshot.Path)
            ?? throw new IOException("Project manifest has no parent directory.");
        ProjectMutationPathSecurity.ReplaceFile(
            fileSystem,
            projectDirectory,
            snapshot.Path,
            snapshot.Contents
        );
        return ManifestOperationResult<bool>.Failure(
            $"Lifecycle hook changed '{ProjectStateStore.ConfigurationFileName}'; original contents were restored."
        );
    }

    private void RestoreManifestSnapshot(string projectDirectory, ManifestSnapshot snapshot)
    {
        try
        {
            ProjectMutationPathSecurity.ReplaceFile(
                fileSystem,
                projectDirectory,
                snapshot.Path,
                snapshot.Contents
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _console.Error($"Unable to restore lunapack.yml: {exception.Message}");
        }
    }

    private Dictionary<string, byte[]> CreateResultingContents(
        string projectDirectory,
        PackUpdatePlan updatePlan
    )
    {
        var resultingContents = new Dictionary<string, byte[]>(
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );
        foreach (var action in updatePlan.Actions)
        {
            if (action.ResultingContents is { } contents)
            {
                var normalized = ProjectPath.NormalizeProjectRelativePath(
                    fileSystem,
                    projectDirectory,
                    action.TargetPathRelativeToProject
                );
                if (normalized.Value is not { } targetPath)
                {
                    throw new InvalidOperationException(
                        normalized.Error
                            ?? $"Invalid planned managed target '{action.TargetPathRelativeToProject}'."
                    );
                }

                resultingContents[targetPath] = contents;
            }
        }

        return resultingContents;
    }

    private static ManifestOperationResult<ProjectLockFile> MergeLockFiles(
        ProjectLockFile previousLockFile,
        ProjectLockFile updatedLockFile
    )
    {
        var updatedIds = updatedLockFile
            .Packs.Select(pack => pack.Id)
            .ToHashSet(StringComparer.Ordinal);
        return ManifestOperationResult<ProjectLockFile>.Success(
            new ProjectLockFile
            {
                SchemaVersion = 1,
                Links = CloneLinks(updatedLockFile),
                Packs =
                [
                    .. previousLockFile.Packs.Where(pack => !updatedIds.Contains(pack.Id)),
                    .. updatedLockFile.Packs,
                ],
            }
        );
    }

    private async Task<int> DeleteAndSaveAsync(
        ProjectState previousState,
        ProjectState nextState,
        IReadOnlyList<PlannedManagedFileRemoval> managedFilesToRemove,
        string projectDirectory,
        AuthorizedLifecycleHooks? authorizedHooks,
        Action<TimeSpan>? onManagedFileChangesApplied,
        CancellationToken cancellationToken
    )
    {
        var manifestSnapshot = CreateManifestSnapshot(projectDirectory);
        var preExecution = await ExecuteHooksAsync(
            projectDirectory,
            previousState.Configuration,
            authorizedHooks?.PreMutation ?? [],
            manifestSnapshot,
            authorizedHooks?.ScriptsSkipped is true,
            cancellationToken
        );
        if (!preExecution.IsSuccess)
        {
            RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
            return _console.Fail(preExecution.Error);
        }

        var transaction = new UninstallTransactionState();
        var snapshots = new List<ManagedFileSnapshot>();
        try
        {
            return await ExecuteUninstallTransactionAsync(
                projectDirectory,
                nextState,
                managedFilesToRemove,
                authorizedHooks,
                snapshots,
                transaction,
                onManagedFileChangesApplied,
                cancellationToken
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return _console.Fail($"Unable to uninstall pack: {exception.Message}");
        }
        finally
        {
            await RestoreFailedUninstallAsync(
                projectDirectory,
                previousState,
                snapshots,
                transaction,
                manifestSnapshot
            );
        }
    }

    private async Task<int> ExecuteUninstallTransactionAsync(
        string projectDirectory,
        ProjectState nextState,
        IReadOnlyList<PlannedManagedFileRemoval> managedFilesToRemove,
        AuthorizedLifecycleHooks? authorizedHooks,
        ICollection<ManagedFileSnapshot> snapshots,
        UninstallTransactionState transaction,
        Action<TimeSpan>? onManagedFileChangesApplied,
        CancellationToken cancellationToken
    )
    {
        var mutationStartedAt = Stopwatch.GetTimestamp();
        var removal = ApplyRemovals(
            managedFilesToRemove,
            projectDirectory,
            nextState.LockFile,
            snapshots
        );
        if (!removal.IsSuccess)
        {
            return _console.Fail(removal.Error ?? "Unable to remove managed files.");
        }

        onManagedFileChangesApplied?.Invoke(Stopwatch.GetElapsedTime(mutationStartedAt));
        var checkpoint = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
            projectDirectory,
            nextState
        );
        if (!checkpoint.IsSuccess)
        {
            return _console.Fail(checkpoint.Error);
        }

        transaction.IsCheckpointPersisted = true;
        var postExecution = await ExecuteHooksAsync(
            projectDirectory,
            nextState.Configuration,
            authorizedHooks?.PostMutation ?? [],
            CreateManifestSnapshot(projectDirectory),
            authorizedHooks?.ScriptsSkipped is true,
            cancellationToken
        );
        if (!postExecution.IsSuccess)
        {
            return _console.Fail(postExecution.Error);
        }

        var savedState = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
            projectDirectory,
            nextState
        );
        if (!savedState.IsSuccess)
        {
            return _console.Fail(savedState.Error);
        }

        transaction.IsPersisted = true;
        return 0;
    }

    private ManifestOperationResult<bool> ApplyRemovals(
        IReadOnlyList<PlannedManagedFileRemoval> removals,
        string projectDirectory,
        ProjectLockFile lockFile,
        ICollection<ManagedFileSnapshot> snapshots
    )
    {
        foreach (var removal in removals)
        {
            var appliedRemoval = ApplyRemoval(removal, projectDirectory, lockFile, snapshots);
            if (!appliedRemoval.IsSuccess)
            {
                return appliedRemoval;
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private async Task RestoreFailedUninstallAsync(
        string projectDirectory,
        ProjectState previousState,
        IReadOnlyList<ManagedFileSnapshot> snapshots,
        UninstallTransactionState transaction,
        ManifestSnapshot manifestSnapshot
    )
    {
        if (transaction.IsPersisted)
        {
            return;
        }

        if (transaction.IsCheckpointPersisted)
        {
            var restoredState = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
                projectDirectory,
                previousState.BeforeRenames ?? previousState
            );
            if (!restoredState.IsSuccess)
            {
                _console.Error(
                    restoredState.Error
                        ?? "Unable to restore project state after uninstall hook failure."
                );
            }
        }

        RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
        RestoreManagedFiles(projectDirectory, snapshots);
    }

    private ManifestOperationResult<bool> ApplyRemoval(
        PlannedManagedFileRemoval removal,
        string projectDirectory,
        ProjectLockFile lockFile,
        ICollection<ManagedFileSnapshot> snapshots
    )
    {
        var managedFile = removal.ManagedFile;
        var targetPath = fileSystem.Path.GetFullPath(managedFile.TargetPath, projectDirectory);
        ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, projectDirectory, targetPath);
        if (!fileSystem.File.Exists(targetPath))
        {
            _console.Warning(
                $"Managed target '{managedFile.TargetPath}' is missing during uninstall; removing ownership state."
            );
            return ManifestOperationResult<bool>.Success(true);
        }

        var targetContents = fileSystem.File.ReadAllBytes(targetPath);
        snapshots.Add(new ManagedFileSnapshot(targetPath, targetContents));
        if (removal.Kind == ManagedFileRemovalKind.Delete)
        {
            fileSystem.File.Delete(targetPath);
            _console.Debug($"Deleted managed file '{managedFile.TargetPath}'.");
            return ManifestOperationResult<bool>.Success(true);
        }

        return ApplySectionRemoval(
            managedFile,
            projectDirectory,
            targetPath,
            targetContents,
            lockFile
        );
    }

    private ManifestOperationResult<bool> ApplySectionRemoval(
        ProjectLockFile.ManagedFile managedFile,
        string projectDirectory,
        string targetPath,
        byte[] targetContents,
        ProjectLockFile lockFile
    )
    {
        var updatedContents = MergeSectionManagedFileStrategy.RemoveSection(
            targetContents,
            managedFile.Content
        );
        if (updatedContents.Value is not { } contents)
        {
            return ManifestOperationResult<bool>.Failure(
                updatedContents.Error ?? "Unable to remove managed section."
            );
        }

        ProjectMutationPathSecurity.ReplaceFile(fileSystem, projectDirectory, targetPath, contents);
        _console.Debug($"Removed managed section from '{managedFile.TargetPath}'.");
        UpdateManagedFileHash(lockFile, managedFile.TargetPath, contents);
        return ManifestOperationResult<bool>.Success(true);
    }

    private ProjectLockFile CreateLockFile(
        ProjectConfiguration configuration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        ProjectLockFile previousLockFile,
        IReadOnlyDictionary<string, byte[]>? resultingContents = null
    )
    {
        var resolvedPacks = new List<ProjectLockFile.ResolvedPack>(graph.Packs.Count);
        foreach (var pack in graph.Packs)
        {
            var gitSource = pack.GitSource;
            var ociSource = pack.OciSource;
            var managedFiles = CreateLockManagedFiles(
                pack,
                installationPlan,
                previousLockFile,
                resultingContents
            );
            var externalSources = CreateLockExternalSources(pack, installationPlan);
            resolvedPacks.Add(
                new ProjectLockFile.ResolvedPack
                {
                    Destination = configuration
                        .Packs.Find(request =>
                            string.Equals(request.Id, pack.Manifest.Id, StringComparison.Ordinal)
                        )
                        ?.Destination,
                    GitSource = gitSource,
                    OciSource = ociSource,
                    Id = pack.Manifest.Id,
                    Version = pack.Manifest.Version,
                    SourceName = pack.SourceName,
                    SourceIdentity = pack.SourceIdentity,
                    SourcePath =
                        gitSource is null && ociSource is null ? pack.SourceIdentity.Path : null,
                    ExternalSources = externalSources,
                    PackPath =
                        gitSource is not null
                            ? pack.RepositoryPath
                                ?? throw new InvalidOperationException(
                                    "Git-sourced packs require a repository-relative pack path."
                                )
                        : ociSource is not null ? "."
                        : ProjectPath.Normalize(
                            fileSystem.Path.GetRelativePath(pack.SourcePath, pack.PackDirectory)
                        ),
                    Packs =
                    [
                        .. pack
                            .Manifest.Packs.Where(reference =>
                                graph.ActiveReferences is null
                                || graph.ActiveReferences.Contains(reference)
                            )
                            .Select(reference => new ProjectLockFile.PackReference
                            {
                                Id = reference.Id,
                                Version = reference.Version,
                            }),
                    ],
                    ManagedFiles = managedFiles,
                }
            );
        }

        return new ProjectLockFile
        {
            SchemaVersion = 1,
            Links = CloneLinks(previousLockFile),
            Packs = resolvedPacks,
        };
    }

    private static Dictionary<string, ProjectLockFile.ExternalSourceLock> CreateLockExternalSources(
        DiscoveredPack pack,
        PackInstallationPlan installationPlan
    ) =>
        installationPlan
            .ManagedFiles.Where(managedFile => IsSamePack(managedFile.Pack, pack))
            .Select(managedFile => managedFile.ExternalSource)
            .OfType<PlannedExternalSource>()
            .GroupBy(source => source.Alias, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var source = group.First();
                    return new ProjectLockFile.ExternalSourceLock
                    {
                        Fingerprint = source.Fingerprint,
                        Ref = source.Ref,
                        ResolvedCommit = source.ResolvedCommit,
                        SourceName = source.SourceName,
                    };
                },
                StringComparer.Ordinal
            );

    private static Dictionary<string, ProjectLockFile.ResolvedLink> CloneLinks(
        ProjectLockFile lockFile
    ) => new(lockFile.Links, StringComparer.Ordinal);

    private static List<ProjectLockFile.ManagedFile> CreateLockManagedFiles(
        DiscoveredPack pack,
        PackInstallationPlan installationPlan,
        ProjectLockFile previousLockFile,
        IReadOnlyDictionary<string, byte[]>? resultingContents
    ) =>
        [
            .. installationPlan
                .ManagedFiles.Where(managedFile => IsSamePack(managedFile.Pack, pack))
                .Select(managedFile =>
                    CreateLockManagedFile(
                        pack,
                        managedFile,
                        installationPlan,
                        previousLockFile,
                        resultingContents
                    )
                ),
        ];

    private static ProjectLockFile.ManagedFile CreateLockManagedFile(
        DiscoveredPack pack,
        PlannedManagedFile managedFile,
        PackInstallationPlan installationPlan,
        ProjectLockFile previousLockFile,
        IReadOnlyDictionary<string, byte[]>? resultingContents
    )
    {
        var previousManagedFile = previousLockFile
            .Packs.Find(lockPack => IsSamePackId(lockPack, pack))
            ?.ManagedFiles.Find(file =>
                string.Equals(
                    file.DeclaredTargetPath ?? file.TargetPath,
                    managedFile.DeclaredTargetPath,
                    StringComparison.Ordinal
                )
            );
        var commandRemapping = installationPlan.Remappings.Any(remapping =>
            remapping.Origin == ManagedFileRemappingOrigin.Command
            && string.Equals(
                remapping.PackId,
                managedFile.Pack.Manifest.Id,
                StringComparison.Ordinal
            )
            && string.Equals(
                ProjectPath.Normalize(remapping.DeclaredTarget),
                ProjectPath.Normalize(managedFile.DeclaredTargetPath),
                StringComparison.Ordinal
            )
        );
        var effectiveTargetPath =
            !commandRemapping && previousManagedFile is not null
                ? previousManagedFile.TargetPath
                : managedFile.TargetPathRelativeToProject;

        return new ProjectLockFile.ManagedFile
        {
            Content = IsSectionMerge(managedFile.Strategy)
                ? Convert.ToBase64String(managedFile.Contents)
                : null,
            DeclaredTargetPath = managedFile.DeclaredTargetPath,
            TargetPath = effectiveTargetPath,
            Sha256 = ComputeSha256(
                resultingContents?.GetValueOrDefault(effectiveTargetPath) ?? managedFile.Contents
            ),
            SourceAlias = managedFile.ExternalSource?.Alias,
            SourceFingerprint = managedFile.ExternalSource?.Fingerprint,
            SourceName = managedFile.ExternalSource?.SourceName,
            SourcePath = managedFile.ExternalSource?.SourcePath,
            Strategy = new ProjectLockFile.ManagedFileStrategy
            {
                Method = managedFile.Strategy.Method,
                Type = managedFile.Strategy.Type,
            },
        };
    }

    private static ProjectLockFile.ManagedFile? FindManagedFile(
        ProjectLockFile lockFile,
        DiscoveredPack pack,
        string targetPath
    ) =>
        lockFile
            .Packs.Find(lockPack => IsSamePack(lockPack, pack))
            ?.ManagedFiles.Find(file =>
                string.Equals(file.TargetPath, targetPath, StringComparison.Ordinal)
            );

    private static bool IsSectionMerge(PackManifest.PackManagedFileStrategy strategy) =>
        ManagedFileStrategies.Default.TryGet(strategy.Type, strategy.Method, out var registered)
        && registered.StoresSectionEvidence;

    private void UpdateManagedFileHash(ProjectLockFile lockFile, string targetPath, byte[] contents)
    {
        var normalizedTargetPath = ProjectPath.Normalize(targetPath);
        var pathComparer = ProjectPath.ProjectRelativePathComparer(fileSystem);
        foreach (var managedFile in lockFile.Packs.SelectMany(pack => pack.ManagedFiles))
        {
            var isMatchingTarget = pathComparer.Equals(
                ProjectPath.Normalize(managedFile.TargetPath),
                normalizedTargetPath
            );
            if (isMatchingTarget)
            {
                managedFile.Sha256 = ComputeSha256(contents);
            }
        }
    }

    private void RestoreManagedFiles(
        string projectDirectory,
        IReadOnlyList<ManagedFileSnapshot> snapshots
    )
    {
        foreach (var snapshot in snapshots)
        {
            ProjectMutationPathSecurity.ReplaceFile(
                fileSystem,
                projectDirectory,
                snapshot.Path,
                snapshot.Contents
            );
        }
    }

    private static string ComputeSha256(byte[] contents) =>
        Convert.ToHexString(SHA256.HashData(contents));

    private List<string> CreateTargetDirectories(string targetPath)
    {
        var targetDirectory = fileSystem.Path.GetDirectoryName(targetPath);
        var missingDirectories = new Stack<string>();
        while (targetDirectory is not null && !fileSystem.Directory.Exists(targetDirectory))
        {
            missingDirectories.Push(targetDirectory);
            targetDirectory = fileSystem.Path.GetDirectoryName(targetDirectory);
        }

        var createdDirectories = new List<string>(missingDirectories.Count);
        foreach (var directory in missingDirectories)
        {
            fileSystem.Directory.CreateDirectory(directory);
            createdDirectories.Add(directory);
        }

        return createdDirectories;
    }

    private static bool IsSamePack(ProjectLockFile.ResolvedPack lockPack, DiscoveredPack pack) =>
        IsSamePackId(lockPack, pack)
        && string.Equals(lockPack.Version, pack.Manifest.Version, StringComparison.Ordinal);

    private static bool IsSamePackId(ProjectLockFile.ResolvedPack lockPack, DiscoveredPack pack) =>
        string.Equals(lockPack.Id, pack.Manifest.Id, StringComparison.Ordinal);

    private static bool IsSamePack(DiscoveredPack first, DiscoveredPack second) =>
        string.Equals(first.Manifest.Id, second.Manifest.Id, StringComparison.Ordinal)
        && string.Equals(first.Manifest.Version, second.Manifest.Version, StringComparison.Ordinal);

    private sealed class PreparedPackGraphMaterialization(
        ProjectState state,
        ProjectConfiguration configuration,
        GitPackMaterialization materialization
    ) : IAsyncDisposable
    {
        private bool _isOwnershipTransferred;

        public ProjectState State { get; } = state;

        public ProjectConfiguration Configuration { get; } = configuration;

        public GitPackMaterialization Materialization { get; } = materialization;

        public GitPackMaterialization TransferMaterialization()
        {
            _isOwnershipTransferred = true;
            return Materialization;
        }

        public ValueTask DisposeAsync() =>
            _isOwnershipTransferred ? ValueTask.CompletedTask : Materialization.DisposeAsync();
    }

    private sealed class PreparedExternalSourceMaterialization(
        ResolvedPackGraph graph,
        ResolvedPackParameters parameters,
        ApprovedExternalSourcePlan plan,
        ExternalSourceMaterialization materialization
    ) : IAsyncDisposable
    {
        private bool _isOwnershipTransferred;

        public ResolvedPackGraph Graph { get; } = graph;

        public ResolvedPackParameters Parameters { get; } = parameters;

        public ApprovedExternalSourcePlan Plan { get; } = plan;

        public ExternalSourceMaterialization Materialization { get; } = materialization;

        public ExternalSourceMaterialization TransferMaterialization()
        {
            _isOwnershipTransferred = true;
            return Materialization;
        }

        public ValueTask DisposeAsync() =>
            _isOwnershipTransferred ? ValueTask.CompletedTask : Materialization.DisposeAsync();
    }

    private sealed record ManagedFileMoveRequest(string SourcePath, string TargetPath);

    private sealed record ManagedFileMove(
        ManagedMoveFile ManagedFile,
        string SourcePath,
        string TargetPath
    );

    private sealed record ManagedMoveFile(
        string? DeclaredTargetPath,
        string TargetPath,
        Action<string> SetTargetPath
    );

    private sealed record ManagedFileMoveSelection(
        IReadOnlyList<ManagedFileMove> Moves,
        bool IsDirectory
    );

    private sealed record ManagedFileMoveOperation(
        ManagedFileMove Move,
        string SourceFilePath,
        string TargetFilePath,
        bool SourceExists
    );

    private sealed record ManagedFileSnapshot(string Path, byte[] Contents);

    private sealed record ManifestSnapshot(string Path, byte[] Contents);

    private sealed class UninstallTransactionState
    {
        public bool IsCheckpointPersisted { get; set; }

        public bool IsPersisted { get; set; }
    }
}
