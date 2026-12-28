using System.Diagnostics;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ContentScreening;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.ManagedFiles;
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
    private readonly CliConsole _console = console;
    private readonly PackLifecycleReporter _reporter = new(console);
    private readonly PackResultingStatePlanner _resultingStatePlanner = new(fileSystem);
    private readonly PackLifecycleHookPreparation _hookPreparation = new(
        configuredHookPlanner ?? new(fileSystem),
        configuredHookAuthorizer
            ?? new(
                new UserSettingsStore(fileSystem),
                new TrustPolicy(fileSystem),
                new LifecycleCommandResolver(fileSystem),
                new ConsoleLifecycleHookConfirmer(console)
            ),
        console
    );
    private readonly LifecycleHookDispatch _hookDispatch = new(
        fileSystem,
        configuredHookPolicyStore,
        configuredHookExecutor ?? new(fileSystem, console),
        console
    );
    private readonly PackManagedFileExecution _managedFileExecution = new(
        fileSystem,
        updateTransaction,
        console
    );
    private readonly PackLifecycleCompensation _compensation = new(
        fileSystem,
        projectStateStore,
        console
    );
    private readonly PackLifecyclePreparation _preparation = new(
        fileSystem,
        graphResolver,
        installationPlanner,
        updatePlanner,
        projectStateStore,
        console,
        configuredGitPackMaterializer
            ?? new GitPackMaterializer(
                fileSystem,
                new GitProcessRunner(),
                console,
                transportPolicy
            ),
        configuredExternalSourceRequirementPlanner
            ?? new(
                new GitRefResolver(new GitProcessRunner()),
                transportPolicy,
                configuredPolicyEvaluator ?? new ProjectPolicyEvaluator()
            ),
        configuredExternalSourceMaterializer
            ?? new(
                fileSystem,
                new GitProcessRunner(),
                new GitRefResolver(new GitProcessRunner()),
                transportPolicy,
                console
            ),
        configuredExternalSourceConsentCoordinator
            ?? new(
                console.IsInteractive
                    ? new ConsoleExternalSourceApprover(console)
                    : new DenyExternalSourceApprover(),
                console.IsInteractive
                    ? new ConsoleExternalSourceIdentifierPrompter(console)
                    : new DenyExternalSourceIdentifierPrompter()
            ),
        configuredSourceIgnoreService,
        configuredPolicyEvaluator ?? new ProjectPolicyEvaluator()
    );

    private const string InvalidStateMessage = "Resulting project state cannot be persisted.";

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
        var preparation = await _preparation.PrepareInstallationAsync(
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

        _reporter.WriteRenames(preparedInstallation.State.Renames);
        _reporter.WriteManagedFileTemplateDiagnostics(preparedInstallation.InstallationPlan);
        _reporter.WriteManagedFileRemappings(preparedInstallation.UpdatePlan.Remappings);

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

            var hooks = await _hookPreparation.AuthorizeHooksAsync(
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
        var preparation = await _preparation.PrepareInstallationAsync(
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
        _reporter.WriteManagedFileTemplateDiagnostics(preparedInstallation.InstallationPlan);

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

            var lifecycle = await _hookPreparation.CreateDryRunLifecyclePlanAsync(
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

    public Task<ManifestOperationResult<bool>> IsRequestedRootInstalledAsync(
        string projectDirectory,
        PackReference packReference
    ) => _preparation.IsRequestedRootInstalledAsync(projectDirectory, packReference);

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

    public Task<
        ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>
    > FindUnresolvedRequiredParametersAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        bool includeOptional = false
    ) =>
        _preparation.FindUnresolvedRequiredParametersAsync(
            projectDirectory,
            installationRequest,
            includeOptional
        );

    public Task<
        ManifestOperationResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>
    > PromptInstallParametersAsync(
        string projectDirectory,
        PackInstallationRequest installationRequest,
        bool includeOptional,
        PackParameterPromptCallback promptParameters
    ) =>
        _preparation.PromptInstallParametersAsync(
            projectDirectory,
            installationRequest,
            includeOptional,
            promptParameters
        );

    public async Task<int> UpdateAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        Action<PackUpdatePlan>? onUpdateApplied = null,
        CancellationToken cancellationToken = default
    )
    {
        var preparation = await _preparation.PrepareUpdateAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            ExternalSourceConsentMode.Require
        );
        if (preparation.Value is not { } preparedUpdate)
        {
            return _console.Fail(preparation.Error);
        }

        _reporter.WriteRenames(preparedUpdate.State.Renames);
        _reporter.WriteManagedFileTemplateDiagnostics(preparedUpdate.InstallationPlan);
        _reporter.WriteManagedFileRemappings(preparedUpdate.UpdatePlan.Remappings);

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

            var hooks = await _hookPreparation.AuthorizeHooksAsync(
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

    public Task<
        ManifestOperationResult<IReadOnlyList<PackParameterPrompt>>
    > FindUpdateParametersAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest
    ) =>
        _preparation.FindUpdateParametersAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest
        );

    public Task<
        ManifestOperationResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>
    > PromptUpdateParametersAsync(
        string projectDirectory,
        IReadOnlyList<ProjectConfiguration.RequestedPack> selectedRequestedRoots,
        PackInstallationRequest updateRequest,
        PackParameterPromptCallback promptParameters
    ) =>
        _preparation.PromptUpdateParametersAsync(
            projectDirectory,
            selectedRequestedRoots,
            updateRequest,
            promptParameters
        );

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
        var preparation = await _preparation.PrepareUpdateAsync(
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
        _reporter.WriteManagedFileTemplateDiagnostics(preparedUpdate.InstallationPlan);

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

            var lifecycle = await _hookPreparation.CreateDryRunLifecyclePlanAsync(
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

    public async Task<int> UninstallAsync(
        string projectDirectory,
        PackInstallationRequest hookRequest,
        Action<TimeSpan>? onManagedFileChangesApplied = null,
        CancellationToken cancellationToken = default
    )
    {
        _console.Info($"Uninstalling pack '{hookRequest.PackReference.Id}'.");
        var preparation = await _preparation.PrepareUninstallAsync(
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
            var hooks = await _hookPreparation.AuthorizeLifecyclePlanAsync(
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
            await _hookPreparation.CarryRenamedTrustAsync(projectDirectory, prepared.State.Renames);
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
        var preparation = await _preparation.PrepareUninstallAsync(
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
        if (
            _managedFileExecution.FindUnsafeRemovalPath(projectDirectory, prepared.Plan) is
            { } unsafePathError
        )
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

        var lifecycle = await _hookPreparation.CreateDryRunLifecyclePlanAsync(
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

        var appliedUpdate = _managedFileExecution.ApplyManagedUpdate(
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
            rollbackResult = await _compensation.RestoreFailedUpdateAsync(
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
            await _hookPreparation.CarryRenamedTrustAsync(projectDirectory, state.Renames);
        }

        return _reporter.ReportUpdateCompletion(operationError, rollbackResult, updatePlan);
    }

    private async Task<
        ManifestOperationResult<PackLifecycleCompensation.ManifestSnapshot>
    > PreparePreMutationAsync(
        string projectDirectory,
        ProjectConfiguration nextConfiguration,
        AuthorizedLifecycleHooks? authorizedHooks,
        CancellationToken cancellationToken
    )
    {
        var manifestSnapshot = _compensation.CreateManifestSnapshot(projectDirectory);
        var execution = await _hookDispatch.ExecuteAsync(
            projectDirectory,
            nextConfiguration,
            authorizedHooks?.PreMutation ?? [],
            manifestSnapshot,
            authorizedHooks?.ScriptsSkipped is true,
            cancellationToken
        );
        if (execution.IsSuccess)
        {
            return ManifestOperationResult<PackLifecycleCompensation.ManifestSnapshot>.Success(
                manifestSnapshot
            );
        }

        _compensation.RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
        return ManifestOperationResult<PackLifecycleCompensation.ManifestSnapshot>.Failure(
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
        var planned = _resultingStatePlanner.Plan(
            projectDirectory,
            state,
            nextConfiguration,
            graph,
            installationPlan,
            updatePlan,
            preserveExistingLock
        );
        if (planned.Value is not { } plannedState)
        {
            return planned;
        }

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
        var planned = _resultingStatePlanner.Plan(
            projectDirectory,
            state,
            nextConfiguration,
            graph,
            installationPlan,
            updatePlan,
            preserveExistingLock
        );
        if (planned.Value is not { } nextState)
        {
            return (planned.Error ?? "Unable to merge project lock state.", false, false);
        }

        var checkpoint = await projectStateStore.SaveAsync(projectDirectory, nextState);
        if (!checkpoint.IsSuccess)
        {
            return (checkpoint.Error ?? "Unable to checkpoint project state.", false, false);
        }

        var postExecution = await _hookDispatch.ExecuteAsync(
            projectDirectory,
            nextConfiguration,
            authorizedHooks?.PostMutation ?? [],
            _compensation.CreateManifestSnapshot(projectDirectory),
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
        var manifestSnapshot = _compensation.CreateManifestSnapshot(projectDirectory);
        var preExecution = await _hookDispatch.ExecuteAsync(
            projectDirectory,
            previousState.Configuration,
            authorizedHooks?.PreMutation ?? [],
            manifestSnapshot,
            authorizedHooks?.ScriptsSkipped is true,
            cancellationToken
        );
        if (!preExecution.IsSuccess)
        {
            _compensation.RestoreManifestSnapshot(projectDirectory, manifestSnapshot);
            return _console.Fail(preExecution.Error);
        }

        var transaction = new PackLifecycleCompensation.UninstallTransactionState();
        var snapshots = new List<PackLifecycleCompensation.ManagedFileSnapshot>();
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
            await _compensation.RestoreFailedUninstallAsync(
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
        ICollection<PackLifecycleCompensation.ManagedFileSnapshot> snapshots,
        PackLifecycleCompensation.UninstallTransactionState transaction,
        Action<TimeSpan>? onManagedFileChangesApplied,
        CancellationToken cancellationToken
    )
    {
        var mutationStartedAt = Stopwatch.GetTimestamp();
        var removal = _managedFileExecution.ApplyRemovals(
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
        var postExecution = await _hookDispatch.ExecuteAsync(
            projectDirectory,
            nextState.Configuration,
            authorizedHooks?.PostMutation ?? [],
            _compensation.CreateManifestSnapshot(projectDirectory),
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
}
