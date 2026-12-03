using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Guidance;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Commands;

internal sealed class SourceConfigurationService(
    IProjectStateStore projectStateStore,
    NextStepAdvisor nextStepAdvisor,
    NextStepRenderer nextStepRenderer,
    CliConsole console
)
{
    public async Task<int> AddAsync(
        string projectDirectory,
        ProjectConfiguration.Source candidate,
        string duplicateDescription
    )
    {
        var loadedState = await projectStateStore.LoadAsync(projectDirectory);
        if (loadedState.Value is not { } state)
        {
            return console.Fail(loadedState.Error);
        }

        if (SourceNameExists(state.Configuration, candidate.Name))
        {
            return console.Fail($"Source name '{candidate.Name}' is already configured.");
        }

        if (FindFingerprintConflict(state.Configuration, candidate) is { } conflict)
        {
            return console.Fail($"{duplicateDescription} is already configured as '{conflict}'.");
        }

        state.Configuration.Sources.Add(candidate);
        var savedState = await projectStateStore.SaveAllowingUnavailableSourcesAsync(
            projectDirectory,
            state
        );
        if (!savedState.IsSuccess)
        {
            return console.Fail(savedState.Error);
        }

        console.Success($"Source '{candidate.Name}' added");
        nextStepRenderer.Render(nextStepAdvisor.Recommend(NextStepContext.SourceAdded));
        return 0;
    }

    private static string? FindFingerprintConflict(
        ProjectConfiguration configuration,
        ProjectConfiguration.Source candidate
    )
    {
        var created = SourceIdentityNormalizer.Create(candidate);
        if (created.Value is not { } fingerprint)
        {
            return null;
        }

        foreach (var source in configuration.Sources)
        {
            var existing = SourceIdentityNormalizer.Create(source);
            if (
                existing.Value is { } existingFingerprint
                && string.Equals(
                    existingFingerprint.Value,
                    fingerprint.Value,
                    StringComparison.Ordinal
                )
            )
            {
                return source.Name;
            }
        }

        return null;
    }

    private static bool SourceNameExists(ProjectConfiguration configuration, string name) =>
        configuration.Sources.Exists(source =>
            string.Equals(source.Name, name, StringComparison.Ordinal)
        );
}
