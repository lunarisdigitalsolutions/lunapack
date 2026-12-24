using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.UnitTests.Sources.Git;

public sealed class GitBoundedOutputTests
{
    [Test]
    public async Task ApplyRecordLimits_WhenOutputExceedsByteLimit_ReportsLimitAndBytesRead()
    {
        var result = GitBoundedOutput.ApplyRecordLimits(
            Captured("first\0second\0", truncated: true),
            recordLimit: 10,
            "Test listing",
            recordSeparator: 0,
            outputByteLimit: 12,
            recordByteLimit: null
        );

        await Assert
            .That(result.Error)
            .IsEqualTo("Test listing exceeds its 12 byte limit (at least 13 bytes read).");
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
    }

    [Test]
    public async Task ApplyRecordLimits_WhenCaptureStopsBelowByteLimit_DoesNotReportLimitAsExceeded()
    {
        var result = GitBoundedOutput.ApplyRecordLimits(
            Captured("first\0second\0", truncated: true),
            recordLimit: 10,
            "Test listing",
            recordSeparator: 0,
            outputByteLimit: 1024,
            recordByteLimit: null
        );

        await Assert
            .That(result.Error)
            .IsEqualTo(
                "Test listing was truncated after 13 bytes, below its 1024 byte limit, because the Git process runner captured less output than the limit allows."
            );
        await Assert.That(result.ErrorKind).IsEqualTo(ManifestOperationErrorKind.General);
    }

    [Test]
    public async Task ApplyRecordLimits_WhenRecordCountExceedsLimit_ReportsRecordLimit()
    {
        var result = GitBoundedOutput.ApplyRecordLimits(
            Captured("first\0second\0", truncated: false),
            recordLimit: 1,
            "Test listing",
            recordSeparator: 0,
            outputByteLimit: 1024,
            recordByteLimit: null
        );

        await Assert
            .That(result.Error)
            .IsEqualTo("Test listing exceeds its 1 record limit (at least 2 records read).");
    }

    [Test]
    public async Task ApplyRecordLimits_WhenRecordExceedsByteLimit_ReportsRecordByteLimit()
    {
        var result = GitBoundedOutput.ApplyRecordLimits(
            Captured("first\0second\0", truncated: false),
            recordLimit: 10,
            "Test listing",
            recordSeparator: 0,
            outputByteLimit: 1024,
            recordByteLimit: 5
        );

        await Assert.That(result.Error).IsEqualTo("Test listing record exceeds its 5 byte limit.");
    }

    [Test]
    public async Task ApplyByteLimit_WhenCaptureStopsBelowByteLimit_DoesNotReportLimitAsExceeded()
    {
        var result = GitBoundedOutput.ApplyByteLimit(
            Captured("output", truncated: true),
            byteLimit: 1024,
            "Test output"
        );

        await Assert.That(result.Error).Contains("was truncated after 6 bytes");
        await Assert.That(result.ErrorKind).IsEqualTo(ManifestOperationErrorKind.General);
    }

    [Test]
    public async Task ApplyByteLimit_WhenOutputFitsLimit_ReturnsOutput()
    {
        var result = GitBoundedOutput.ApplyByteLimit(
            Captured("output", truncated: false),
            byteLimit: 6,
            "Test output"
        );

        await Assert.That(result.Value?.StandardOutput).IsEqualTo("output");
    }

    private static ManifestOperationResult<GitProcessOutput> Captured(
        string output,
        bool truncated
    ) =>
        ManifestOperationResult<GitProcessOutput>.Success(
            new GitProcessOutput(output, string.Empty, StandardOutputTruncated: truncated)
        );
}
