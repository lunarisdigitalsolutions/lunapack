using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Policy;

namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// Says why a lifecycle plan was rejected, next to the message for people.
/// </summary>
/// <param name="Subject">
/// The project-relative target, pack ID, source name, or parameter name that the kind is about.
/// </param>
/// <param name="Owner">The current owner of the target, when it has one.</param>
internal sealed record PackPlanRejection(
    PackPlanRejectionKind Kind,
    string? Subject = null,
    ManagedRootOwner? Owner = null
)
{
    /// <summary>
    /// Gets the evaluation that blocked the plan when the kind is
    /// <see cref="PackPlanRejectionKind.PolicyDenied"/>.
    /// </summary>
    public ProjectPolicyEvaluation? Policy { get; init; }
}
