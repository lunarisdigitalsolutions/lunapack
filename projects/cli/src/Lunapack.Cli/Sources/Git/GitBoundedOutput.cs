using System.Text;
using Lunapack.Cli.Application.CommandExecution;

namespace Lunapack.Cli.Sources.Git;

/// <summary>
/// Applies the limits of a bounded Git read to captured output, so every process runner reports
/// a limit only when the output really exceeded it.
/// </summary>
internal static class GitBoundedOutput
{
    public static ManifestOperationResult<GitProcessOutput> ApplyByteLimit(
        ManifestOperationResult<GitProcessOutput> result,
        long byteLimit,
        string outputName
    ) =>
        result.Value is { } output
            ? CheckByteLimit(output, byteLimit, outputName) ?? result
            : result;

    public static ManifestOperationResult<GitProcessOutput> ApplyRecordLimits(
        ManifestOperationResult<GitProcessOutput> result,
        long recordLimit,
        string outputName,
        byte recordSeparator,
        long outputByteLimit,
        long? recordByteLimit
    )
    {
        if (result.Value is not { } output)
        {
            return result;
        }

        var records = output.StandardOutput.Split(
            (char)recordSeparator,
            StringSplitOptions.RemoveEmptyEntries
        );
        if (records.Length > recordLimit)
        {
            return LimitExceeded(
                $"{outputName} exceeds its {recordLimit} record limit (at least {records.Length} records read)."
            );
        }

        if (CheckByteLimit(output, outputByteLimit, outputName) is { } byteLimitFailure)
        {
            return byteLimitFailure;
        }

        return
            recordByteLimit is { } singleRecordByteLimit
            && records.Any(record => Encoding.UTF8.GetByteCount(record) > singleRecordByteLimit)
            ? LimitExceeded($"{outputName} record exceeds its {singleRecordByteLimit} byte limit.")
            : result;
    }

    private static ManifestOperationResult<GitProcessOutput>? CheckByteLimit(
        GitProcessOutput output,
        long byteLimit,
        string outputName
    )
    {
        var byteCount = Encoding.UTF8.GetByteCount(output.StandardOutput);
        if (byteCount > byteLimit)
        {
            return LimitExceeded(
                $"{outputName} exceeds its {byteLimit} byte limit (at least {byteCount} bytes read)."
            );
        }

        // A capture that stops below the limit is a defect of the process runner, not a limit
        // the source exceeded, so it must not be reported as one. GitProcessRunner cannot get
        // here, because it captures more than the limit. The branch is for a runner that relies
        // on the IGitProcessRunner defaults, which read through whatever RunAsync captured.
        return output.StandardOutputTruncated
            ? ManifestOperationResult<GitProcessOutput>.Failure(
                $"{outputName} was truncated after {byteCount} bytes, below its {byteLimit} byte limit, because the Git process runner captured less output than the limit allows."
            )
            : null;
    }

    private static ManifestOperationResult<GitProcessOutput> LimitExceeded(string error) =>
        ManifestOperationResult<GitProcessOutput>.Failure(
            error,
            ManifestOperationErrorKind.ResourceLimitExceeded
        );
}
