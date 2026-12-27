using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Application.CommandExecution;

internal sealed record ManifestOperationResult<T>(
    T? Value,
    string? Error,
    ManifestOperationErrorKind ErrorKind
)
{
    public bool IsSuccess => Error is null;

    /// <summary>
    /// Gets why a lifecycle plan was rejected, when the failure is a planning decision.
    /// </summary>
    public PackPlanRejection? Rejection { get; init; }

    public static ManifestOperationResult<T> Failure(
        string error,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General
    ) => new(default, error, errorKind);

    public static ManifestOperationResult<T> Failure(string error, PackPlanRejection rejection) =>
        Failure(error) with
        {
            Rejection = rejection,
        };

    /// <summary>
    /// Passes on the message and the rejection of a failed step.
    /// </summary>
    public static ManifestOperationResult<T> FailureFrom<TCause>(
        ManifestOperationResult<TCause> cause,
        string fallbackError,
        ManifestOperationErrorKind errorKind = ManifestOperationErrorKind.General
    ) => Failure(cause.Error ?? fallbackError, errorKind) with { Rejection = cause.Rejection };

    public static ManifestOperationResult<T> Success(T value) =>
        new(value, null, ManifestOperationErrorKind.General);
}
