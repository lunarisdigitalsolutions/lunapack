using System.Reflection;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.UnitTests.Sources.Git;

[NotInParallel]
public sealed class GitProcessRunnerBoundedOutputTests
{
    private const int DiagnosticCaptureCharacters = 64 * 1024;
    private const int RecordCount = 3000;

    [Test]
    public async Task RunBoundedRecordsAsync_WhenOutputExceedsDiagnosticCapture_ReturnsEveryRecord()
    {
        var configPath = CreateLargeConfig();
        try
        {
            IGitProcessRunner runner = new GitProcessRunner();

            var result = await runner.RunBoundedRecordsAsync(
                ["config", "--file", configPath, "--null", "--list"],
                TimeSpan.FromSeconds(30),
                RecordCount,
                "Test listing",
                0,
                1024 * 1024,
                1024,
                GitTransportMode.SecureOnly,
                null,
                CancellationToken.None
            );

            var output = result.Value?.StandardOutput ?? string.Empty;
            await Assert.That(result.Error).IsNull();
            await Assert.That(output.Length).IsGreaterThan(DiagnosticCaptureCharacters);
            await Assert
                .That(output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Length)
                .IsEqualTo(RecordCount);
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    [Test]
    public async Task RunBoundedRecordsAsync_WhenOutputExceedsByteLimit_ReportsLimitAndBytesRead()
    {
        var configPath = CreateLargeConfig();
        try
        {
            IGitProcessRunner runner = new GitProcessRunner();

            var result = await runner.RunBoundedRecordsAsync(
                ["config", "--file", configPath, "--null", "--list"],
                TimeSpan.FromSeconds(30),
                RecordCount,
                "Test listing",
                0,
                100_000,
                1024,
                GitTransportMode.SecureOnly,
                null,
                CancellationToken.None
            );

            await Assert
                .That(result.Error)
                .IsEqualTo(
                    "Test listing exceeds its 100000 byte limit (at least 100001 bytes read)."
                );
            await Assert
                .That(result.ErrorKind)
                .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    [Test]
    public async Task RunBoundedAsync_WhenOutputExceedsDiagnosticCapture_ReturnsCompleteOutput()
    {
        var configPath = CreateLargeConfig();
        try
        {
            IGitProcessRunner runner = new GitProcessRunner();

            var result = await runner.RunBoundedAsync(
                ["config", "--file", configPath, "--null", "--list"],
                TimeSpan.FromSeconds(30),
                1024 * 1024,
                "Test listing",
                GitTransportMode.SecureOnly,
                null,
                CancellationToken.None
            );

            var output = result.Value?.StandardOutput ?? string.Empty;
            await Assert.That(result.Error).IsNull();
            await Assert.That(output.Length).IsGreaterThan(DiagnosticCaptureCharacters);
            await Assert.That(output).EndsWith($"section.key{RecordCount - 1}\n{Value}\0");
        }
        finally
        {
            File.Delete(configPath);
        }
    }

    [Test]
    public async Task ProductionProcessRunners_ForEveryInterfaceMember_ProvideTheirOwnImplementation()
    {
        // An interface default reads through whatever RunAsync captured, for GitProcessRunner
        // the 65,536-character diagnostic capture, so a member that a production runner or
        // decorator does not implement would fail for larger output. Test fakes live in other
        // assemblies and may rely on the defaults.
        var runners = typeof(IGitProcessRunner)
            .Assembly.GetTypes()
            .Where(type =>
                type is { IsClass: true, IsAbstract: false }
                && typeof(IGitProcessRunner).IsAssignableFrom(type)
            )
            .ToArray();
        var inherited = runners
            .SelectMany(runner =>
                runner
                    .GetInterfaceMap(typeof(IGitProcessRunner))
                    .TargetMethods.Where(method =>
                        method.DeclaringType == typeof(IGitProcessRunner)
                    )
                    .Select(method => $"{runner.Name}.{DescribeMethod(method)}")
            )
            .ToArray();

        await Assert.That(runners).Contains(typeof(GitProcessRunner));
        await Assert.That(inherited).IsEmpty();
    }

    private const string Value = "0123456789012345678901234567890123456789";

    private static string DescribeMethod(MethodInfo method) =>
        $"{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))})";

    private static string CreateLargeConfig()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lunapack-git-{Guid.NewGuid():N}.config");
        File.WriteAllText(
            path,
            "[section]\n"
                + string.Concat(
                    Enumerable.Range(0, RecordCount).Select(index => $"\tkey{index} = {Value}\n")
                )
        );
        return path;
    }
}
