namespace Lunapack.Cli.Application.CommandExecution;

internal enum ManifestOperationErrorKind
{
    General,
    InvalidPackRename,
    PackNotFound,
    ResourceLimitExceeded,
    SourceIntegrityMismatch,
}
