using System.Diagnostics;
using System.Globalization;
using System.Text;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.Validation;
using Lunapack.Cli.Sources.Git;

namespace Lunapack.Cli.UnitTests.Packs.Validation;

/// <summary>Reads histories from real Git whose output is longer than 65,536 characters.</summary>
[NotInParallel]
public sealed class PackReleaseHistoryGitTests
{
    private const int DiagnosticCaptureCharacters = 64 * 1024;
    private const int LaterReleases = 45;

    // Four components of 200 characters keep each path below the 1,024 bytes macOS accepts and
    // each component below 255 bytes.
    private static readonly string _longDirectory = string.Join(
        '/',
        Enumerable.Range(0, 4).Select(index => new string((char)('a' + index), 200))
    );

    [Test]
    public async Task FindVersions_WhenChangedPathsExceedDiagnosticCapture_FindsEveryVersion()
    {
        // Git lists the newest commit first, so the path of the first release follows more than
        // 65,536 characters: one line for each commit that added or deleted the later manifest.
        var firstPath = $"first/{_longDirectory}/pack.yml";
        var laterPath = $"later/{_longDirectory}/pack.yml";
        List<IReadOnlyList<(string Path, string? Content)>> commits =
        [
            [(firstPath, "id: old\nversion: 1.0.0\n")],
        ];
        for (var index = 0; index < LaterReleases; index++)
        {
            commits.Add([(laterPath, $"id: old\nversion: 2.{index}.0\n")]);
            commits.Add([(laterPath, null)]);
        }

        using var repository = await GitRepository.CreateAsync(commits);

        var history = await FindAsync(repository.Path, ResourceLimits.Default.PackManifestBytes);

        await Assert.That(firstPath.Length).IsLessThan(1024);
        await Assert
            .That(2 * LaterReleases * (laterPath.Length + 1))
            .IsGreaterThan(DiagnosticCaptureCharacters);
        await Assert
            .That(history.Versions.Order(StringComparer.Ordinal))
            .IsEquivalentTo(
                Enumerable
                    .Range(0, LaterReleases)
                    .Select(index => $"2.{index}.0")
                    .Append("1.0.0")
                    .Order(StringComparer.Ordinal)
            );
        await Assert.That(history.IsComplete).IsTrue();
    }

    [Test]
    public async Task FindVersions_WhenManifestExceedsDiagnosticCapture_ReadsWholeManifest()
    {
        using var repository = await GitRepository.CreateAsync([
            [("old/pack.yml", CreateLargeManifest())],
        ]);

        var history = await FindAsync(repository.Path, ResourceLimits.Default.PackManifestBytes);

        await Assert.That(history.Versions).IsEquivalentTo(["1.0.0"]);
        await Assert.That(history.IsComplete).IsTrue();
    }

    [Test]
    public async Task FindVersions_WhenManifestExceedsManifestLimit_IsIncomplete()
    {
        var manifest = CreateLargeManifest();
        using var repository = await GitRepository.CreateAsync([
            [("old/pack.yml", manifest)],
        ]);

        var history = await FindAsync(repository.Path, manifest.Length - 1);

        await Assert.That(history.Versions).IsEmpty();
        await Assert.That(history.IsComplete).IsFalse();
    }

    /// <summary>Creates a manifest whose version follows the first 65,536 characters.</summary>
    private static string CreateLargeManifest()
    {
        var manifest =
            "id: old\n"
            + string.Concat(Enumerable.Repeat($"# {new string('x', 98)}\n", 700))
            + "version: 1.0.0\n";
        return manifest.Length > DiagnosticCaptureCharacters
            ? manifest
            : throw new InvalidOperationException("The manifest fits the diagnostic capture.");
    }

    private static Task<PackReleaseHistory.History> FindAsync(
        string sourceDirectory,
        long manifestByteLimit
    ) =>
        // Like the CLI, runs Git without the system and user configuration.
        new PackReleaseHistory(new GitProcessRunner(nonInteractive: true)).FindVersionsAsync(
            sourceDirectory,
            "old",
            manifestByteLimit,
            CancellationToken.None
        );

    /// <summary>A repository with no checked-out files.</summary>
    private sealed class GitRepository(string path) : IDisposable
    {
        public string Path { get; } = path;

        /// <param name="commits">
        /// The manifests each commit writes, oldest commit first. A manifest without content is
        /// deleted.
        /// </param>
        public static async Task<GitRepository> CreateAsync(
            List<IReadOnlyList<(string Path, string? Content)>> commits
        )
        {
            var repository = new GitRepository(
                System.IO.Path.Combine(
                    System.IO.Path.GetTempPath(),
                    $"lunapack-history-{Guid.NewGuid():N}"
                )
            );
            try
            {
                Directory.CreateDirectory(repository.Path);
                await RunGitAsync(repository.Path, null, "init", "--quiet", "-b", "main");

                // fast-import writes the long paths to the object store only, so the test does
                // not depend on the path length the file system accepts.
                var stream = new StringBuilder();
                for (var index = 0; index < commits.Count; index++)
                {
                    // A commit without "from" follows the earlier commit of its branch.
                    stream.Append(
                        CultureInfo.InvariantCulture,
                        $"commit refs/heads/main\ncommitter Lunapack Test <lunapack@example.test> {1_700_000_000 + index} +0000\ndata 7\nRelease\n"
                    );
                    foreach (var (manifestPath, content) in commits[index])
                    {
                        stream.Append(
                            content is null
                                ? $"D {manifestPath}\n"
                                : string.Create(
                                    CultureInfo.InvariantCulture,
                                    $"M 100644 inline {manifestPath}\ndata {Encoding.UTF8.GetByteCount(content)}\n{content}\n"
                                )
                        );
                    }

                    stream.Append('\n');
                }

                await RunGitAsync(repository.Path, stream.ToString(), "fast-import", "--quiet");
                return repository;
            }
            catch
            {
                repository.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (!Directory.Exists(Path))
            {
                return;
            }

            // Git marks object files read-only, which blocks deletion on Windows.
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Path, recursive: true);
        }

        private static async Task RunGitAsync(
            string workingDirectory,
            string? standardInput,
            params string[] arguments
        )
        {
            var startInfo = new ProcessStartInfo("git")
            {
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardInputEncoding = new UTF8Encoding(false),
                UseShellExecute = false,
                WorkingDirectory = workingDirectory,
            };
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            // The repository must not depend on the Git configuration or environment of the
            // machine, such as a template directory or the GIT_DIR of a running Git hook.
            foreach (
                var variable in startInfo
                    .Environment.Keys.Where(name =>
                        name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)
                    )
                    .ToArray()
            )
            {
                startInfo.Environment.Remove(variable);
            }

            startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            startInfo.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows()
                ? "NUL"
                : "/dev/null";

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Unable to start Git.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.StandardInput.WriteAsync(standardInput ?? string.Empty);
            process.StandardInput.Close();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"git {arguments[0]} exited with code {process.ExitCode}: {await error}{await output}"
                );
            }
        }
    }
}
