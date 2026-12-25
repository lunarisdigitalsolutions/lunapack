namespace Lunapack.Cli.Packs.Planning;

/// <summary>
/// The decision that stopped a lifecycle plan.
/// </summary>
internal enum PackPlanRejectionKind
{
    UnmanagedTarget,
    ModifiedTarget,
    OwnedTarget,

    /// <summary>The strategy of the managed file does not replace an existing target.</summary>
    ExistingTarget,
    FailedMerge,
    SourceIdentifierConflict,
    SourceApprovalRequired,
    SourceDrift,
    PackAlreadyInstalled,
    PackNotInstalled,
    PackVersionConflict,

    /// <summary>No configured source offers the pack, or one of the packs it requires.</summary>
    PackUnavailable,
    ParameterRequired,
    HiddenCharacters,
    PolicyDenied,
}
