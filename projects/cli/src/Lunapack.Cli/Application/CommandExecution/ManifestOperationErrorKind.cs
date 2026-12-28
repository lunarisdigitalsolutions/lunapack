namespace Lunapack.Cli.Application.CommandExecution;

internal enum ManifestOperationErrorKind
{
    General,
    ExternalSourceApprovalRequired,
    InvalidPackRename,
    PackNotFound,

    /// <summary>The pack exists, but only other packs can require it.</summary>
    PackNotDirectlyInstallable,
    ResourceLimitExceeded,
    SourceIntegrityMismatch,
    UnsafeProjectStatePath,
}
