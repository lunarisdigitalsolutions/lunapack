using System.Diagnostics;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;
using SpectreTestConsole = Spectre.Console.Testing.TestConsole;

namespace Lunapack.Cli.UnitTests.Packs.Lifecycle;

public sealed class LifecycleHookExecutorTests
{
    [Test]
    public async Task CreateStartInfo_WhenConsoleIsInteractive_InheritsTerminalStreams()
    {
        using var workspace = new TestWorkspace();

        var startInfo = LifecycleHookExecutor.CreateStartInfo(
            workspace.Path,
            CreateInvocation(),
            isInteractive: true
        );

        await Assert.That(startInfo.RedirectStandardInput).IsFalse();
        await Assert.That(startInfo.RedirectStandardOutput).IsFalse();
        await Assert.That(startInfo.RedirectStandardError).IsFalse();
        await Assert.That(startInfo.CreateNoWindow).IsFalse();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Scenario_ConsoleModeConfiguresSupervisorStreams(bool isInteractive)
    {
        var ansiConsole = new SpectreTestConsole();
        ansiConsole.Profile.Capabilities.Interactive = isInteractive;
        var executor = new LifecycleHookExecutor(
            new FileSystem(),
            new CliConsole(ansiConsole, CliLogLevel.Info)
        );

        var startInfo = executor.CreateSupervisorStartInfo(
            Environment.CurrentDirectory,
            CreateInvocation(),
            Path.Combine(Path.GetTempPath(), "result.txt"),
            Path.Combine(Path.GetTempPath(), "control.txt")
        );

        await Assert.That(startInfo.RedirectStandardOutput).IsEqualTo(!isInteractive);
        await Assert.That(startInfo.RedirectStandardError).IsEqualTo(!isInteractive);
        await Assert.That(startInfo.CreateNoWindow).IsEqualTo(!isInteractive);
    }

    [Test]
    public async Task ExecuteAsync_WhenHookExitsNonzero_ReturnsFailureContext()
    {
        using var workspace = new TestWorkspace();
        var store = CreateHistoryStore(workspace);
        var result = await CreateExecutor(store)
            .ExecuteAsync(workspace.Path, CreateInvocation(ShellArgument, FailureCommand));
        var entry = (await store.LoadAsync()).RequireValue().Single();

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("exited with code 7");
        await Assert.That(entry.Outcome).IsEqualTo("failed");
        await Assert.That(entry.ExitCode).IsEqualTo(7);
    }

    [Test]
    public async Task ExecuteAsync_WhenCanceled_TerminatesProcessTreeAndReturnsFailure()
    {
        using var workspace = new TestWorkspace();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var store = CreateHistoryStore(workspace);

        var result = await CreateExecutor(store)
            .ExecuteAsync(
                workspace.Path,
                CreateInvocation(ShellArgument, LongRunningCommand),
                cancellation.Token
            );
        var entry = (await store.LoadAsync()).RequireValue().Single();

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("canceled");
        await Assert.That(entry.Outcome).IsEqualTo("canceled");
        await Assert.That(entry.ExitCode).IsNotNull();
    }

    [Test]
    [Category("IsolatedProcess")]
    [NotInParallel]
    public async Task ExecuteAsync_OnWindowsWhenCanceledAfterCmdStarts_AllowsImmediateWorkspaceDeletion()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("This regression test requires Windows.");
        }

        using var workspace = new TestWorkspace();
        using var cancellation = new CancellationTokenSource();
        const int descendantCount = 20;
        const string markerName = "cmd-started.txt";
        var markerPath = Path.Combine(workspace.Path, markerName);
        // cmd.exe output redirection holds each lock file without delete sharing.
        var command =
            $"(for /l %i in (1,1,{descendantCount}) do @start /b cmd.exe /d /c ping.exe -n 30 127.0.0.1 ^> holder-%i.lock) & echo started>{markerName} & ping.exe -n 30 127.0.0.1 > nul";
        var execution = CreateExecutor()
            .ExecuteAsync(
                workspace.Path,
                CreateInvocation(ShellArgument, command),
                cancellation.Token
            );
        bool cmdStarted;
        int heldFileCount;
        bool deleteBlocked;
        LifecycleHookExecutionResult result;
        TimeSpan cancellationElapsed;
        try
        {
            var setup = Stopwatch.StartNew();
            while (
                (!File.Exists(markerPath) || CountLockFiles(workspace.Path) < descendantCount)
                && !execution.IsCompleted
                && setup.Elapsed < TimeSpan.FromSeconds(10)
            )
            {
                await Task.Delay(10);
            }

            cmdStarted = File.Exists(markerPath);
            heldFileCount = CountLockFiles(workspace.Path);
            deleteBlocked = IsFileDeleteBlocked(Path.Combine(workspace.Path, "holder-1.lock"));
        }
        finally
        {
            var canceledAt = Stopwatch.GetTimestamp();
            cancellation.Cancel();
            result = await execution.WaitAsync(TimeSpan.FromSeconds(15));
            cancellationElapsed = Stopwatch.GetElapsedTime(canceledAt);
        }

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Outcome).IsEqualTo(LifecycleHookOutcome.Cancelled);
        await Assert.That(result.Error).Contains("canceled");
        await Assert.That(result.ExitCode).IsNotNull();
        await Assert.That(cmdStarted).IsTrue();
        await Assert.That(heldFileCount).IsEqualTo(descendantCount);
        await Assert.That(deleteBlocked).IsTrue();
        await Assert
            .That(cancellationElapsed < TimeSpan.FromSeconds(5))
            .IsTrue()
            .Because($"Cancellation took {cancellationElapsed}.");

        Directory.Delete(workspace.Path, recursive: true);
        await Assert.That(Directory.Exists(workspace.Path)).IsFalse();
    }

    [Test]
    [Category("IsolatedProcess")]
    [NotInParallel]
    public async Task DrainWindowsJobFromParentAsync_WhenForced_WaitsForLargeProcessTree()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip.Test("This regression test requires Windows.");
        }

        using var workspace = new TestWorkspace();
        const int descendantCount = 40;
        using var jobHandle = LifecycleHookContainment.CreateWindowsJobForSupervisor(
            Path.Combine(workspace.Path, "control.txt")
        );
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(ShellExecutable)
            {
                CreateNoWindow = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                WorkingDirectory = workspace.Path,
            },
        };
        process.StartInfo.ArgumentList.Add("/d");
        process.StartInfo.ArgumentList.Add("/q");
        process.Start();

        var assigned = false;
        var reaped = false;
        try
        {
            assigned = LifecycleHookWindowsNativeMethods.AssignProcessToJobObject(
                jobHandle!.DangerousGetHandle(),
                process.Handle
            );
            await Assert.That(assigned).IsTrue();
            await process.StandardInput.WriteLineAsync(
                $"for /l %i in (1,1,{descendantCount}) do @start /b cmd.exe /d /c ping.exe -n 30 127.0.0.1 ^> holder-%i.lock"
            );
            await process.StandardInput.WriteLineAsync("ping.exe -n 30 127.0.0.1 > nul");
            process.StandardInput.Close();
            await WaitForLockFilesAsync(workspace.Path, descendantCount, process);

            await Assert.That(CountLockFiles(workspace.Path)).IsEqualTo(descendantCount);
            await Assert
                .That(IsFileDeleteBlocked(Path.Combine(workspace.Path, "holder-1.lock")))
                .IsTrue();
            var drainElapsed = Stopwatch.StartNew();
            await LifecycleHookContainment
                .DrainWindowsJobFromParentAsync(jobHandle, forceTermination: true)
                .WaitAsync(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            drainElapsed.Stop();
            reaped = true;

            await Assert
                .That(drainElapsed.Elapsed < TimeSpan.FromSeconds(5))
                .IsTrue()
                .Because($"Forced job cleanup took {drainElapsed.Elapsed}.");
            Directory.Delete(workspace.Path, recursive: true);
            await Assert.That(Directory.Exists(workspace.Path)).IsFalse();
        }
        finally
        {
            if (!reaped)
            {
                if (assigned)
                {
                    await LifecycleHookContainment.DrainWindowsJobFromParentAsync(
                        jobHandle!,
                        forceTermination: true
                    );
                }
                else if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }

                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }

    [Test]
    [Category("IsolatedProcess")]
    [NotInParallel]
    public async Task ExecuteAsync_WhenCanceledAndDetachedDescendantRetainsOutput_ReturnsPromptly()
    {
        const string pythonExecutable = "/usr/bin/python3";
        if (!OperatingSystem.IsLinux() || !File.Exists(pythonExecutable))
        {
            Skip.Test("This regression test requires Linux and /usr/bin/python3.");
        }

        using var workspace = new TestWorkspace();
        var scriptPath = Path.Combine(workspace.Path, "detached-output.py");
        var readyPath = scriptPath + ".ready";
        await File.WriteAllTextAsync(
            scriptPath,
            """
            import os
            import pathlib
            import time

            first_child = os.fork()
            if first_child == 0:
                os.setsid()
                parent = os.getpid()
                second_child = os.fork()
                if second_child > 0:
                    os._exit(0)
                # Publish readiness after the grandchild has been reparented.
                while os.getppid() == parent:
                    time.sleep(0.01)
                print("detached child output", flush=True)
                pathlib.Path(__file__ + ".ready").touch()
                time.sleep(4)
                os._exit(0)

            os.waitpid(first_child, 0)
            time.sleep(30)
            """
        );
        using var cancellation = new CancellationTokenSource();
        var execution = CreateExecutor()
            .ExecuteAsync(
                workspace.Path,
                CreateInvocationWithExecutable(pythonExecutable, scriptPath),
                cancellation.Token
            );
        bool childReady;
        LifecycleHookExecutionResult result;
        TimeSpan cancellationElapsed;
        try
        {
            var setup = Stopwatch.StartNew();
            while (
                !File.Exists(readyPath)
                && !execution.IsCompleted
                && setup.Elapsed < TimeSpan.FromSeconds(5)
            )
            {
                await Task.Delay(10);
            }

            childReady = File.Exists(readyPath);
        }
        finally
        {
            var canceledAt = Stopwatch.GetTimestamp();
            cancellation.Cancel();
            result = await execution;
            cancellationElapsed = Stopwatch.GetElapsedTime(canceledAt);
        }

        await Assert
            .That(childReady)
            .IsTrue()
            .Because("the detached child must inherit the output pipe before cancellation");
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("canceled");
        await Assert
            .That(cancellationElapsed < TimeSpan.FromSeconds(3))
            .IsTrue()
            .Because($"Cancellation took {cancellationElapsed} with the output pipe inherited.");
    }

    [Test]
    public async Task ExecuteAsync_WhenProcessCannotStart_RecordsStartFailure()
    {
        using var workspace = new TestWorkspace();
        var store = CreateHistoryStore(workspace);
        var executable = Path.Combine(workspace.Path, "missing-tool");

        var result = await CreateExecutor(store)
            .ExecuteAsync(workspace.Path, CreateInvocationWithExecutable(executable));
        var entry = (await store.LoadAsync()).RequireValue().Single();

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(entry.Outcome).IsEqualTo("start-failed");
        await Assert.That(entry.ExitCode).IsNull();
        await Assert.That(entry.Executable).DoesNotContain(workspace.Path);
    }

    [Test]
    public async Task ExecuteAsync_WhenHookSucceeds_RecordsMetadataWithoutProjectPath()
    {
        using var workspace = new TestWorkspace();
        var store = CreateHistoryStore(workspace);
        var invocation = CreateInvocation(
            ShellArgument,
            SuccessCommand,
            "--project",
            workspace.Path
        );

        var result = await CreateExecutor(store).ExecuteAsync(workspace.Path, invocation);
        var entry = (await store.LoadAsync()).RequireValue().Single();

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(entry.Timestamp.Offset).IsEqualTo(TimeSpan.Zero);
        await Assert.That(entry.Event).IsEqualTo("preInstall");
        await Assert.That(entry.PackId).IsEqualTo("example");
        await Assert.That(entry.PackVersion).IsEqualTo("1.0.0");
        await Assert.That(entry.Outcome).IsEqualTo("succeeded");
        await Assert.That(entry.ExitCode).IsEqualTo(0);
        await Assert.That(entry.AuthorizationSource).IsEqualTo("scripts-run");
        await Assert.That(entry.DurationMilliseconds).IsGreaterThanOrEqualTo(0);
        await Assert.That(entry.Arguments).Contains("[PROJECT]");
        await Assert.That(entry.Executable).DoesNotContain(workspace.Path);
        await Assert.That(File.ReadAllText(store.HistoryPath)).DoesNotContain(workspace.Path);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ExecuteAsync_WhenHistoryWriteFails_PreservesHookResult(bool hookFails)
    {
        using var workspace = new TestWorkspace();
        var store = CreateHistoryStore(workspace);
        Directory.CreateDirectory(workspace.UserSettingsStore.SettingsDirectory);
        UserSettingsPathSecurity.Apply(
            workspace.UserSettingsStore.SettingsDirectory,
            directory: true
        );
        Directory.CreateDirectory(store.HistoryPath);
        var ansiConsole = new SpectreTestConsole();
        var console = new CliConsole(ansiConsole, CliLogLevel.Info);
        var command = hookFails ? FailureCommand : SuccessCommand;

        var result = await new LifecycleHookExecutor(
            workspace.FileSystem,
            console,
            store
        ).ExecuteAsync(workspace.Path, CreateInvocation(ShellArgument, command));

        await Assert.That(result.IsSuccess).IsEqualTo(!hookFails);
        await Assert.That(ansiConsole.Output).Contains("Unable to record lifecycle hook history");
    }

    [Test]
    public async Task ExecuteAsync_WhenOutputContainsLines_PreservesLineBreaks()
    {
        using var workspace = new TestWorkspace();
        var ansiConsole = new SpectreTestConsole();
        var command = OperatingSystem.IsWindows()
            ? "(echo first & echo second)"
            : "printf 'first\nsecond\n'";
        var result = await new LifecycleHookExecutor(
            workspace.FileSystem,
            new CliConsole(ansiConsole, CliLogLevel.Info)
        ).ExecuteAsync(workspace.Path, CreateInvocation(ShellArgument, command));

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(ansiConsole.Output).Contains("first");
        await Assert.That(ansiConsole.Output).Contains("second");
        await Assert.That(ansiConsole.Output).DoesNotContain("u000a");
        await Assert.That(ansiConsole.Output).DoesNotContain("u000d");
    }

    private static LifecycleHookExecutor CreateExecutor(
        LifecycleHookHistoryStore? historyStore = null
    ) => new(new FileSystem(), TestConsole.Create(), historyStore);

    private static int CountLockFiles(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "holder-*.lock").Count()
            : 0;

    private static async Task WaitForLockFilesAsync(
        string directory,
        int expectedCount,
        Process process
    )
    {
        var elapsed = Stopwatch.StartNew();
        while (
            CountLockFiles(directory) < expectedCount
            && !process.HasExited
            && elapsed.Elapsed < TimeSpan.FromSeconds(10)
        )
        {
            await Task.Delay(10);
        }
    }

    private static bool IsFileDeleteBlocked(string path)
    {
        try
        {
            File.Delete(path);
            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static LifecycleHookHistoryStore CreateHistoryStore(TestWorkspace workspace) =>
        new(workspace.FileSystem, workspace.UserSettingsStore.SettingsDirectory);

    private static ResolvedLifecycleHookInvocation CreateInvocation() =>
        CreateInvocationWithExecutable("executable");

    private static ResolvedLifecycleHookInvocation CreateInvocation(params string[] arguments) =>
        CreateInvocationWithExecutable(ShellExecutable, arguments);

    private static ResolvedLifecycleHookInvocation CreateInvocationWithExecutable(
        string executable,
        params string[] arguments
    )
    {
        var pack = new DiscoveredPack(
            "source",
            "source/example",
            new PackManifest { Id = "example", Version = "1.0.0" },
            "local",
            ConfiguredSourceIdentity.CreateLocal("source")
        );
        return new ResolvedLifecycleHookInvocation(
            new LifecycleHookInvocation(
                pack,
                LifecycleHook.PreInstall,
                new PackManifest.PackHook
                {
                    Type = "script",
                    Command = executable,
                    Arguments = [.. arguments],
                },
                null
            ),
            executable,
            LifecycleScriptAuthorizationSource.InvocationRun
        );
    }

    private static string ShellExecutable =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "cmd.exe")
            : "/bin/sh";

    private static string ShellArgument => OperatingSystem.IsWindows() ? "/c" : "-c";

    private static string FailureCommand => OperatingSystem.IsWindows() ? "exit /b 7" : "exit 7";

    private static string SuccessCommand => OperatingSystem.IsWindows() ? "exit /b 0" : "exit 0";

    private static string LongRunningCommand =>
        OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1 > nul" : "sleep 10";
}
