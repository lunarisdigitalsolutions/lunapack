using System.CommandLine;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.Authoring;

internal sealed class PackAuthoringCommandContext(
    IFileSystem fileSystem,
    PackManifestStore manifestStore,
    CliPreferenceService preferenceService,
    WorkspaceDirectoryResolver workspaceDirectoryResolver,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    CliConsole console,
    GitRefResolver? gitRefResolver,
    GitTransportPolicy transportPolicy,
    PackAuthoringValidationService validationService
)
{
    public CliConsole Console => console;

    public IFileSystem FileSystem => fileSystem;

    public GitRefResolver? GitRefResolver => gitRefResolver;

    public PackManifestStore ManifestStore => manifestStore;

    public GitTransportPolicy TransportPolicy => transportPolicy;

    public PackAuthoringValidationService ValidationService => validationService;

    public async Task<ManifestOperationResult<PackManifest>> CreateManifestAsync(
        string workspace,
        PackManifest manifest
    )
    {
        var limits = await ResolveResourceLimitsAsync(workspace);
        return limits.Value is { } resourceLimits
            ? await manifestStore.CreateAsync(workspace, manifest, resourceLimits.PackManifestBytes)
            : ManifestOperationResult<PackManifest>.Failure(limits.Error!, limits.ErrorKind);
    }

    public async Task<ManifestOperationResult<PackManifest>> LoadManifestAsync(string workspace)
    {
        var limits = await ResolveResourceLimitsAsync(workspace);
        return limits.Value is { } resourceLimits
            ? await manifestStore.LoadAsync(workspace, resourceLimits.PackManifestBytes)
            : ManifestOperationResult<PackManifest>.Failure(limits.Error!, limits.ErrorKind);
    }

    public async Task<ManifestOperationResult<PackManifest>> UpdateManifestAsync(
        string workspace,
        Func<PackManifest, string?> mutation
    )
    {
        var limits = await ResolveResourceLimitsAsync(workspace);
        return limits.Value is { } resourceLimits
            ? await manifestStore.UpdateAsync(workspace, mutation, resourceLimits.PackManifestBytes)
            : ManifestOperationResult<PackManifest>.Failure(limits.Error!, limits.ErrorKind);
    }

    public async Task<ManifestOperationResult<ResourceLimits>> ResolveResourceLimitsAsync(
        string workspace
    )
    {
        var preferences = await preferenceService.ResolveAsync(workspace);
        return preferences.Value is { } effectivePreferences
            ? ManifestOperationResult<ResourceLimits>.Success(effectivePreferences.ResourceLimits)
            : ManifestOperationResult<ResourceLimits>.Failure(
                preferences.Error ?? "Unable to resolve CLI preferences.",
                preferences.ErrorKind
            );
    }

    public string ResolveWorkspace(
        ParseResult parseResult,
        string projectDirectory,
        Option<string?> workspaceOption
    ) =>
        workspaceDirectoryResolver.Resolve(projectDirectory, parseResult.GetValue(workspaceOption));

    public int ReportMutation(
        ManifestOperationResult<PackManifest> result,
        string successMessage,
        NextStepContext context = NextStepContext.PackModified,
        string? value = null
    )
    {
        if (result.Value is null)
        {
            return console.Fail(result.Error);
        }

        console.Info(successMessage);
        RenderNextSteps(context, value);
        return 0;
    }

    public void RenderNextSteps(NextStepContext context, string? value = null) =>
        nextStepRenderer.Render(nextStepAdvisor.Recommend(context, value), "Next steps:");
}
