using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Policy;

internal sealed class ProjectPolicyEvaluator(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public ManifestOperationResult<ProjectPolicyEvaluation> EvaluateConfiguration(
        ProjectConfiguration configuration,
        ScriptExecutionMode? scriptMode = null
    )
    {
        var sources = new List<ProjectPolicySource>(configuration.Sources.Count);
        foreach (var source in configuration.Sources)
        {
            var created = ProjectPolicySource.Create(source, $"source {source.Name}");
            if (created.Value is not { } policySource)
            {
                return ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                    created.Error ?? $"Unable to evaluate source '{source.Name}'."
                );
            }

            sources.Add(policySource);
        }

        return Evaluate(configuration.Policy, sources, scriptMode);
    }

    public ManifestOperationResult<ProjectPolicyEvaluation> EvaluateSource(
        ProjectConfiguration configuration,
        ProjectConfiguration.Source source,
        string origin,
        string? effectiveRef = null,
        ScriptExecutionMode? scriptMode = null
    )
    {
        var created = ProjectPolicySource.Create(source, origin, effectiveRef);
        return created.Value is { } policySource
            ? Evaluate(configuration.Policy, [policySource], scriptMode)
            : ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                created.Error ?? $"Unable to evaluate policy source '{origin}'."
            );
    }

    public ManifestOperationResult<ProjectPolicyEvaluation> EvaluateState(ProjectState state)
    {
        var configured = EvaluateConfiguration(state.Configuration);
        if (!configured.IsSuccess)
        {
            return configured;
        }

        var lockedSources = new List<ProjectPolicySource>();
        foreach (var pack in state.LockFile.Packs)
        {
            var packOrigin = $"pack {pack.Id}@{pack.Version}";
            var packSource = AddLockedPackSource(pack, packOrigin, lockedSources);
            if (!packSource.IsSuccess)
            {
                return ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                    packSource.Error ?? $"Unable to evaluate pack '{pack.Id}' policy."
                );
            }

            foreach (var (alias, source) in pack.ExternalSources)
            {
                var created = ProjectPolicySource.CreateFromExternalFingerprint(
                    source.Fingerprint,
                    source.Ref,
                    $"external source {alias} for {packOrigin}"
                );
                if (created.Value is not { } externalSource)
                {
                    return ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                        created.Error ?? "Unable to evaluate external source policy."
                    );
                }

                lockedSources.Add(externalSource);
            }
        }

        foreach (var (name, link) in state.LockFile.Links)
        {
            var created = ProjectPolicySource.Create(
                link.SourceIdentity,
                $"link {name}",
                link.GitSource?.Ref
            );
            if (created.Value is not { } linkSource)
            {
                return ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                    created.Error ?? $"Unable to evaluate link '{name}' policy."
                );
            }

            lockedSources.Add(linkSource);
        }

        var locked = Evaluate(state.Configuration.Policy, lockedSources);
        return locked.Value is { } lockedEvaluation && configured.Value is { } configuredEvaluation
            ? ManifestOperationResult<ProjectPolicyEvaluation>.Success(
                ProjectPolicyEvaluation.Combine(configuredEvaluation, lockedEvaluation)
            )
            : ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                locked.Error ?? "Unable to evaluate locked policy evidence."
            );
    }

    public ManifestOperationResult<ProjectPolicyEvaluation> Evaluate(
        ProjectPolicy? policy,
        IReadOnlyList<ProjectPolicySource> sources,
        ScriptExecutionMode? scriptMode = null
    )
    {
        if (policy is null)
        {
            return ManifestOperationResult<ProjectPolicyEvaluation>.Success(
                ProjectPolicyEvaluation.Empty
            );
        }

        if (policy.Version != ProjectPolicy.CurrentVersion)
        {
            return ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                $"Project policy version '{policy.Version}' is not supported."
            );
        }

        var findings = new Dictionary<string, ProjectPolicyFinding>(StringComparer.Ordinal);
        foreach (var source in sources.OrderBy(source => source.Origin, StringComparer.Ordinal))
        {
            var evaluated = EvaluateSource(policy, source);
            if (!evaluated.IsSuccess)
            {
                return ManifestOperationResult<ProjectPolicyEvaluation>.Failure(
                    evaluated.Error ?? $"Unable to evaluate policy source '{source.Origin}'."
                );
            }

            if (evaluated.Value is { } evaluatedFindings)
            {
                AddDistinctFindings(findings, evaluatedFindings);
            }
        }

        if (scriptMode is not null && policy.Scripts?.AllowedModes is not null)
        {
            if (!policy.Scripts.AllowedModes.Contains(scriptMode.Value, StringComparer.Ordinal))
            {
                AddFinding(
                    findings,
                    policy,
                    ProjectPolicy.RuleCodes.ScriptModeNotAllowed,
                    $"script-mode:{scriptMode.Value}",
                    $"lifecycle script mode {scriptMode.Value}",
                    $"Script mode '{scriptMode.Value}' is not in the project's allowed policy modes"
                );
            }
        }

        return ManifestOperationResult<ProjectPolicyEvaluation>.Success(
            new ProjectPolicyEvaluation(
                policy.Enforcement ?? ProjectPolicy.EnforcementModes.Report,
                [
                    .. findings
                        .Values.OrderBy(finding => finding.Rule, StringComparer.Ordinal)
                        .ThenBy(finding => finding.Subject, StringComparer.Ordinal)
                        .ThenBy(finding => finding.Origin, StringComparer.Ordinal),
                ]
            )
        );
    }

    private ManifestOperationResult<IReadOnlyList<ProjectPolicyFinding>> EvaluateSource(
        ProjectPolicy policy,
        ProjectPolicySource source
    )
    {
        var findings = new Dictionary<string, ProjectPolicyFinding>(StringComparer.Ordinal);
        var denied = SelectorsMatch(policy.Sources?.Deny, source);
        if (!denied.IsSuccess)
        {
            return ManifestOperationResult<IReadOnlyList<ProjectPolicyFinding>>.Failure(
                denied.Error ?? "Unable to evaluate denied source policy."
            );
        }

        if (denied.Value)
        {
            AddFinding(
                findings,
                policy,
                ProjectPolicy.RuleCodes.SourceDenied,
                source.LocationSubject,
                source.Origin,
                "The source matches a project policy deny selector"
            );
        }
        else if (policy.Sources?.Allow is not null)
        {
            var allowed = SelectorsMatch(policy.Sources.Allow, source);
            if (!allowed.IsSuccess)
            {
                return ManifestOperationResult<IReadOnlyList<ProjectPolicyFinding>>.Failure(
                    allowed.Error ?? "Unable to evaluate allowed source policy."
                );
            }

            if (!allowed.Value)
            {
                AddFinding(
                    findings,
                    policy,
                    ProjectPolicy.RuleCodes.SourceNotAllowed,
                    source.LocationSubject,
                    source.Origin,
                    "The source does not match any project policy allow selector"
                );
            }
        }

        if (
            policy.Git?.RequireCommitPin is true
            && string.Equals(source.Type, SourceFingerprint.GitType, StringComparison.Ordinal)
            && !GitRefResolver.IsCommit(source.Ref)
        )
        {
            AddFinding(
                findings,
                policy,
                ProjectPolicy.RuleCodes.GitCommitPinRequired,
                source.PinSubject,
                source.Origin,
                "Git source policy requires a full 40- or 64-character commit ref"
            );
        }

        return ManifestOperationResult<IReadOnlyList<ProjectPolicyFinding>>.Success([
            .. findings.Values,
        ]);
    }

    private static ManifestOperationResult<bool> SelectorsMatch(
        List<ProjectPolicy.SourceSelector>? selectors,
        ProjectPolicySource source
    )
    {
        if (selectors is null || selectors.Count == 0)
        {
            return ManifestOperationResult<bool>.Success(false);
        }

        foreach (var selector in selectors)
        {
            var matched = SelectorMatches(selector, source);
            if (!matched.IsSuccess)
            {
                return matched;
            }

            if (matched.Value)
            {
                return ManifestOperationResult<bool>.Success(true);
            }
        }

        return ManifestOperationResult<bool>.Success(false);
    }

    private static ManifestOperationResult<bool> SelectorMatches(
        ProjectPolicy.SourceSelector selector,
        ProjectPolicySource source
    )
    {
        if (!string.Equals(selector.Type, source.Type, StringComparison.Ordinal))
        {
            return ManifestOperationResult<bool>.Success(false);
        }

        var location = NormalizeSelectorLocation(selector);
        if (!location.IsSuccess)
        {
            return ManifestOperationResult<bool>.Failure(
                location.Error ?? "Unable to normalize project policy selector."
            );
        }

        if (location.Value is not { } normalized)
        {
            return ManifestOperationResult<bool>.Failure(
                "Unable to normalize project policy selector."
            );
        }

        var locationMatches =
            normalized.Location is null
            || string.Equals(normalized.Location, source.Location, StringComparison.Ordinal);
        var pathMatches =
            normalized.Path is null
            || string.Equals(normalized.Path, source.Path, StringComparison.Ordinal);
        return ManifestOperationResult<bool>.Success(locationMatches && pathMatches);
    }

    private static ManifestOperationResult<NormalizedPolicySelector> NormalizeSelectorLocation(
        ProjectPolicy.SourceSelector selector
    ) =>
        selector.Type switch
        {
            "local" => NormalizeLocalSelector(selector),
            "git" => NormalizeGitSelector(selector),
            "oci" => NormalizeOciSelector(selector),
            _ => ManifestOperationResult<NormalizedPolicySelector>.Failure(
                $"Unsupported project policy source type '{selector.Type}'."
            ),
        };

    private static ManifestOperationResult<NormalizedPolicySelector> NormalizeLocalSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        if (selector.Path is null)
        {
            return ManifestOperationResult<NormalizedPolicySelector>.Success(new(null, null));
        }

        var normalized = SourceIdentityNormalizer.NormalizeLocalSourcePath(selector.Path);
        return normalized.Value is { } path
            ? ManifestOperationResult<NormalizedPolicySelector>.Success(new(path, null))
            : ManifestOperationResult<NormalizedPolicySelector>.Failure(
                normalized.Error ?? "Unable to normalize project policy local source path."
            );
    }

    private static ManifestOperationResult<NormalizedPolicySelector> NormalizeGitSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        string? repository = null;
        if (selector.Url is not null)
        {
            var normalizedRepository = SourceIdentityNormalizer.NormalizeRepository(selector.Url);
            if (normalizedRepository.Value is not { } location)
            {
                return ManifestOperationResult<NormalizedPolicySelector>.Failure(
                    normalizedRepository.Error ?? "Unable to normalize project policy Git URL."
                );
            }

            repository = location;
        }

        string? path = null;
        if (selector.Path is not null)
        {
            var normalizedPath = SourceIdentityNormalizer.NormalizeBasePath(selector.Path);
            if (normalizedPath.Value is not { } locationPath)
            {
                return ManifestOperationResult<NormalizedPolicySelector>.Failure(
                    normalizedPath.Error ?? "Unable to normalize project policy Git path."
                );
            }

            path = locationPath;
        }

        return ManifestOperationResult<NormalizedPolicySelector>.Success(
            new NormalizedPolicySelector(repository, path)
        );
    }

    private static ManifestOperationResult<NormalizedPolicySelector> NormalizeOciSelector(
        ProjectPolicy.SourceSelector selector
    )
    {
        if (selector.Url is { } url)
        {
            var location = SourceIdentityNormalizer.NormalizeOciLocation(url, selector.Path);
            return location.Value is { } normalized
                ? ManifestOperationResult<NormalizedPolicySelector>.Success(
                    new NormalizedPolicySelector(normalized.Url, normalized.Path)
                )
                : ManifestOperationResult<NormalizedPolicySelector>.Failure(
                    location.Error ?? "Unable to normalize project policy OCI location."
                );
        }

        var normalizedPath = SourceIdentityNormalizer.NormalizeOciRepositoryPath(selector.Path);
        return normalizedPath.Value is { } path
            ? ManifestOperationResult<NormalizedPolicySelector>.Success(
                new NormalizedPolicySelector(null, path)
            )
            : ManifestOperationResult<NormalizedPolicySelector>.Failure(
                normalizedPath.Error ?? "Unable to normalize project policy OCI path."
            );
    }

    private void AddFinding(
        IDictionary<string, ProjectPolicyFinding> findings,
        ProjectPolicy policy,
        string rule,
        string subject,
        string origin,
        string message
    )
    {
        var waiver = FindActiveWaiver(policy, rule, subject);
        var finding = new ProjectPolicyFinding(
            rule,
            waiver is not null ? "info"
                : string.Equals(
                    policy.Enforcement ?? ProjectPolicy.EnforcementModes.Report,
                    ProjectPolicy.EnforcementModes.Block,
                    StringComparison.Ordinal
                )
                    ? "error"
                : "warning",
            subject,
            origin,
            message,
            waiver
        );
        AddDistinctFindings(findings, [finding]);
    }

    private ProjectPolicy.Waiver? FindActiveWaiver(
        ProjectPolicy policy,
        string rule,
        string subject
    )
    {
        if (policy.Waivers is null)
        {
            return null;
        }

        var today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        return policy.Waivers.FirstOrDefault(waiver =>
            string.Equals(waiver.Rule, rule, StringComparison.Ordinal)
            && string.Equals(waiver.Subject, subject, StringComparison.Ordinal)
            && DateOnly.TryParseExact(
                waiver.ExpiresOn,
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var expiration
            )
            && expiration >= today
        );
    }

    private static void AddDistinctFindings(
        IDictionary<string, ProjectPolicyFinding> findings,
        IEnumerable<ProjectPolicyFinding> candidates
    )
    {
        foreach (var candidate in candidates)
        {
            var key = $"{candidate.Rule}\0{candidate.Subject}";
            if (
                !findings.TryGetValue(key, out var current)
                || string.Compare(candidate.Origin, current.Origin, StringComparison.Ordinal) < 0
            )
            {
                findings[key] = candidate;
            }
        }
    }

    private static ManifestOperationResult<bool> AddLockedPackSource(
        ProjectLockFile.ResolvedPack pack,
        string origin,
        List<ProjectPolicySource> sources
    )
    {
        if (pack.SourceIdentity is null)
        {
            return ManifestOperationResult<bool>.Success(true);
        }

        var created = ProjectPolicySource.Create(
            pack.SourceIdentity,
            origin,
            pack.GitSource?.Ref ?? pack.SourceIdentity.Ref
        );
        if (created.Value is not { } source)
        {
            return ManifestOperationResult<bool>.Failure(
                created.Error ?? $"Unable to normalize source for pack '{pack.Id}'."
            );
        }

        sources.Add(source);
        return ManifestOperationResult<bool>.Success(true);
    }

    private sealed record NormalizedPolicySelector(string? Location, string? Path);
}
