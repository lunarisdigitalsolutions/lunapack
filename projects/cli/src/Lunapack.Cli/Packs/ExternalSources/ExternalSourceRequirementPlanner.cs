using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.Packs.ExternalSources;

internal sealed class ExternalSourceRequirementPlanner(
    GitRefResolver gitRefResolver,
    GitTransportPolicy transportPolicy,
    ProjectPolicyEvaluator? policyEvaluator = null
)
{
    private readonly ProjectPolicyEvaluator _policyEvaluator = policyEvaluator
        ?? new ProjectPolicyEvaluator();

    public async Task<ManifestOperationResult<ExternalSourceRequirementPlan>> PlanAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        ResolvedPackParameters parameters,
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources = null,
        CancellationToken cancellationToken = default
    )
    {
        var collected = await CollectAsync(
            projectDirectory,
            graph,
            configuration,
            parameters,
            ignoredSources,
            cancellationToken
        );
        if (collected.Value is not { } groups)
        {
            return ManifestOperationResult<ExternalSourceRequirementPlan>.FailureFrom(
                collected,
                "Unable to collect external source requirements."
            );
        }

        var workspaceSources = CreateWorkspaceSourceIndex(configuration);
        if (workspaceSources.Value is not { } sourceIndex)
        {
            return ManifestOperationResult<ExternalSourceRequirementPlan>.FailureFrom(
                workspaceSources,
                "Unable to index workspace sources."
            );
        }

        var plannedGroups = CreatePlannedGroups(graph, groups, sourceIndex);
        var mappings = CreateMappings(plannedGroups);
        return ManifestOperationResult<ExternalSourceRequirementPlan>.Success(
            new ExternalSourceRequirementPlan(plannedGroups, mappings)
        );
    }

    private static List<ExternalSourceRequirementGroup> CreatePlannedGroups(
        ResolvedPackGraph graph,
        IReadOnlyDictionary<string, RequirementGroupBuilder> groups,
        WorkspaceSourceIndex sourceIndex
    )
    {
        var plannedGroups = new List<ExternalSourceRequirementGroup>(groups.Count);
        var proposedIdentifiers = new Dictionary<string, string>(StringComparer.Ordinal);
        var orderedGroups = groups.Values.OrderBy(
            group => group.Fingerprint.Value,
            StringComparer.Ordinal
        );
        foreach (var group in orderedGroups)
        {
            if (sourceIndex.ByFingerprint.TryGetValue(group.Fingerprint.Value, out var existing))
            {
                plannedGroups.Add(group.ToPlan(existing.Name, true, null));
                continue;
            }

            var identifier = SelectProposedIdentifier(graph, group.Uses);
            string? conflict = null;
            if (sourceIndex.ByName.TryGetValue(identifier, out var configured))
            {
                conflict = configured.Fingerprint.Value;
            }
            else if (
                proposedIdentifiers.TryGetValue(identifier, out var proposedFingerprint)
                && !string.Equals(
                    proposedFingerprint,
                    group.Fingerprint.Value,
                    StringComparison.Ordinal
                )
            )
            {
                conflict = proposedFingerprint;
            }

            proposedIdentifiers.TryAdd(identifier, group.Fingerprint.Value);
            plannedGroups.Add(group.ToPlan(identifier, false, conflict));
        }

        return plannedGroups;
    }

    private static ExternalSourceAliasMapping[] CreateMappings(
        IReadOnlyList<ExternalSourceRequirementGroup> plannedGroups
    ) =>
        [
            .. plannedGroups
                .SelectMany(group =>
                    group.Uses.Select(use => new ExternalSourceAliasMapping(
                        use.PackId,
                        use.PackVersion,
                        use.Alias,
                        group.WorkspaceSourceName,
                        group.Fingerprint
                    ))
                )
                .OrderBy(mapping => mapping.PackId, StringComparer.Ordinal)
                .ThenBy(mapping => mapping.Alias, StringComparer.Ordinal),
        ];

    private async Task<
        ManifestOperationResult<Dictionary<string, RequirementGroupBuilder>>
    > CollectAsync(
        string projectDirectory,
        ResolvedPackGraph graph,
        ProjectConfiguration configuration,
        ResolvedPackParameters parameters,
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources,
        CancellationToken cancellationToken
    )
    {
        var groups = new Dictionary<string, RequirementGroupBuilder>(StringComparer.Ordinal);
        foreach (var pack in graph.Packs)
        {
            var collected = await CollectPackAsync(
                projectDirectory,
                pack,
                configuration,
                parameters,
                groups,
                ignoredSources,
                cancellationToken
            );
            if (!collected.IsSuccess)
            {
                return ManifestOperationResult<Dictionary<string, RequirementGroupBuilder>>.Failure(
                    collected.Error ?? "Unable to collect external source requirements."
                );
            }
        }

        return ManifestOperationResult<Dictionary<string, RequirementGroupBuilder>>.Success(groups);
    }

    private async Task<ManifestOperationResult<bool>> CollectPackAsync(
        string projectDirectory,
        DiscoveredPack pack,
        ProjectConfiguration configuration,
        ResolvedPackParameters parameters,
        IDictionary<string, RequirementGroupBuilder> groups,
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources,
        CancellationToken cancellationToken
    )
    {
        var filesBySourceAlias = pack.Manifest.ManagedFiles.GroupBy(
            file => PackManagedFileSelector.Create(file).Value?.SourceAlias,
            StringComparer.Ordinal
        );
        foreach (var groupedFiles in filesBySourceAlias)
        {
            if (groupedFiles.Key is not { } alias)
            {
                continue;
            }

            var collected = await CollectAliasAsync(
                projectDirectory,
                pack,
                configuration,
                alias,
                groupedFiles,
                parameters,
                groups,
                ignoredSources,
                cancellationToken
            );
            if (!collected.IsSuccess)
            {
                return collected;
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    private async Task<ManifestOperationResult<bool>> CollectAliasAsync(
        string projectDirectory,
        DiscoveredPack pack,
        ProjectConfiguration configuration,
        string alias,
        IEnumerable<PackManifest.PackManagedFile> managedFiles,
        ResolvedPackParameters parameters,
        IDictionary<string, RequirementGroupBuilder> groups,
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources,
        CancellationToken cancellationToken
    )
    {
        var selected = CountSelected(managedFiles, parameters);
        if (!selected.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                selected.Error ?? "Unable to evaluate managed-file condition."
            );
        }

        var selectedCount = selected.Value;
        if (selectedCount == 0)
        {
            return ManifestOperationResult<bool>.Success(true);
        }

        if (!pack.Manifest.Sources.TryGetValue(alias, out var declaration))
        {
            return ManifestOperationResult<bool>.Failure(
                $"Pack '{pack.Manifest.Id}' references undeclared source alias '{alias}'."
            );
        }

        var ignoredSource = FindIgnoredConfiguredSource(declaration, configuration, ignoredSources);
        if (ignoredSource is not null)
        {
            return ManifestOperationResult<bool>.Failure(
                $"Pack '{pack.Manifest.Id}' external source '{alias}' requires locally ignored source '{ignoredSource.Name}'. Run 'luna sources unignore {ignoredSource.Name}' to continue."
            );
        }

        var policy = EvaluatePolicy(configuration, pack, alias, declaration);
        if (!policy.IsSuccess)
        {
            return policy;
        }

        var authorization = await transportPolicy.AuthorizeAsync(
            projectDirectory,
            declaration.Url,
            alias
        );
        if (!authorization.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                authorization.Error ?? $"Unable to authorize external source '{alias}'."
            );
        }
        var transportMode = authorization.Value;

        var canonical = await gitRefResolver.ResolveCanonicalRefAsync(
            declaration.Url,
            declaration.Ref,
            timeout: null,
            cancellationToken,
            transportMode,
            alias
        );
        if (canonical.Value is not { } canonicalRef)
        {
            return ManifestOperationResult<bool>.Failure(
                canonical.Error ?? $"Unable to resolve source '{alias}'."
            );
        }

        var fingerprintResult = SourceIdentityNormalizer.CreateGit(
            declaration.Url,
            canonicalRef.CanonicalRef,
            declaration.Path
        );
        if (fingerprintResult.Value is not { } fingerprint)
        {
            return ManifestOperationResult<bool>.Failure(
                fingerprintResult.Error ?? $"Unable to normalize source '{alias}'."
            );
        }

        AddRequirement(pack, alias, declaration, fingerprint, selectedCount, groups);
        return ManifestOperationResult<bool>.Success(true);
    }

    private ManifestOperationResult<bool> EvaluatePolicy(
        ProjectConfiguration configuration,
        DiscoveredPack pack,
        string alias,
        PackManifest.PackSource declaration
    )
    {
        var declaredSource = new ProjectConfiguration.GitSource
        {
            Name = alias,
            Url = declaration.Url,
            Ref = declaration.Ref,
            Path = declaration.Path,
        };
        var policy = _policyEvaluator.EvaluateSource(
            configuration,
            declaredSource,
            $"external source {alias} for pack {pack.Manifest.Id}@{pack.Manifest.Version}",
            declaration.Ref
        );
        if (policy.Value is not { } policyEvaluation)
        {
            return ManifestOperationResult<bool>.Failure(
                policy.Error ?? $"Unable to evaluate external source '{alias}' policy."
            );
        }

        return policyEvaluation.HasBlockingFindings
            ? ManifestOperationResult<bool>.Failure(
                ProjectPolicyFormatter.FormatFailure(policyEvaluation),
                new PackPlanRejection(PackPlanRejectionKind.PolicyDenied)
                {
                    Policy = policyEvaluation,
                }
            )
            : ManifestOperationResult<bool>.Success(true);
    }

    private static ProjectConfiguration.GitSource? FindIgnoredConfiguredSource(
        PackManifest.PackSource declaration,
        ProjectConfiguration configuration,
        IReadOnlyCollection<ConfiguredSourceIdentity>? ignoredSources
    )
    {
        if (ignoredSources is not { Count: > 0 })
        {
            return null;
        }

        var declaredFingerprint = SourceIdentityNormalizer.CreateGit(
            declaration.Url,
            declaration.Ref,
            declaration.Path
        );
        if (declaredFingerprint.Value is not { } fingerprint)
        {
            return null;
        }

        foreach (var source in configuration.Sources.OfType<ProjectConfiguration.GitSource>())
        {
            var configuredFingerprint = SourceIdentityNormalizer.Create(source);
            if (
                configuredFingerprint.Value is { } configured
                && configured == fingerprint
                && ignoredSources.Contains(ConfiguredSourceIdentity.Create(source))
            )
            {
                return source;
            }
        }

        return null;
    }

    private static ManifestOperationResult<int> CountSelected(
        IEnumerable<PackManifest.PackManagedFile> managedFiles,
        ResolvedPackParameters parameters
    )
    {
        var selectedCount = 0;
        foreach (var file in managedFiles)
        {
            var selected = IsSelected(file, parameters);
            if (!selected.IsSuccess)
            {
                return ManifestOperationResult<int>.Failure(
                    selected.Error ?? "Unable to evaluate managed-file condition."
                );
            }

            selectedCount += selected.Value ? 1 : 0;
        }

        return ManifestOperationResult<int>.Success(selectedCount);
    }

    private static void AddRequirement(
        DiscoveredPack pack,
        string alias,
        PackManifest.PackSource declaration,
        SourceFingerprint fingerprint,
        int selectedCount,
        IDictionary<string, RequirementGroupBuilder> groups
    )
    {
        if (!groups.TryGetValue(fingerprint.Value, out var group))
        {
            group = new RequirementGroupBuilder(
                fingerprint,
                new ProjectConfiguration.GitSource
                {
                    Name = alias,
                    Url = declaration.Url,
                    Ref = fingerprint.Ref,
                    Path = ProjectPath.NormalizeOptional(declaration.Path)?.Trim('/'),
                }
            );
            groups.Add(fingerprint.Value, group);
        }

        group.Uses.Add(
            new ExternalSourceRequirementUse(
                pack.Manifest.Id,
                pack.Manifest.Version,
                alias,
                declaration.Description,
                selectedCount
            )
        );
    }

    private static ManifestOperationResult<bool> IsSelected(
        PackManifest.PackManagedFile managedFile,
        ResolvedPackParameters parameters
    )
    {
        if (managedFile.Condition is null)
        {
            return ManifestOperationResult<bool>.Success(true);
        }

        var parsed = ManagedFileConditionParser.Parse(
            managedFile.Condition,
            parameters.Declarations
        );
        return parsed.Value is { } condition
            ? ManifestOperationResult<bool>.Success(condition.Evaluate(parameters.Values))
            : ManifestOperationResult<bool>.Failure(
                parsed.Error ?? "Unable to parse managed-file condition."
            );
    }

    private static ManifestOperationResult<WorkspaceSourceIndex> CreateWorkspaceSourceIndex(
        ProjectConfiguration configuration
    )
    {
        var byFingerprint = new Dictionary<string, WorkspaceSource>(StringComparer.Ordinal);
        var byName = new Dictionary<string, WorkspaceSource>(StringComparer.Ordinal);
        foreach (var source in configuration.Sources)
        {
            var created = SourceIdentityNormalizer.Create(source);
            if (created.Value is not { } fingerprint)
            {
                return ManifestOperationResult<WorkspaceSourceIndex>.Failure(
                    created.Error ?? $"Unable to normalize workspace source '{source.Name}'."
                );
            }

            var indexed = new WorkspaceSource(source.Name, fingerprint);
            if (!byFingerprint.TryAdd(fingerprint.Value, indexed))
            {
                return ManifestOperationResult<WorkspaceSourceIndex>.Failure(
                    $"Workspace source fingerprint '{fingerprint}' is configured more than once."
                );
            }

            byName[source.Name] = indexed;
        }

        return ManifestOperationResult<WorkspaceSourceIndex>.Success(
            new WorkspaceSourceIndex(byFingerprint, byName)
        );
    }

    private static string SelectProposedIdentifier(
        ResolvedPackGraph graph,
        IReadOnlyList<ExternalSourceRequirementUse> uses
    ) =>
        uses.OrderBy(use => graph.RootPackIds?.Contains(use.PackId) is true ? 0 : 1)
            .ThenBy(use => use.PackId, StringComparer.Ordinal)
            .ThenBy(use => use.Alias, StringComparer.Ordinal)
            .First()
            .Alias;

    private sealed class RequirementGroupBuilder(
        SourceFingerprint fingerprint,
        ProjectConfiguration.GitSource source
    )
    {
        public SourceFingerprint Fingerprint { get; } = fingerprint;

        public ProjectConfiguration.GitSource Source { get; } = source;

        public List<ExternalSourceRequirementUse> Uses { get; } = [];

        public ExternalSourceRequirementGroup ToPlan(
            string workspaceSourceName,
            bool isExisting,
            string? identifierConflict
        ) =>
            new(
                Fingerprint,
                Source with
                {
                    Name = workspaceSourceName,
                },
                [
                    .. Uses.OrderBy(use => use.PackId, StringComparer.Ordinal)
                        .ThenBy(use => use.Alias, StringComparer.Ordinal),
                ],
                workspaceSourceName,
                isExisting,
                identifierConflict
            );
    }

    private sealed record WorkspaceSource(string Name, SourceFingerprint Fingerprint);

    private sealed record WorkspaceSourceIndex(
        IReadOnlyDictionary<string, WorkspaceSource> ByFingerprint,
        IReadOnlyDictionary<string, WorkspaceSource> ByName
    );
}
