using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.Trust;

internal sealed class TrustPolicy(IFileSystem fileSystem)
{
    public bool IsTrusted(
        string projectDirectory,
        string projectKey,
        ProjectConfiguration configuration,
        UserSettings settings,
        string sourceName,
        ConfiguredSourceIdentity resolvedSourceIdentity,
        string packId
    ) =>
        GetTrustScopes(
            projectDirectory,
            projectKey,
            configuration,
            settings,
            sourceName,
            resolvedSourceIdentity,
            packId
        ).Count > 0;

    public IReadOnlyList<TrustScope> GetTrustScopes(
        string projectDirectory,
        string projectKey,
        ProjectConfiguration configuration,
        UserSettings settings,
        string sourceName,
        ConfiguredSourceIdentity resolvedSourceIdentity,
        string packId
    )
    {
        var configuredSource = configuration.Sources.Find(source =>
            string.Equals(source.Name, sourceName, StringComparison.Ordinal)
        );
        if (configuredSource is null)
        {
            return [];
        }

        var currentIdentity = ConfiguredSourceIdentity.CreateForTrust(
            fileSystem,
            projectDirectory,
            configuredSource
        );
        var resolvedIdentity = CreateResolvedIdentityForTrust(
            projectDirectory,
            resolvedSourceIdentity
        );
        if (
            currentIdentity.Value is not { } identity
            || resolvedIdentity.Value is not { } trustedIdentity
            || identity != trustedIdentity
        )
        {
            return [];
        }

        settings.Projects.TryGetValue(projectKey, out var localTrust);
        var scopes = new List<TrustScope>(3);
        var hasProjectTrust =
            localTrust is not null
            && IsAcknowledgedProjectTrust(
                configuration.Trust,
                localTrust.Acknowledgements,
                sourceName,
                identity,
                packId
            );
        if (hasProjectTrust)
        {
            scopes.Add(TrustScope.Project);
        }

        if (localTrust is not null && IsTrustedBy(localTrust, identity, packId))
        {
            scopes.Add(TrustScope.LocalUser);
        }

        if (IsTrustedBy(settings.Global, identity, packId))
        {
            scopes.Add(TrustScope.GlobalUser);
        }

        return scopes;
    }

    /// <summary>
    /// Adds approvals for the new ID of each renamed pack within the same source. Earlier IDs stay
    /// approved because other projects may still use them.
    /// </summary>
    public UserSettings CarryRenamedPacks(
        string projectDirectory,
        string projectKey,
        UserSettings settings,
        IReadOnlyList<PackRename> renames
    )
    {
        var approvals = new List<(string OldId, TrustedPackIdentity Next)>();
        foreach (var rename in renames)
        {
            var identity = CreateResolvedIdentityForTrust(projectDirectory, rename.SourceIdentity);
            if (identity.Value is { } source)
            {
                approvals.Add(
                    (rename.OldId, new TrustedPackIdentity { Id = rename.NewId, Source = source })
                );
            }
        }

        var global = Carry(settings.Global.Packs, approvals);
        var hasProject = settings.Projects.TryGetValue(projectKey, out var project);
        var local = hasProject ? Carry(project!.Packs, approvals) : [];
        var acknowledged = hasProject ? Carry(project!.Acknowledgements.Packs, approvals) : [];
        var isUnchanged =
            global.Count == settings.Global.Packs.Count
            && (
                !hasProject
                || (
                    local.Count == project!.Packs.Count
                    && acknowledged.Count == project.Acknowledgements.Packs.Count
                )
            );
        if (isUnchanged)
        {
            return settings;
        }

        var projects = new Dictionary<string, LocalProjectTrust>(
            settings.Projects,
            settings.Projects.Comparer
        );
        if (hasProject)
        {
            projects[projectKey] = project! with
            {
                Packs = local,
                Acknowledgements = project.Acknowledgements with { Packs = acknowledged },
            };
        }

        return settings with
        {
            Global = settings.Global with { Packs = global },
            Projects = projects,
        };
    }

    private static List<TrustedPackIdentity> Carry(
        List<TrustedPackIdentity> packs,
        List<(string OldId, TrustedPackIdentity Next)> approvals
    )
    {
        var added = approvals
            .Where(approval =>
                ContainsPack(packs, approval.Next.Source, approval.OldId)
                && !ContainsPack(packs, approval.Next.Source, approval.Next.Id)
            )
            .Select(approval => approval.Next)
            .Distinct();
        return [.. packs, .. added];
    }

    private ManifestOperationResult<ConfiguredSourceIdentity> CreateResolvedIdentityForTrust(
        string projectDirectory,
        ConfiguredSourceIdentity identity
    )
    {
        return ProjectSourceKindMap.TryParse(identity.Type, out var kind)
            ? ProjectSourceIdentityProviders
                .Default.Get(kind)
                .ResolveIdentityForTrust(fileSystem, projectDirectory, identity)
            : ManifestOperationResult<ConfiguredSourceIdentity>.Success(identity);
    }

    private static bool IsTrustedBy(
        UserTrust trust,
        ConfiguredSourceIdentity source,
        string packId
    ) => trust.Sources.Contains(source) || ContainsPack(trust.Packs, source, packId);

    private static bool IsTrustedBy(
        LocalProjectTrust trust,
        ConfiguredSourceIdentity source,
        string packId
    ) => trust.Sources.Contains(source) || ContainsPack(trust.Packs, source, packId);

    private static bool IsAcknowledgedProjectTrust(
        ProjectConfiguration.ProjectTrust declarations,
        TrustAcknowledgements acknowledgements,
        string sourceName,
        ConfiguredSourceIdentity source,
        string packId
    )
    {
        var sourceTrusted =
            declarations.Sources.Contains(sourceName, StringComparer.Ordinal)
            && acknowledgements.Sources.Contains(source);
        var packTrusted =
            declarations.Packs.Exists(pack =>
                string.Equals(pack.Source, sourceName, StringComparison.Ordinal)
                && string.Equals(pack.Id, packId, StringComparison.Ordinal)
            ) && ContainsPack(acknowledgements.Packs, source, packId);
        return sourceTrusted || packTrusted;
    }

    private static bool ContainsPack(
        IReadOnlyList<TrustedPackIdentity> packs,
        ConfiguredSourceIdentity source,
        string packId
    ) =>
        packs.Any(pack =>
            pack.Source == source && string.Equals(pack.Id, packId, StringComparison.Ordinal)
        );
}
