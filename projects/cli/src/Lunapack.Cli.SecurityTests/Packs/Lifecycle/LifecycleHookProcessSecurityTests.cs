using System.Diagnostics;
using System.Globalization;
using System.IO.Abstractions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Sources;
using Spectre.Console.Testing;

namespace Lunapack.Cli.SecurityTests.Packs.Lifecycle;

[Category("IsolatedProcess")]
[NotInParallel]
public sealed class LifecycleHookProcessSecurityTests
{
    private const string ChildProcessIdFileName = "child.pid";
    private const string RecordChildProcessId =
        "printf %s \"$child\" > child.pid.tmp && mv child.pid.tmp child.pid";

    [Test]
    public async Task Scenario_HookExitsNonzero_ReportsActualExitCode()
    {
        await RunInWorkspaceAsync(async projectDirectory =>
        {
            var (executor, _) = CreateExecutor();

            var result = await executor.ExecuteAsync(
                projectDirectory,
                CreateInvocation(ShellArgument, FailureCommand),
                CreatePolicy()
            );

            await Assert.That(result.Outcome).IsEqualTo(LifecycleHookOutcome.Failed);
            await Assert.That(result.Error).Contains("exited with code 7");
        });
    }

    [Test]
    public async Task Scenario_HookExceedsTimeout_ReturnsTimeout()
    {
        await RunInWorkspaceAsync(async projectDirectory =>
        {
            var (executor, _) = CreateExecutor();

            var result = await executor.ExecuteAsync(
                projectDirectory,
                CreateInvocation(ShellArgument, LongRunningCommand),
                CreatePolicy(timeoutSeconds: 1)
            );

            await Assert
                .That(result.Outcome)
                .IsEqualTo(LifecycleHookOutcome.TimedOut)
                .Because(result.Error ?? "No lifecycle error was returned.");
            await Assert.That(result.Error).Contains("exceeded its 1-second timeout");
        });
    }

    [Test]
    public async Task Scenario_HookInheritsSecret_WarnsByNameWithoutValue()
    {
        await RunInWorkspaceAsync(async projectDirectory =>
        {
            var secretName = CreateEnvironmentVariableName("SECRET");
            var outputName = CreateEnvironmentVariableName("OUTPUT");
            var secretValue = $"secret-{Guid.NewGuid():N}";
            var outputPath = Path.Combine(projectDirectory, "inherited.txt");
            var (executor, console) = CreateExecutor();
            await WithEnvironmentVariableAsync(
                secretName,
                secretValue,
                () =>
                    WithEnvironmentVariableAsync(
                        outputName,
                        outputPath,
                        async () =>
                        {
                            var result = await executor.ExecuteAsync(
                                projectDirectory,
                                CreateEnvironmentCaptureInvocation(secretName, outputName),
                                CreatePolicy()
                            );

                            await Assert.That(result.Error).IsNull();
                            await Assert.That(console.Output).Contains(secretName);
                            await Assert.That(console.Output).DoesNotContain(secretValue);
                            await Assert
                                .That(File.ReadAllText(outputPath).Trim())
                                .IsEqualTo(secretValue);
                        }
                    )
            );
        });
    }

    [Test]
    public async Task Scenario_EnvironmentNameContainsTerminalEscape_IsRenderedAsText()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await RunInWorkspaceAsync(async projectDirectory =>
        {
            var name = $"LUNAPACK_TEST_{Guid.NewGuid():N}\u001B[31m";
            var (executor, console) = CreateExecutor();
            await WithEnvironmentVariableAsync(
                name,
                "value",
                async () =>
                {
                    var result = await executor.ExecuteAsync(
                        projectDirectory,
                        CreateInvocation(ShellArgument, "exit 0"),
                        CreatePolicy()
                    );

                    await Assert.That(result.IsSuccess).IsTrue();
                    var renderedWarning = console.Output.ReplaceLineEndings(string.Empty);
                    await Assert.That(renderedWarning).Contains("\\u001B[31m");
                    await Assert.That(renderedWarning).DoesNotContain(name);
                }
            );
        });
    }

    [Test]
    public async Task Scenario_CallerCancelsRunningHook_TerminatesDescendant() =>
        await RunInWorkspaceAsync(projectDirectory =>
            AssertDescendantTerminatedAsync(
                projectDirectory,
                CreateDescendantInvocation(waitForChild: true),
                CreatePolicy(),
                LifecycleHookOutcome.Cancelled
            )
        );

    [Test]
    public async Task Scenario_RootExitsBeforeTimeout_TerminatesRemainingDescendant() =>
        await RunInWorkspaceAsync(projectDirectory =>
            AssertDescendantTerminatedAsync(
                projectDirectory,
                CreateDescendantInvocation(waitForChild: false),
                CreatePolicy(timeoutSeconds: 5),
                LifecycleHookOutcome.TimedOut
            )
        );

    [Test]
    public async Task Scenario_LinuxHookStartsDetachedDescendant_TerminationStillReachesIt()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/setsid"))
        {
            return;
        }

        await RunInWorkspaceAsync(projectDirectory =>
            AssertDescendantTerminatedAsync(
                projectDirectory,
                CreateInvocation(
                    ShellArgument,
                    $"/usr/bin/setsid sh -c 'child=$$; {RecordChildProcessId}; sleep 30' &"
                ),
                CreatePolicy(timeoutSeconds: 2),
                LifecycleHookOutcome.TimedOut
            )
        );
    }

    [Test]
    public async Task Scenario_MacHookStartsDetachedDescendant_TerminationStillReachesIt()
    {
        if (!OperatingSystem.IsMacOS() || !File.Exists("/usr/bin/perl"))
        {
            return;
        }

        const string perlScript = """
            POSIX::setsid();
            open(my $pid, ">", "child.pid.tmp") or die $!;
            print {$pid} $$;
            close($pid) or die $!;
            rename("child.pid.tmp", "child.pid") or die $!;
            sleep 30;
            """;
        await RunInWorkspaceAsync(projectDirectory =>
            AssertDescendantTerminatedAsync(
                projectDirectory,
                CreateInvocation(ShellArgument, $"/usr/bin/perl -MPOSIX -e '{perlScript}'"),
                CreatePolicy(timeoutSeconds: 2),
                LifecycleHookOutcome.TimedOut
            )
        );
    }

    private static async Task AssertDescendantTerminatedAsync(
        string projectDirectory,
        ResolvedLifecycleHookInvocation invocation,
        EffectiveLifecycleHookPolicy policy,
        LifecycleHookOutcome expectedOutcome
    )
    {
        var (executor, console) = CreateExecutor();
        var processIdPath = Path.Combine(projectDirectory, ChildProcessIdFileName);
        using var cancellation = new CancellationTokenSource();
        var execution = executor.ExecuteAsync(
            projectDirectory,
            invocation,
            policy,
            cancellation.Token
        );
        var childExited = false;
        try
        {
            var childProcessId = await WaitForChildProcessAsync(processIdPath, execution, console);
            if (expectedOutcome == LifecycleHookOutcome.Cancelled)
            {
                cancellation.Cancel();
            }

            var result = await execution;
            await Assert
                .That(result.Outcome)
                .IsEqualTo(expectedOutcome)
                .Because(result.Error ?? console.Output);
            await WaitForProcessExitAsync(childProcessId);
            childExited = true;
        }
        finally
        {
            try
            {
                cancellation.Cancel();
                await execution;
            }
            finally
            {
                if (!childExited)
                {
                    await StopProcessIfRunningAsync(processIdPath);
                }
            }
        }
    }

    private static (
        LifecycleHookExecutor Executor,
        Spectre.Console.Testing.TestConsole Console
    ) CreateExecutor()
    {
        var console = new Spectre.Console.Testing.TestConsole();
        console.Profile.Capabilities.Interactive = false;
        return (
            new LifecycleHookExecutor(new FileSystem(), new CliConsole(console, CliLogLevel.Info)),
            console
        );
    }

    private static EffectiveLifecycleHookPolicy CreatePolicy(
        int timeoutSeconds = LifecycleHookPolicyResolver.DefaultTimeoutSeconds
    )
    {
        var defaults = LifecycleHookPolicyResolver.Resolve(null, null, null);
        return defaults with { TimeoutSeconds = timeoutSeconds };
    }

    private static ResolvedLifecycleHookInvocation CreateInvocation(params string[] arguments) =>
        CreateInvocationForExecutable(ShellExecutable, arguments);

    private static ResolvedLifecycleHookInvocation CreateInvocationForExecutable(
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
            executable
        );
    }

    private static ResolvedLifecycleHookInvocation CreateEnvironmentCaptureInvocation(
        string secretName,
        string outputName
    ) =>
        OperatingSystem.IsWindows()
            ? CreateInvocationForExecutable(
                WindowsPowerShellExecutable,
                "-NoProfile",
                "-NonInteractive",
                "-Command",
                $"[IO.File]::WriteAllText($env:{outputName}, $env:{secretName})"
            )
            : CreateInvocation(ShellArgument, $"printf '%s' \"${secretName}\" > \"${outputName}\"");

    private static ResolvedLifecycleHookInvocation CreateDescendantInvocation(bool waitForChild)
    {
        if (!OperatingSystem.IsWindows())
        {
            var finish = waitForChild ? "wait \"$child\"" : "exit 0";
            return CreateInvocation(
                ShellArgument,
                $"sleep 30 & child=$!; {RecordChildProcessId}; {finish}"
            );
        }

        const string startAndRecordChild = """
            $ErrorActionPreference = 'Stop';
            $child = Start-Process -NoNewWindow -FilePath "$env:SystemRoot\System32\ping.exe" -ArgumentList '-n 30 127.0.0.1' -PassThru;
            [IO.File]::WriteAllText('child.pid.tmp', $child.Id.ToString());
            [IO.File]::Move('child.pid.tmp', 'child.pid');
            """;
        return CreateInvocationForExecutable(
            WindowsPowerShellExecutable,
            "-NoProfile",
            "-NonInteractive",
            "-Command",
            waitForChild ? startAndRecordChild + " $child.WaitForExit()" : startAndRecordChild
        );
    }

    private static async Task RunInWorkspaceAsync(Func<string, Task> action)
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "lunapack-lifecycle-security-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(directory);
        try
        {
            await action(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task WithEnvironmentVariableAsync(
        string name,
        string value,
        Func<Task> action
    )
    {
        var previousValue = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
        try
        {
            await action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, previousValue);
        }
    }

    private static int ReadProcessId(string processIdPath) =>
        int.Parse(File.ReadAllText(processIdPath), CultureInfo.InvariantCulture);

    private static async Task<int> WaitForChildProcessAsync(
        string processIdPath,
        Task<LifecycleHookExecutionResult> execution,
        Spectre.Console.Testing.TestConsole console
    )
    {
        var started = Stopwatch.GetTimestamp();
        while (
            !File.Exists(processIdPath)
            && !execution.IsCompleted
            && Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15)
        )
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }

        if (File.Exists(processIdPath))
        {
            return ReadProcessId(processIdPath);
        }

        if (execution.IsCompleted)
        {
            var result = await execution;
            throw new InvalidOperationException(
                $"The hook finished ({result.Outcome}) before publishing its child's process ID. {result.Error}\n{console.Output}"
            );
        }

        throw new TimeoutException(
            "The hook did not publish its child's process ID within 15 seconds."
        );
    }

    private static async Task WaitForProcessExitAsync(int processId)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (IsProcessRunning(processId))
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token);
            }
            catch (OperationCanceledException exception) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Process {processId} remained running after 15 seconds.",
                    exception
                );
            }
        }
    }

    private static async Task StopProcessIfRunningAsync(string processIdPath)
    {
        if (!File.Exists(processIdPath))
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(ReadProcessId(processIdPath));
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException) when (process.HasExited) { }

            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (ArgumentException)
        {
            // The child already exited and its process ID is no longer available.
        }
    }

    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static string CreateEnvironmentVariableName(string suffix) =>
        $"LUNAPACK_TEST_{suffix}_{Guid.NewGuid():N}".ToUpperInvariant();

    private static string ShellExecutable =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.SystemDirectory, "cmd.exe")
            : "/bin/sh";

    private static string ShellArgument => OperatingSystem.IsWindows() ? "/c" : "-c";

    private static string LongRunningCommand =>
        OperatingSystem.IsWindows() ? "ping -n 10 127.0.0.1 > nul" : "sleep 10";

    private static string FailureCommand => OperatingSystem.IsWindows() ? "exit /b 7" : "exit 7";

    private static string WindowsPowerShellExecutable =>
        Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
}
