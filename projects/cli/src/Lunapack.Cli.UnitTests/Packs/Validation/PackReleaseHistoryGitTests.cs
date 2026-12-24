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
    private const int ManifestCount = 20;
    private static readonly string _longDirectory = string.Join(
        '/',
        Enumerable.Range(0, 14).Select(index => new string((char)('a' + index), 250))
    );

    [Test]
    public async Task FindVersions_WhenChangedPathsExceedDiagnosticCapture_FindsEveryVersion()
    {
        var manifests = Enumerable
            .Range(0, ManifestCount)
            .Select(index =>
                (
                    Path: $"packs/{index:000}/{_longDirectory}/pack.yml",
                    Content: $"id: old\nversion: 1.{index}.0\n"
                )
            )
            .ToList();
        using var repository = await GitRepository.CreateAsync(manifests);

        var history = await FindAsync(repository.Path, ResourceLimits.Default.PackManifestBytes);

        await Assert
            .That(manifests.Sum(manifest => manifest.Path.Length + 1))
            .IsGreaterThan(DiagnosticCaptureCharacters);
        await Assert
            .That(history.Versions.Order(StringComparer.Ordinal))
            .IsEquivalentTo(
                Enumerable
                    .Range(0, ManifestCount)
                    .Select(index => $"1.{index}.0")
                    .Order(StringComparer.Ordinal)
            );
        await Assert.That(history.IsComplete).IsTrue();
    }

    [Test]
    public async Task FindVersions_WhenManifestExceedsDiagnosticCapture_ReadsWholeManifest()
    {
        using var repository = await GitRepository.CreateAsync([
            ("old/pack.yml", CreateLargeManifest()),
        ]);

        var history = await FindAsync(repository.Path, ResourceLimits.Default.PackManifestBytes);

        await Assert.That(history.Versions).IsEquivalentTo(["1.0.0"]);
        await Assert.That(history.IsComplete).IsTrue();
    }

    [Test]
    public async Task FindVersions_WhenManifestExceedsManifestLimit_IsIncomplete()
    {
        var manifest = CreateLargeManifest();
        using var repository = await GitRepository.CreateAsync([("old/pack.yml", manifest)]);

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
        new PackReleaseHistory(new GitProcessRunner()).FindVersionsAsync(
            sourceDirectory,
            "old",
            manifestByteLimit,
            CancellationToken.None
        );

    /// <summary>A repository with one commit and no checked-out files.</summary>
    private sealed class GitRepository(string path) : IDisposable
    {
        public string Path { get; } = path;

        public static async Task<GitRepository> CreateAsync(
            IReadOnlyList<(string Path, string Content)> manifests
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
                var stream = new StringBuilder(
                    "commit refs/heads/main\ncommitter Lunapack Test <lunapack@example.test> 1700000000 +0000\ndata 4\nAdd\n\n"
                );
                foreach (var (manifestPath, content) in manifests)
                {
                    stream.Append(
                        CultureInfo.InvariantCulture,
                        $"M 100644 inline {manifestPath}\ndata {Encoding.UTF8.GetByteCount(content)}\n{content}\n"
                    );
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
