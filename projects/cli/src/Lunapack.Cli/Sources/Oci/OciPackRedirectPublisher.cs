using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Publishing;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Sources.Oci;

/// <summary>Publishes a redirect in the repository of each pack that a new pack replaces.</summary>
internal sealed class OciPackRedirectPublisher(
    IOciRegistryClient registryClient,
    OciSourceCredentialCoordinator credentialCoordinator
)
{
    private readonly OciPackRedirectStore _store = new(registryClient, credentialCoordinator);

    /// <param name="MissingIds">Earlier IDs that still need a redirect.</param>
    /// <param name="NeverPublishedIds">Earlier IDs that have no repository in the source.</param>
    internal sealed record Plan(
        IReadOnlyList<string> MissingIds,
        IReadOnlyList<string> NeverPublishedIds
    );

    private enum ReplacedRelease
    {
        Redirected,
        NeedsRedirect,
        NeverPublished,
    }

    /// <summary>
    /// Checks every replaced release before anything is published and returns the IDs that still
    /// need a redirect.
    /// </summary>
    public async Task<ManifestOperationResult<Plan>> PlanAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        OciPackRedirectStore.Location location,
        PackManifest pack,
        string versionTag,
        CancellationToken cancellationToken
    )
    {
        var replacedIds = pack.Replaces ?? [];
        if (replacedIds.Count == 0)
        {
            return ManifestOperationResult<Plan>.Success(new([], []));
        }

        if (pack.Draft)
        {
            return Failure(
                $"Draft pack '{pack.Id}@{pack.Version}' cannot replace published packs. Remove 'draft' or 'replaces'."
            );
        }

        var redirectTag = OciPackRedirectArtifact.CreateTag(versionTag);
        if (!redirectTag.IsSuccess)
        {
            return Failure(redirectTag.Error!);
        }

        var ownRedirect = await _store.ReadAsync(
            projectDirectory,
            source,
            location,
            pack.Id,
            versionTag,
            cancellationToken
        );
        if (ownRedirect.Value is not { } own)
        {
            return Failure(ownRedirect.Error!);
        }

        if (own.ReplacedBy is { } newerId)
        {
            return Failure(
                $"Pack '{pack.Id}@{pack.Version}' was already renamed to '{newerId}' in source '{source.Name}'."
            );
        }

        var missing = new List<string>();
        var neverPublished = new List<string>();
        foreach (var replacedId in replacedIds)
        {
            var release = await FindReplacedReleaseAsync(
                projectDirectory,
                source,
                location,
                pack,
                replacedId,
                versionTag,
                cancellationToken
            );
            if (!release.IsSuccess)
            {
                return Failure(release.Error!);
            }

            if (release.Value == ReplacedRelease.NeedsRedirect)
            {
                missing.Add(replacedId);
            }
            else if (release.Value == ReplacedRelease.NeverPublished)
            {
                neverPublished.Add(replacedId);
            }
        }

        var prepared = await PrepareRedirectsAsync(
            projectDirectory,
            source,
            location,
            pack,
            missing,
            cancellationToken
        );
        return prepared.IsSuccess
            ? ManifestOperationResult<Plan>.Success(new(missing, neverPublished))
            : Failure(prepared.Error!);
    }

    private async Task<ManifestOperationResult<bool>> PrepareRedirectsAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        OciPackRedirectStore.Location location,
        PackManifest pack,
        IReadOnlyList<string> replacedIds,
        CancellationToken cancellationToken
    )
    {
        foreach (var replacedId in replacedIds)
        {
            var prepared = await _store.PrepareAsync(
                projectDirectory,
                source,
                location,
                replacedId,
                pack.Id,
                pack.Version,
                cancellationToken
            );
            if (!prepared.IsSuccess)
            {
                return ManifestOperationResult<bool>.Failure(prepared.Error!);
            }
        }

        return ManifestOperationResult<bool>.Success(true);
    }

    /// <summary>Publishes the planned redirects after the new pack is available.</summary>
    public async Task<ManifestOperationResult<PackPublicationResult>> PublishAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        OciPackRedirectStore.Location location,
        PackManifest pack,
        Plan plan,
        PackPublicationResult publication,
        CancellationToken cancellationToken
    )
    {
        var completed = new List<string>();
        var failures = new List<string>();
        foreach (var replacedId in plan.MissingIds)
        {
            var redirect = await _store.PublishAsync(
                projectDirectory,
                source,
                location,
                replacedId,
                pack.Id,
                pack.Version,
                cancellationToken
            );
            if (redirect.IsSuccess)
            {
                completed.Add($"'{replacedId}'");
            }
            else
            {
                failures.Add($"'{replacedId}': {redirect.Error}");
            }
        }

        if (failures.Count > 0)
        {
            var finished =
                completed.Count == 0
                    ? string.Empty
                    : $" Finished redirects: {string.Join(", ", completed)}.";
            return ManifestOperationResult<PackPublicationResult>.Failure(
                $"Published '{pack.Id}@{pack.Version}', but not all redirects.{finished} Missing redirects: {string.Join("; ", failures)} Run the same publish command again to add them."
            );
        }

        // An ID without a repository has no release to redirect and no other versions to report.
        IReadOnlyList<string> redirectedIds =
        [
            .. (pack.Replaces ?? []).Except(plan.NeverPublishedIds, StringComparer.Ordinal),
        ];
        var warnings = new List<string>();
        foreach (var replacedId in redirectedIds)
        {
            var warning = await DescribeRemainingReleasesAsync(
                projectDirectory,
                source,
                location,
                pack.Id,
                replacedId,
                cancellationToken
            );
            if (warning is not null)
            {
                warnings.Add(warning);
            }
        }

        return ManifestOperationResult<PackPublicationResult>.Success(
            publication with
            {
                RedirectedIds = redirectedIds,
                Notes =
                [
                    .. plan.NeverPublishedIds.Select(replacedId =>
                        $"'{replacedId}' was never published in source '{source.Name}', so no redirect was added."
                    ),
                ],
                Warnings = warnings,
            }
        );
    }

    private async Task<ManifestOperationResult<ReplacedRelease>> FindReplacedReleaseAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        OciPackRedirectStore.Location location,
        PackManifest pack,
        string replacedId,
        string versionTag,
        CancellationToken cancellationToken
    )
    {
        var existing = await _store.ReadAsync(
            projectDirectory,
            source,
            location,
            replacedId,
            versionTag,
            cancellationToken
        );
        if (existing.Value is not { } redirect)
        {
            return ManifestOperationResult<ReplacedRelease>.Failure(existing.Error!);
        }

        if (redirect.ReplacedBy is { } replacedBy)
        {
            // After a second rename, the first redirect leads to this pack through the second.
            return
                string.Equals(replacedBy, pack.Id, StringComparison.Ordinal)
                || pack.Replaces!.Contains(replacedBy, StringComparer.Ordinal)
                ? ManifestOperationResult<ReplacedRelease>.Success(ReplacedRelease.Redirected)
                : ManifestOperationResult<ReplacedRelease>.Failure(
                    $"Pack '{replacedId}@{pack.Version}' already redirects to '{replacedBy}' in source '{source.Name}'. Add '{replacedBy}' to 'replaces' when '{pack.Id}' replaces it too."
                );
        }

        var repository = OciRepositoryTagMapper.CreateRepository(source, replacedId);
        if (repository.Value is not { } repositoryName)
        {
            return ManifestOperationResult<ReplacedRelease>.Failure(repository.Error!);
        }

        var release = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.ResolveManifestAsync(
                    location.Registry,
                    repositoryName,
                    versionTag,
                    credential,
                    location.PartitionId,
                    cancellationToken
                ),
            cancellationToken
        );
        if (release.IsSuccess)
        {
            return ManifestOperationResult<ReplacedRelease>.Success(ReplacedRelease.NeedsRedirect);
        }

        var isNotFound = release.Failure?.Kind == OciRegistryFailureKind.NotFound;
        if (
            isNotFound
            && await HasNoRepositoryAsync(
                projectDirectory,
                source,
                location,
                repositoryName,
                cancellationToken
            )
        )
        {
            return ManifestOperationResult<ReplacedRelease>.Success(ReplacedRelease.NeverPublished);
        }

        return ManifestOperationResult<ReplacedRelease>.Failure(
            isNotFound
                ? $"Pack '{pack.Id}@{pack.Version}' replaces '{replacedId}', but '{replacedId}@{pack.Version}' is not published in source '{source.Name}'. A rename applies to the same version only."
                : $"OCI source '{source.Name}' repository '{repositoryName}': Unable to check the replaced release '{versionTag}'. {release.Failure?.Message}"
        );
    }

    /// <summary>
    /// Returns true only when the registry reports that the repository is unknown or has no tags.
    /// A missing manifest alone does not show this, because registries answer it the same way for
    /// a missing tag and for a missing repository. Any other answer counts as an existing
    /// repository, so that a wrong version is still reported.
    /// </summary>
    private async Task<bool> HasNoRepositoryAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        OciPackRedirectStore.Location location,
        string repository,
        CancellationToken cancellationToken
    )
    {
        var listed = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.ListTagsAsync(
                    location.Registry,
                    repository,
                    credential,
                    location.PartitionId,
                    ResourceLimits.Default.FilesPerGraph,
                    CatalogManifestBudget.MaximumManifestBytes,
                    cancellationToken
                ),
            cancellationToken
        );
        return listed.Value is { } tags
            ? tags.Count == 0
            : listed.Failure?.Kind == OciRegistryFailureKind.NotFound;
    }

    private async Task<string?> DescribeRemainingReleasesAsync(
        string projectDirectory,
        ProjectConfiguration.OciSource source,
        OciPackRedirectStore.Location location,
        string packId,
        string replacedId,
        CancellationToken cancellationToken
    )
    {
        if (OciRepositoryTagMapper.CreateRepository(source, replacedId).Value is not { } repository)
        {
            return null;
        }

        var listed = await credentialCoordinator.ExecuteAsync(
            projectDirectory,
            source,
            credential =>
                registryClient.ListTagsAsync(
                    location.Registry,
                    repository,
                    credential,
                    location.PartitionId,
                    ResourceLimits.Default.FilesPerGraph,
                    CatalogManifestBudget.MaximumManifestBytes,
                    cancellationToken
                ),
            cancellationToken
        );
        if (listed.Value is not { } tags)
        {
            return $"Unable to check whether other versions of '{replacedId}' still need a rename: {listed.Failure?.Message}";
        }

        var redirected = tags.Select(OciPackRedirectArtifact.ReadVersionTag)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var remaining = tags.Where(tag => !redirected.Contains(tag))
            .Select(tag => OciRepositoryTagMapper.ReadVersion(tag).Value)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .ToList();
        return remaining.Count == 0
            ? null
            : $"These versions of '{replacedId}' are not renamed: {string.Join(", ", remaining)}. Publish the same versions of '{packId}' with 'replaces' to redirect them.";
    }

    private static ManifestOperationResult<Plan> Failure(string error) =>
        ManifestOperationResult<Plan>.Failure(error);
}
