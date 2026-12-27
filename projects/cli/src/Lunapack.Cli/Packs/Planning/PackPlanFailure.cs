namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// A plan that the command would refuse.
/// </summary>
/// <param name="Rejection">The typed reason, or null when the failure has none.</param>
internal sealed record PackPlanFailure(PackPlanRejection? Rejection);
