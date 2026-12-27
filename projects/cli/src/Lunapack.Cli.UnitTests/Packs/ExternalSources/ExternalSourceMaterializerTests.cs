using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Packs.ExternalSources;

public sealed class ExternalSourceMaterializerTests
{
    [Test]
    public async Task MaterializeAsync_WhenSourceResolves_CreatesRootsForEveryPackAliasOnce()
    {
        var runner = new MaterializingGitProcessRunner(createBasePath: true);
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var plan = CreatePlan([
            new ExternalSourceRequirementUse("first", "1.0.0", "upstream", null, 1),
            new ExternalSourceRequirementUse("second", "1.0.0", "shared", null, 1),
        ]);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        await using var materialization = (
            await materializer.MaterializeAsync(workspace.Path, plan)
        ).Value;

        await Assert.That(materialization).IsNotNull();
        await Assert.That(materialization?.Roots.Find("first", "upstream")).IsNotNull();
        await Assert.That(materialization?.Roots.Find("second", "shared")).IsNotNull();
        await Assert.That(runner.CheckoutCount).IsEqualTo(1);
        await Assert.That(runner.CheckoutRepositoryUrl).IsEqualTo(plan.Groups[0].Source.Url);
    }

    [Test]
    public async Task MaterializeAsync_WhenBlobsAreMissing_FetchesThemBeforeSizeEnumeration()
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L, 2L]
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var plan = CreatePlan([
            new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1),
        ]);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        await using var materialization = (
            await materializer.MaterializeAsync(workspace.Path, plan)
        ).Value;

        await Assert.That(materialization).IsNotNull();
        await Assert
            .That(runner.BlobFetchInput)
            .IsEqualTo("1111111111111111111111111111111111111111\n");
        await Assert.That(runner.BlobFetchRepositoryUrl).IsEqualTo(plan.Groups[0].Source.Url);
        await Assert.That(runner.SizeEnumerationBeforeBlobFetch).IsFalse();
    }

    [Test]
    public async Task MaterializeAsync_WhenEnumeratingSnapshot_CapturesListingUpToSnapshotLimit()
    {
        const long snapshotListingByteLimit = 64L * 1024 * 1024;
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L]
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        await using var materialization = (
            await materializer.MaterializeAsync(
                workspace.Path,
                CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)])
            )
        ).Value;

        await Assert
            .That(runner.EnumerationOutputByteLimits)
            .IsEquivalentTo([snapshotListingByteLimit, snapshotListingByteLimit]);
    }

    [Test]
    public async Task MaterializeAsync_WhenBasePathMissing_ReturnsFailure()
    {
        var runner = new MaterializingGitProcessRunner(createBasePath: false);
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        var result = await materializer.MaterializeAsync(
            workspace.Path,
            CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)])
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("base path");
    }

    [Test]
    public async Task MaterializeAsync_WhenBlobFetchTimesOut_ReportsSourceAndStep()
    {
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L],
            blobFetchError: "Git operation timed out after 300 seconds."
        )
        {
            BeforeBlobFetch = () => clock.Advance(TimeSpan.FromSeconds(2)),
        };
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            new CliConsole(
                TestConsole.CreateAnsiConsole(),
                CliLogLevel.Info,
                sourceProgress: progress
            )
        );

        var result = await materializer.MaterializeAsync(
            workspace.Path,
            CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)])
        );

        await Assert.That(result.Error).Contains("upstream");
        await Assert.That(result.Error).Contains("Git blob fetch");
        await Assert.That(result.Error).Contains("timed out");
        await Assert.That(runner.CheckoutCount).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("Source upstream: Fetch Git content (2s)");
        await Assert
            .That(output.ToString())
            .Contains("Check repository access and network connectivity");
    }

    [Test]
    [Arguments("ls-remote")]
    [Arguments("fetch")]
    [Arguments("blob fetch")]
    public async Task MaterializeAsync_WhenAuthenticationFails_ReportsGuidanceAndSourceOnce(
        string failingStep
    )
    {
        const string authenticationError =
            "Git exited with code 128: Git authentication failed. Configure credentials.";
        var isBlobFetch = string.Equals(failingStep, "blob fetch", StringComparison.Ordinal);
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L],
            blobFetchError: isBlobFetch ? authenticationError : null,
            failingCommand: isBlobFetch ? null : failingStep,
            commandError: authenticationError
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);

        var result = await CreateMaterializer(workspace, runner)
            .MaterializeAsync(
                workspace.Path,
                CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)])
            );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.Error)
            .StartsWith("Unable to authenticate to Git source 'upstream'.");
        await Assert.That(result.Error).Contains("luna sources ignore upstream");
        await Assert.That(result.Error).DoesNotContain("External source 'upstream'");
        await Assert.That(runner.CheckoutCount).IsEqualTo(0);
    }

    [Test]
    [Arguments("remote", "remote setup")]
    [Arguments("fetch", "commit fetch")]
    [Arguments("sparse-checkout", "sparse checkout setup")]
    [Arguments("ls-tree", "tree enumeration")]
    [Arguments("checkout", "checkout")]
    public async Task MaterializeAsync_WhenGitCommandFails_ReportsSourceAndStep(
        string failingCommand,
        string expectedStep
    )
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L],
            failingCommand: failingCommand,
            commandError: "Git operation timed out after 300 seconds."
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);

        var result = await CreateMaterializer(workspace, runner)
            .MaterializeAsync(
                workspace.Path,
                CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)])
            );

        await Assert
            .That(result.Error)
            .IsEqualTo(
                $"External source 'upstream' Git {expectedStep} failed: Git operation timed out after 300 seconds."
            );
    }

    [Test]
    [Arguments("100644 blob\tdocs/file\0")]
    [Arguments("100644 blob 1111\tdocs/file\0")]
    [Arguments("100644 blob --upload-pack=malicious-command-of-40-chars.\tdocs/file\0")]
    [Arguments("100644 blob 1111111111111111111111111111111111111111 extra\tdocs/file\0")]
    public async Task MaterializeAsync_WhenTreeEntryIsMalformed_StopsBeforeBlobFetch(
        string treeOutput
    )
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            treeOutput: treeOutput
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);

        var result = await CreateMaterializer(workspace, runner)
            .MaterializeAsync(
                workspace.Path,
                CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)])
            );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Invalid external source Git tree entry");
        await Assert.That(runner.BlobFetchInput).IsNull();
        await Assert.That(runner.CheckoutCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(true, "1111111111111111111111111111111111111111\n")]
    [Arguments(false, null)]
    public async Task MaterializeAsync_WhenTreeContainsSubmodule_FetchesOnlyBlobs(
        bool includeBlob,
        string? expectedFetchInput
    )
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            treeOutput: "160000 commit 2222222222222222222222222222222222222222\tdocs/module\0"
                + (
                    includeBlob
                        ? "100644 blob 1111111111111111111111111111111111111111\tdocs/file\0"
                        : string.Empty
                )
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);

        await using var materialization = (
            await CreateMaterializer(workspace, runner)
                .MaterializeAsync(
                    workspace.Path,
                    CreatePlan([
                        new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1),
                    ])
                )
        ).Value;

        await Assert.That(materialization).IsNotNull();
        await Assert.That(runner.BlobFetchInput).IsEqualTo(expectedFetchInput);
    }

    [Test]
    public async Task MaterializeAsync_WhenGitSnapshotExceedsByteLimit_StopsBeforeCheckout()
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [2L]
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        var result = await materializer.MaterializeAsync(
            workspace.Path,
            CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)]),
            ResourceLimits.Default with
            {
                PackSnapshotBytes = 1,
            }
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(runner.BlobFetchInput).IsNotNull();
        await Assert.That(runner.CheckoutCount).IsEqualTo(0);
    }

    [Test]
    public async Task MaterializeAsync_WhenGitSnapshotExceedsFileLimit_StopsBeforeCheckout()
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L, 1L]
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        var result = await materializer.MaterializeAsync(
            workspace.Path,
            CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)]),
            ResourceLimits.Default with
            {
                FilesPerPack = 1,
            }
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(runner.CheckoutCount).IsEqualTo(0);
        await Assert.That(runner.BlobFetchInput).IsNull();
    }

    [Test]
    public async Task MaterializeAsync_WhenGitParentDirectoriesExceedLimit_StopsBeforeCheckout()
    {
        var runner = new MaterializingGitProcessRunner(
            createBasePath: true,
            snapshotFileSizes: [1L],
            nestedSnapshotFiles: true
        );
        using var workspace = new TestWorkspace(gitProcessRunner: runner);
        var materializer = new ExternalSourceMaterializer(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

        var result = await materializer.MaterializeAsync(
            workspace.Path,
            CreatePlan([new ExternalSourceRequirementUse("pack", "1.0.0", "upstream", null, 1)]),
            ResourceLimits.Default with
            {
                FilesPerPack = 1,
            }
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(result.Error).Contains("file and directory limit");
        await Assert.That(runner.CheckoutCount).IsEqualTo(0);
    }

    private static ExternalSourceMaterializer CreateMaterializer(
        TestWorkspace workspace,
        IGitProcessRunner runner
    ) =>
        new(
            workspace.FileSystem,
            runner,
            new GitRefResolver(runner),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create()
        );

    private static ExternalSourceRequirementPlan CreatePlan(
        IReadOnlyList<ExternalSourceRequirementUse> uses
    )
    {
        var source = new ProjectConfiguration.GitSource
        {
            Name = "upstream",
            Url = "https://github.com/example/standards.git",
            Ref = "refs/heads/main",
            Path = "docs",
        };
        var fingerprint = SourceIdentityNormalizer.Create(source).RequireValue();
        var group = new ExternalSourceRequirementGroup(
            fingerprint,
            source,
            uses,
            source.Name,
            false,
            null
        );
        return new ExternalSourceRequirementPlan(
            [group],
            [
                .. uses.Select(use => new ExternalSourceAliasMapping(
                    use.PackId,
                    use.PackVersion,
                    use.Alias,
                    source.Name,
                    fingerprint
                )),
            ]
        );
    }

    private sealed class MaterializingGitProcessRunner(
        bool createBasePath,
        IReadOnlyList<long>? snapshotFileSizes = null,
        bool nestedSnapshotFiles = false,
        string? blobFetchError = null,
        string? failingCommand = null,
        string? commandError = null,
        string? treeOutput = null
    ) : IGitProcessRunner
    {
        public Action? BeforeBlobFetch { get; init; }

        public int CheckoutCount { get; private set; }

        public string? CheckoutRepositoryUrl { get; private set; }

        public string? BlobFetchInput { get; private set; }

        public string? BlobFetchRepositoryUrl { get; private set; }

        public bool SizeEnumerationBeforeBlobFetch { get; private set; }

        public List<long> EnumerationOutputByteLimits { get; } = [];

        public async Task<ManifestOperationResult<GitProcessOutput>> RunBoundedRecordsAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            long recordLimit,
            string outputName,
            byte recordSeparator,
            long outputByteLimit,
            long? recordByteLimit,
            GitTransportMode transportMode,
            string? repositoryUrl,
            CancellationToken cancellationToken
        )
        {
            EnumerationOutputByteLimits.Add(outputByteLimit);
            return GitBoundedOutput.ApplyRecordLimits(
                await ExecuteAsync(arguments),
                recordLimit,
                outputName,
                recordSeparator,
                outputByteLimit,
                recordByteLimit
            );
        }

        public Task<ManifestOperationResult<byte[]>> RunBinaryAsync(
            IReadOnlyList<string> arguments,
            string standardInput,
            TimeSpan timeout,
            long standardOutputByteLimit,
            string outputName,
            GitTransportMode transportMode,
            string? repositoryUrl,
            CancellationToken cancellationToken
        )
        {
            BeforeBlobFetch?.Invoke();
            BlobFetchInput = standardInput;
            BlobFetchRepositoryUrl = repositoryUrl;
            return Task.FromResult(
                blobFetchError is null
                    ? ManifestOperationResult<byte[]>.Success([])
                    : ManifestOperationResult<byte[]>.Failure(blobFetchError)
            );
        }

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        ) => ExecuteAsync(arguments);

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            GitTransportMode transportMode,
            string? repositoryUrl,
            CancellationToken cancellationToken
        )
        {
            if (arguments.Contains("checkout", StringComparer.Ordinal))
            {
                CheckoutRepositoryUrl = repositoryUrl;
            }

            return ExecuteAsync(arguments);
        }

        private Task<ManifestOperationResult<GitProcessOutput>> ExecuteAsync(
            IReadOnlyList<string> arguments
        )
        {
            if (
                failingCommand is not null
                && arguments.Contains(failingCommand, StringComparer.Ordinal)
            )
            {
                return Task.FromResult(
                    ManifestOperationResult<GitProcessOutput>.Failure(
                        commandError ?? "Git operation failed."
                    )
                );
            }

            if (
                arguments.Count > 0
                && string.Equals(arguments[0], "ls-remote", StringComparison.Ordinal)
            )
            {
                return Success("1111111111111111111111111111111111111111\trefs/heads/main");
            }

            if (arguments.Contains("checkout", StringComparer.Ordinal))
            {
                CheckoutCount++;
                var root = arguments[1];
                if (createBasePath)
                {
                    Directory.CreateDirectory(Path.Combine(root, "docs"));
                    File.WriteAllText(Path.Combine(root, "docs", "README.md"), "content");
                }
            }

            if (arguments.Contains("ls-tree", StringComparer.Ordinal))
            {
                if (treeOutput is not null)
                {
                    return Success(treeOutput);
                }

                var includeSizes = arguments.Contains("-l", StringComparer.Ordinal);
                if (includeSizes && snapshotFileSizes is { Count: > 0 } && BlobFetchInput is null)
                {
                    SizeEnumerationBeforeBlobFetch = true;
                }
                return Success(
                    string.Concat(
                        (snapshotFileSizes ?? []).Select(
                            (size, index) =>
                                $"100644 blob 1111111111111111111111111111111111111111{(includeSizes ? $" {size}" : string.Empty)}\tdocs/{(nestedSnapshotFiles ? $"directory-{index}/" : string.Empty)}file-{index}\0"
                        )
                    )
                );
            }

            return Success(string.Empty);
        }

        private static Task<ManifestOperationResult<GitProcessOutput>> Success(string output) =>
            Task.FromResult(
                ManifestOperationResult<GitProcessOutput>.Success(
                    new GitProcessOutput(output, string.Empty)
                )
            );
    }
}
