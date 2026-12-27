using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.UnitTests.TestSupport;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Application;

public sealed class SourceProgressReporterTests
{
    [Test]
    public async Task SlowSource_WhenPhaseChanges_ReportsOnTicksAndStopsWhenDone()
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var fetched = new TaskCompletionSource();
        var validating = new TaskCompletionSource();
        var validated = new TaskCompletionSource();

        var result = progress.TrackAsync("shared-packs", SourcePhase.ResolveGitRef, async () =>
        {
            await fetched.Task;
            progress.SetPhase(SourcePhase.ValidateGitContent, total: 4);
            progress.SetCompleted(2);
            validating.SetResult();
            await validated.Task;
            return ManifestOperationResult<int>.Success(42);
        });

        clock.Advance(TimeSpan.FromMilliseconds(1999));
        await Assert.That(output.ToString()).IsEmpty();
        clock.Advance(TimeSpan.FromMilliseconds(1));
        fetched.SetResult();
        await validating.Task;
        clock.Advance(TimeSpan.FromMilliseconds(999));
        await Assert.That(output.ToString()).DoesNotContain("Validate Git content");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        validated.SetResult();
        await Assert.That((await result).Value).IsEqualTo(42);
        clock.Advance(TimeSpan.FromSeconds(10));

        await Assert
            .That(output.ToString())
            .IsEqualTo(
                $"Source shared-packs: Resolve Git ref (2s){Environment.NewLine}Source shared-packs: Validate Git content (3s; 2/4){Environment.NewLine}"
            );
    }

    [Test]
    public async Task ConcurrentSources_WhenSlow_ShareOneRefreshAndPauseDuringPrompt()
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var complete = new TaskCompletionSource<ManifestOperationResult<int>>();
        var git = progress.TrackAsync("git", SourcePhase.ResolveGitRef, () => complete.Task);
        var oci = progress.TrackAsync("oci", SourcePhase.ListOciTags, () => complete.Task);
        clock.Advance(TimeSpan.FromSeconds(2));
        using (progress.Suspend())
        {
            clock.Advance(TimeSpan.FromSeconds(2));
        }
        clock.Advance(TimeSpan.FromSeconds(1));
        complete.SetResult(ManifestOperationResult<int>.Success(1));
        await Task.WhenAll(git, oci);

        await Assert
            .That(output.ToString())
            .IsEqualTo(
                $"Source git: Resolve Git ref (2s){Environment.NewLine}Source oci: List OCI tags (5s){Environment.NewLine}"
            );
    }

    [Test]
    public async Task ConcurrentSuspensions_WhenOneEnds_KeepGuidanceAndUpdatesPaused()
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var completion = new TaskCompletionSource<ManifestOperationResult<int>>();
        var slow = progress.TrackAsync("slow", SourcePhase.ListOciTags, () => completion.Task);
        var first = progress.Suspend();
        var second = progress.Suspend();
        await progress.TrackAsync("failed", SourcePhase.DownloadOciContent, () =>
            Task.FromResult(ManifestOperationResult<int>.Failure("failed"))
        );

        first?.Dispose();
        clock.Advance(TimeSpan.FromSeconds(3));
        await Assert.That(output.ToString()).IsEmpty();
        second?.Dispose();
        await Assert
            .That(output.ToString())
            .Contains("Source failed: Download OCI content did not complete.");
        clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.That(output.ToString()).Contains("Source slow: List OCI tags (4s)");
        completion.SetResult(ManifestOperationResult<int>.Success(1));
        await slow;
    }

    [Test]
    [Arguments(null)]
    [Arguments(@"C:\private\repository")]
    [Arguments("ssh://alice:secret@example.com/repo?credential=secret")]
    [Arguments("nasty\n[markup]")]
    public async Task SlowSource_WhenProviderFails_UsesOnlySafeAliasAndGuidance(string? alias)
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var expected = ManifestOperationResult<int>.Failure(
            "Git timed out: https://alice:secret@host/path?token=secret"
        );
        var result = await progress.TrackAsync(alias, SourcePhase.FetchGitContent, () =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.FromResult(expected);
        });
        clock.Advance(TimeSpan.FromSeconds(10));

        await Assert.That(result).IsEqualTo(expected);
        await Assert
            .That(output.ToString())
            .IsEqualTo(
                $"Source (unnamed): Fetch Git content (2s){Environment.NewLine}Source (unnamed): Fetch Git content did not complete. Check repository access and network connectivity before retrying.{Environment.NewLine}"
            );
    }

    [Test]
    public async Task SlowSource_WhenCancelled_PreservesCancellationAndStopsTimer()
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        using var cancellation = new CancellationTokenSource();
        var cancel = new TaskCompletionSource();
        var work = progress.TrackAsync<int>("registry", SourcePhase.DownloadOciContent, async () =>
        {
            await cancel.Task;
            cancellation.Token.ThrowIfCancellationRequested();
            return ManifestOperationResult<int>.Success(1);
        });
        clock.Advance(TimeSpan.FromSeconds(2));
        cancellation.Cancel();
        cancel.SetResult();

        await Assert.That(async () => await work).Throws<OperationCanceledException>();
        clock.Advance(TimeSpan.FromSeconds(10));
        await Assert
            .That(output.ToString())
            .IsEqualTo(
                $"Source registry: Download OCI content (2s){Environment.NewLine}Source registry: Download OCI content was cancelled. Check registry access, network connectivity, and local disk space.{Environment.NewLine}"
            );
    }

    [Test]
    public async Task FastSource_WhenSuccessful_WritesNothing()
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        await progress.TrackAsync("registry", SourcePhase.ReadOciManifest, () =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(1999));
            return Task.FromResult(ManifestOperationResult<int>.Success(1));
        });
        clock.Advance(TimeSpan.FromSeconds(10));
        await Assert.That(output.ToString()).IsEmpty();
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, true, false)]
    [Arguments(true, false, true)]
    public async Task Invocation_WhenRedirectedJsonOrQuiet_DoesNotPrintUpdates(
        bool interactive,
        bool json,
        bool quiet
    )
    {
        using var output = new StringWriter();
        using var errors = new StringWriter();
        using var clock = new ProgressClock();
        var ansi = new SpectreTestConsole();
        ansi.Profile.Capabilities.Interactive = true;
        var streams = CliInvocationStreams.Create(
            json ? ["discover", "--format", "json"] : ["discover"],
            ansi,
            output,
            errors
        );
        await Assert.That(streams.HasInteractiveTerminal).IsFalse();

        // Simulate a terminal for the JSON and quiet cases, independently of the test host.
        using var progress = (
            streams with
            {
                HasInteractiveTerminal = interactive,
            }
        ).CreateSourceProgress(quiet ? CliLogLevel.Error : CliLogLevel.Info, clock);
        await progress.TrackAsync("registry", SourcePhase.ListOciTags, () =>
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            return Task.FromResult(ManifestOperationResult<int>.Success(1));
        });
        await Assert.That(output.ToString()).IsEmpty();
        await Assert.That(errors.ToString()).IsEmpty();
    }
}
