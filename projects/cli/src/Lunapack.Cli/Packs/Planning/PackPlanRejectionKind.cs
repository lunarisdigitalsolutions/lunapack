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

    /// <summary>The pack exists, but only other packs can require it.</summary>
    PackNotDirectlyInstallable,
    ParameterRequired,
    HiddenCharacters,

    /// <summary>The resulting project state fails the checks that precede a save.</summary>
    InvalidState,
    PolicyDenied,
}
