namespace Lunapack.Cli.Application.CommandExecution;

internal enum ManifestOperationErrorKind
{
    General,
    ExternalSourceApprovalRequired,
    InvalidPackRename,
    PackNotFound,
    ResourceLimitExceeded,
    SourceIntegrityMismatch,
}
