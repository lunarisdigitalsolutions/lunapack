using Lunapack.Cli.Application;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Packs.Lifecycle;

internal sealed class PackLifecycleReporter(CliConsole console)
{
    public void WriteRenames(IReadOnlyList<PackRename> renames)
    {
        foreach (var rename in renames)
        {
            console.Info(rename.Describe());
        }
    }

    public void WriteManagedFileTemplateDiagnostics(PackInstallationPlan installationPlan)
    {
        foreach (var diagnostic in installationPlan.Diagnostics)
        {
            console.Warning(
                diagnostic.ReferencedDeclaredTarget is { } target
                    ? $"Managed file target '{target}' could not be resolved while rendering '{diagnostic.CurrentEffectiveTarget}'."
                    : $"A managed file target could not be resolved while rendering '{diagnostic.CurrentEffectiveTarget}'."
            );
        }
    }

    public void WriteManagedFileRemappings(IReadOnlyList<ManagedFileRemapping> remappings)
    {
        foreach (var remapping in remappings)
        {
            console.Info(ManagedFileRemappingFormatter.Format(remapping));
        }
    }

    public void WarnUninstallHooksUnavailable(string packId, string? reason)
    {
        console.Warning(
            $"Uninstall hooks for pack '{packId}' are unavailable; continuing without them. {reason ?? "The configured source could not be loaded."}"
        );
        console.Info(string.Empty);
    }

    public int ReportUpdateCompletion(
        string? operationError,
        PackUpdateRollbackResult rollbackResult,
        PackUpdatePlan updatePlan
    )
    {
        if (operationError is not null)
        {
            return console.FailLines(
                PackUpdateRollbackFormatter.Format(operationError, rollbackResult)
            );
        }

        WritePreservedTargetWarnings(updatePlan);
        return 0;
    }

    private void WritePreservedTargetWarnings(PackUpdatePlan updatePlan)
    {
        foreach (var action in updatePlan.Actions.OfType<PreserveManagedFileUpdateAction>())
        {
            console.Warning(
                $"Preserved locally modified target '{action.TargetPathRelativeToProject}'; it is no longer managed by LunaPack."
            );
        }
    }
}
