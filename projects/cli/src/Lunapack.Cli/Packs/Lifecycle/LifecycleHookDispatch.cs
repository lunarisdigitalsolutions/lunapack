using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.Instructions;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Lifecycle;

internal sealed class LifecycleHookDispatch(
    IFileSystem fileSystem,
    LifecycleHookPolicyStore hookPolicyStore,
    LifecycleHookExecutor hookExecutor,
    CliConsole console
)
{
    public async Task<LifecycleHookExecutionResult> ExecuteAsync(
        string projectDirectory,
        ProjectConfiguration configuration,
        IReadOnlyList<AuthorizedLifecycleHook> hooks,
        PackLifecycleCompensation.ManifestSnapshot manifestSnapshot,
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
            var integrity = manifestSnapshot.Verify(fileSystem);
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
        var loadedSettings = await hookPolicyStore.LoadAsync();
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

            return await hookExecutor.ExecuteAsync(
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

        var result = new InstructionPresenter(console).Present(
            hook.Invocation.Pack.Manifest.Id,
            instruction
        );
        return result.IsSuccess
            ? LifecycleHookExecutionResult.Success()
            : LifecycleHookExecutionResult.Failure(
                result.Error ?? "Unable to present lifecycle instruction."
            );
    }
}
