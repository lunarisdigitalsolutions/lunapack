using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Records what planning determined, so that a rejected plan can still show it.
/// </summary>
internal sealed class PackPlanTrace
{
    private readonly List<ProjectPolicyEvaluation> _policyEvaluations = [];

    public ProjectState? State { get; set; }

    /// <summary>Gets or sets the packs that remain after conditions were evaluated.</summary>
    public ResolvedPackGraph? Graph { get; set; }

    public ExternalSourceRequirementPlan? ExternalSources { get; set; }

    public PackUpdatePlan? UpdatePlan { get; set; }

    public IReadOnlyList<ProjectLockFile.ResolvedPack> RemovedPacks { get; set; } = [];

    /// <summary>
    /// Gets or sets the pack to uninstall when another pack requires it, so that it stays.
    /// </summary>
    public ProjectLockFile.ResolvedPack? KeptDependency { get; set; }

    public IReadOnlyList<ProjectPolicyEvaluation> PolicyEvaluations => _policyEvaluations;

    /// <summary>
    /// Gets or sets a value indicating whether every source of the operation was checked against
    /// project policy.
    /// </summary>
    public bool IsPolicyComplete { get; set; }

    public void AddPolicy(ProjectPolicyEvaluation evaluation) => _policyEvaluations.Add(evaluation);
}
