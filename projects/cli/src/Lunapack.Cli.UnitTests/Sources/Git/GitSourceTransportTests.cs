using System.Diagnostics;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Packs.Planning;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Trust;
using Lunapack.Cli.UnitTests.TestSupport;

namespace Lunapack.Cli.UnitTests.Sources.Git;

public sealed class GitSourceTransportTests
{
    [Test]
    public async Task Identity_WhenGitSourceNeedsNormalization_MatchesCacheIdentity()
    {
        var source = CreateSource() with
        {
            Url = " https://example.test/packs.git/ ",
            Ref = " main ",
            Path = @"/packs\catalog/",
        };

        var identity = ConfiguredSourceIdentity.Create(source);
        var cacheIdentity = GitSourceCacheIdentity.Create(source);

        await Assert.That(identity.Url).IsEqualTo("https://example.test/packs.git");
        await Assert.That(identity.Ref).IsEqualTo("main");
        await Assert.That(identity.Path).IsEqualTo("packs/catalog");
        await Assert.That(cacheIdentity.Url).IsEqualTo(identity.Url);
        await Assert.That(cacheIdentity.Ref).IsEqualTo(identity.Ref);
        await Assert.That(cacheIdentity.Path).IsEqualTo(identity.Path);
    }

    [Test]
    public async Task Identity_WhenRepositoryStartsWithOption_RejectsLocation()
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(
            "--upload-pack=sh -c 'sentinel'@example.test:organization/packs.git"
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("must not begin");
    }

    [Test]
    public async Task Identity_WhenRepositoryContainsQuery_RejectsLocation()
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(
            "https://example.test/packs.git?token=sentinel"
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("queries or fragments");
        await Assert.That(result.Error).DoesNotContain("sentinel");
    }

    [Test]
    public async Task Identity_WhenScpUrlUsesSshAliasCharacters_PreservesRepository()
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(
            "deploy+team@_work-alias.example.:repo.git"
        );

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value).IsEqualTo("_work-alias.example./repo");
    }

    [Test]
    [Arguments("git@alias-:repo.git", "alias-/repo")]
    [Arguments("git@alias_:repo.git", "alias_/repo")]
    public async Task Identity_WhenScpAliasHasSafeTrailingCharacter_PreservesRepository(
        string repositoryUrl,
        string expectedIdentity
    )
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(repositoryUrl);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value).IsEqualTo(expectedIdentity);
    }

    [Test]
    public async Task Identity_WhenInvalidUrlContainsCredentials_DoesNotEchoUrl()
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(
            "https://user:sentinel@example.test"
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).DoesNotContain("sentinel");
        await Assert.That(result.Error).DoesNotContain("example.test");
    }

    [Test]
    public async Task Identity_WhenHttpsRepositoryContainsBackslash_RejectsLocation()
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(
            @"https://example.test/packs\archive.git"
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("must not contain backslashes");
    }

    [Test]
    public async Task Identity_WhenRepositoryUsesRemoteHelper_RejectsLocation()
    {
        var result = SourceIdentityNormalizer.NormalizeRepository("ext::sentinel-command");

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("remote-helper");
        await Assert.That(result.Error).DoesNotContain("sentinel");
    }

    [Test]
    [Arguments("//attacker.example/share/repository.git")]
    [Arguments(@"\\attacker.example\share\repository.git")]
    [Arguments(@"/\attacker.example\share\repository.git")]
    [Arguments(@"\/attacker.example/share/repository.git")]
    [Arguments("file://attacker.example/share/repository.git")]
    public async Task Identity_WhenRepositoryUsesHostedFilePath_RejectsLocation(
        string repositoryUrl
    )
    {
        var result = SourceIdentityNormalizer.NormalizeRepository(repositoryUrl);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("UNC");
        await Assert.That(result.Error).DoesNotContain("attacker.example");
    }

    [Test]
    public async Task Cache_WhenEntryMatchesSource_LoadsEntry()
    {
        var fileSystem = new MockFileSystem();
        var cache = new GitSourceCache(fileSystem);
        var source = CreateSource();
        var entry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = Commit,
            DefaultBranch = "main",
        };

        var saved = cache.Save(@"C:\project", entry);
        var loaded = cache.Load(@"C:\project", source);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(loaded.IsSuccess).IsTrue();
        await Assert.That(loaded.Value).IsNotNull();
        await Assert.That(loaded.Value?.ResolvedCommit).IsEqualTo(Commit);
    }

    [Test]
    public async Task Cache_WhenSaved_StoresMetadataOutsideProjectDirectory()
    {
        var fileSystem = new MockFileSystem();
        var projectDirectory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "project");
        fileSystem.Directory.CreateDirectory(projectDirectory);
        var settingsStore = new UserSettingsStore(
            fileSystem,
            fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "profile")
        );
        var cache = new GitSourceCache(fileSystem, settingsStore);
        var entry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(CreateSource()),
            ResolvedCommit = Commit,
            DefaultBranch = "main",
        };

        var saved = cache.Save(projectDirectory, entry);
        var cacheDirectory = cache.GetCacheDirectory(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert
            .That(
                cacheDirectory.StartsWith(settingsStore.SettingsDirectory, StringComparison.Ordinal)
            )
            .IsTrue();
        await Assert
            .That(
                fileSystem.Directory.Exists(fileSystem.Path.Combine(projectDirectory, ".lunapack"))
            )
            .IsFalse();
    }

    [Test]
    public async Task Cache_WhenLegacyProjectEntryExists_MigratesItToUserCache()
    {
        var fileSystem = new MockFileSystem();
        var projectDirectory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "project");
        fileSystem.Directory.CreateDirectory(projectDirectory);
        var settingsStore = new UserSettingsStore(
            fileSystem,
            fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "profile")
        );
        var cache = new GitSourceCache(fileSystem, settingsStore);
        var source = CreateSource();
        var entry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = Commit,
            DefaultBranch = "main",
        };
        await Assert.That(cache.Save(projectDirectory, entry).IsSuccess).IsTrue();
        var userCachePath = cache.GetCachePath(projectDirectory, source);
        var legacyPath = cache.GetLegacyCachePath(projectDirectory, source);
        fileSystem.Directory.CreateDirectory(
            GitSourceCache.GetLegacyCacheDirectory(fileSystem, projectDirectory)
        );
        fileSystem.File.Move(userCachePath, legacyPath);

        var migrated = cache.MigrateLegacy(projectDirectory, source);
        var loaded = cache.Load(projectDirectory, source);

        await Assert.That(migrated.IsSuccess).IsTrue();
        await Assert.That(migrated.Value).IsTrue();
        await Assert.That(fileSystem.File.Exists(userCachePath)).IsTrue();
        await Assert.That(fileSystem.File.Exists(legacyPath)).IsFalse();
        await Assert
            .That(
                fileSystem.Directory.Exists(
                    GitSourceCache.GetLegacyCacheDirectory(fileSystem, projectDirectory)
                )
            )
            .IsFalse();
        await Assert
            .That(
                fileSystem.Directory.Exists(fileSystem.Path.Combine(projectDirectory, ".lunapack"))
            )
            .IsFalse();
        await Assert.That(loaded.Value?.ResolvedCommit).IsEqualTo(Commit);
    }

    [Test]
    public async Task Cache_WhenCurrentEntryIsInvalid_UsesValidLegacyReplacement()
    {
        var fileSystem = new MockFileSystem();
        var projectDirectory = fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "project");
        fileSystem.Directory.CreateDirectory(projectDirectory);
        var cache = new GitSourceCache(
            fileSystem,
            new UserSettingsStore(
                fileSystem,
                fileSystem.Path.Combine(fileSystem.Path.GetTempPath(), "profile")
            )
        );
        var source = CreateSource();
        var entry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = Commit,
            DefaultBranch = "main",
        };
        await Assert.That(cache.Save(projectDirectory, entry).IsSuccess).IsTrue();
        var userCachePath = cache.GetCachePath(projectDirectory, source);
        var legacyPath = cache.GetLegacyCachePath(projectDirectory, source);
        fileSystem.Directory.CreateDirectory(
            GitSourceCache.GetLegacyCacheDirectory(fileSystem, projectDirectory)
        );
        fileSystem.File.Move(userCachePath, legacyPath);
        fileSystem.File.WriteAllText(userCachePath, "not json");

        var migrated = cache.MigrateLegacy(projectDirectory, source);
        var loaded = cache.Load(projectDirectory, source);

        await Assert.That(migrated.IsSuccess).IsTrue();
        await Assert.That(loaded.Value?.ResolvedCommit).IsEqualTo(Commit);
        await Assert.That(fileSystem.File.Exists(legacyPath)).IsFalse();
    }

    [Test]
    public async Task Cache_WhenParameterHasMultipleDefaults_PreservesDefaults()
    {
        var fileSystem = new MockFileSystem();
        var cache = new GitSourceCache(fileSystem);
        var source = CreateSource();
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Parameters = new Dictionary<string, PackManifest.PackParameter>(StringComparer.Ordinal)
            {
                ["features"] = new()
                {
                    Type = "enum",
                    Multiple = true,
                    Default = new List<object> { "api", "docker" },
                    Values = ["api", "docker"],
                },
            },
        };
        var entry = CreateCacheEntry(source, manifest, "packs/example");

        var saved = cache.Save(@"C:\project", entry);
        var loaded = cache.Load(@"C:\project", source);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert
            .That(loaded.Value?.Packs.Single().Manifest.Parameters["features"].Default)
            .IsEquivalentTo(new List<object> { "api", "docker" });
    }

    [Test]
    public async Task Cache_WhenParameterHasMultipleDefaults_HasGeneratedJsonMetadata()
    {
        var metadata = LunapackJsonContext.Default.GetTypeInfo(typeof(List<object>));

        await Assert.That(metadata).IsNotNull();
    }

    [Test]
    public async Task Cache_WhenEntryCorrupt_TreatsEntryAsCacheMiss()
    {
        var fileSystem = new MockFileSystem();
        var cache = new GitSourceCache(fileSystem);
        var source = CreateSource();
        var entry = new GitSourceCacheEntry
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = Commit,
        };
        await Assert.That(cache.Save(@"C:\project", entry).IsSuccess).IsTrue();
        var cacheDirectory = cache.GetCacheDirectory(@"C:\project");
        var cacheFile = fileSystem.Directory.GetFiles(cacheDirectory).Single();
        fileSystem.File.WriteAllText(cacheFile, "not json");

        var loaded = cache.Load(@"C:\project", source);

        await Assert.That(loaded.IsSuccess).IsTrue();
        await Assert.That(loaded.Value).IsNull();
    }

    [Test]
    public async Task Cache_WhenCachedManifestIsInvalid_TreatsEntryAsCacheMiss()
    {
        var fileSystem = new MockFileSystem();
        var cache = new GitSourceCache(fileSystem);
        var source = CreateSource();
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            ManagedFiles =
            [
                new PackManifest.PackManagedFile
                {
                    Path = "template.txt",
                    Target = "../outside.txt",
                },
            ],
        };
        var entry = CreateCacheEntry(source, manifest, "packs/example");
        await Assert.That(cache.Save(@"C:\project", entry).IsSuccess).IsTrue();

        var loaded = cache.Load(@"C:\project", source);

        await Assert.That(loaded.Value).IsNull();
    }

    [Test]
    public async Task Cache_WhenCachedPackPathEscapesRepository_TreatsEntryAsCacheMiss()
    {
        var fileSystem = new MockFileSystem();
        var cache = new GitSourceCache(fileSystem);
        var source = CreateSource();
        var manifest = new PackManifest { Id = "example", Version = "1.0.0" };
        var entry = CreateCacheEntry(source, manifest, "../outside");
        await Assert.That(cache.Save(@"C:\project", entry).IsSuccess).IsTrue();

        var loaded = cache.Load(@"C:\project", source);

        await Assert.That(loaded.Value).IsNull();
    }

    [Test]
    public async Task Cache_WhenCachedPackIdentityDiffersFromManifest_TreatsEntryAsCacheMiss()
    {
        var fileSystem = new MockFileSystem();
        var cache = new GitSourceCache(fileSystem);
        var source = CreateSource();
        var manifest = new PackManifest { Id = "embedded", Version = "1.0.0" };
        var entry = CreateCacheEntry(source, manifest, "packs/example") with
        {
            Packs =
            [
                new GitCachedPack
                {
                    Id = "substituted",
                    Version = manifest.Version,
                    Manifest = manifest,
                    PackPath = "packs/example",
                },
            ],
        };
        await Assert.That(cache.Save(@"C:\project", entry).IsSuccess).IsTrue();

        var loaded = cache.Load(@"C:\project", source);

        await Assert.That(loaded.Value).IsNull();
    }

    [Test]
    public async Task ProcessRunner_WhenCanceledBeforeStart_ReturnsFailure()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await new GitProcessRunner().RunAsync(
            ["--version"],
            TimeSpan.FromSeconds(1),
            cancellation.Token
        );

        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task ProcessRunner_WhenExecutableUnavailable_ReturnsFailure()
    {
        var result = await new GitProcessRunner("lunapack-git-does-not-exist").RunAsync(
            ["--version"],
            TimeSpan.FromSeconds(1),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task ProcessRunner_WhenWorkspaceContainsGitExecutable_IgnoresWorkspaceCopy()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "lunapack-git-path",
            Guid.NewGuid().ToString("N")
        );
        var workspace = Path.Combine(root, "workspace");
        var trusted = Path.Combine(root, "trusted");
        Directory.CreateDirectory(workspace);
        Directory.CreateDirectory(trusted);
        try
        {
            var extension = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
            var workspaceGit = Path.Combine(workspace, $"git{extension}");
            var trustedGit = Path.Combine(trusted, $"git{extension}");
            File.WriteAllText(workspaceGit, string.Empty);
            File.WriteAllText(trustedGit, string.Empty);
            var searchPath = string.Join(Path.PathSeparator, workspace, trusted);

            var resolved = GitProcessRunner.ResolveExecutable(
                "git",
                searchPath,
                workspace,
                OperatingSystem.IsWindows()
            );

            await Assert.That(resolved).IsEqualTo(trustedGit);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task ProcessRunner_WhenGitReturnsNonZero_ReturnsFailure()
    {
        var result = await new GitProcessRunner().RunAsync(
            ["lunapack-command-that-does-not-exist"],
            TimeSpan.FromSeconds(10),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Git exited with code");
    }

    [Test]
    public async Task ProcessRunner_WhenPathContainsShellCharacters_PassesLiteralArgument()
    {
        var repositoryPath = Path.Combine(
            Path.GetTempPath(),
            $"lunapack-git-{Guid.NewGuid():N}-&-source"
        );
        try
        {
            var runner = new GitProcessRunner();
            var initialized = await runner.RunAsync(
                ["init", "--quiet", repositoryPath],
                TimeSpan.FromSeconds(10),
                CancellationToken.None
            );
            var result = await runner.RunAsync(
                ["-C", repositoryPath, "rev-parse", "--is-inside-work-tree"],
                TimeSpan.FromSeconds(10),
                CancellationToken.None
            );

            await Assert.That(initialized.IsSuccess).IsTrue();
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.RequireValue().StandardOutput.Trim()).IsEqualTo("true");
        }
        finally
        {
            if (Directory.Exists(repositoryPath))
            {
                Directory.Delete(repositoryPath, recursive: true);
            }
        }
    }

    [Test]
    [Retry(3)]
    public async Task ProcessRunner_WhenTimedOut_StopsLongRunningProcess()
    {
        var isWindows = OperatingSystem.IsWindows();
        var executable = isWindows ? "cmd.exe" : "/bin/sh";
        IReadOnlyList<string> arguments = isWindows
            ? ["/c", "ping 127.0.0.1 -n 30 > nul"]
            : ["-c", "sleep 30"];
        var stopwatch = Stopwatch.StartNew();

        var result = await new GitProcessRunner(executable).RunAsync(
            arguments,
            TimeSpan.FromSeconds(1),
            CancellationToken.None
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("timed out");
        await Assert.That(stopwatch.Elapsed).IsLessThan(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task Discovery_WhenSourcePathEscapesRepository_DoesNotRunGit()
    {
        var fileSystem = new MockFileSystem();
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Failure("Git should not run.")
        );
        var discovery = new GitPackDiscovery(
            fileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(fileSystem),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(fileSystem)
        );

        var result = await discovery.BrowseAsync(
            @"C:\project",
            CreateSource() with
            {
                Path = "../packs",
            },
            0
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(processRunner.Arguments).IsEmpty();
    }

    [Test]
    public async Task Discovery_WhenCallerProvidesCancellationToken_PropagatesItToGitCommands()
    {
        var fileSystem = new MockFileSystem();
        var processRunner = new CancellationRecordingGitProcessRunner();
        var discovery = new GitPackDiscovery(
            fileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(fileSystem),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(fileSystem)
        );
        using var cancellation = new CancellationTokenSource();

        var result = await discovery.BrowseAsync(
            @"C:\project",
            CreateSource(),
            0,
            cancellation.Token
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(processRunner.CancellationTokens.Count).IsEqualTo(2);
        await Assert
            .That(processRunner.CancellationTokens.All(token => token == cancellation.Token))
            .IsTrue();
    }

    [Test]
    public async Task Materializer_WhenGitPackSelected_UsesShallowFilteredSparseCheckout()
    {
        var fileSystem = new MockFileSystem();
        using var output = new StringWriter();
        using var clock = new ProgressClock();
        using var progress = new SourceProgressReporter(output, clock);
        var processRunner = new CapturingGitProcessRunner(fileSystem)
        {
            BeforeCommand = arguments =>
            {
                if (
                    arguments.Contains("fetch", StringComparer.Ordinal)
                    || arguments.Contains("checkout", StringComparer.Ordinal)
                )
                {
                    clock.Advance(TimeSpan.FromSeconds(2));
                }
            },
        };
        var source = CreateSource() with { Ref = "main", Path = "packs" };
        var graph = CreateRootGraph(source, packPath: "packs/example");
        var configuration = new ProjectConfiguration { Sources = [source] };
        var materializer = new GitPackMaterializer(
            fileSystem,
            processRunner,
            new CliConsole(
                TestConsole.CreateAnsiConsole(),
                CliLogLevel.Info,
                sourceProgress: progress
            ),
            TestGitTransportPolicy.Create(fileSystem),
            new NoOpOperationSnapshotSecurity()
        );

        var result = await materializer.MaterializeAsync(@"C:\project", graph, configuration);
        await using var materialization = result.RequireValue();

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert
            .That(output.ToString())
            .Contains($"Source {source.Name}: Fetch Git content (2s)");
        await Assert
            .That(output.ToString())
            .Contains($"Source {source.Name}: Check out Git content (3s)");
        await Assert
            .That(
                processRunner.Arguments.Any(arguments =>
                    arguments.Contains("fetch", StringComparer.Ordinal)
                    && arguments.Contains("--depth=1", StringComparer.Ordinal)
                    && arguments.Contains("--filter=blob:none", StringComparer.Ordinal)
                )
            )
            .IsTrue();
        await Assert
            .That(
                processRunner
                    .Calls.Single(call =>
                        call.Arguments.Contains("checkout", StringComparer.Ordinal)
                    )
                    .RepositoryUrl
            )
            .IsEqualTo(source.Url);
        await Assert
            .That(
                processRunner.Arguments.Any(arguments =>
                    arguments.Contains("sparse-checkout", StringComparer.Ordinal)
                    && arguments.Contains("set", StringComparer.Ordinal)
                    && arguments.Contains("/packs/example/**", StringComparer.Ordinal)
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task Materializer_WhenRepositoryRootPackSelected_ExcludesGitMetadata()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var graph = CreateRootGraph(source);
        var configuration = new ProjectConfiguration { Sources = [source] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var processRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);
        var materializer = new GitPackMaterializer(
            workspace.FileSystem,
            processRunner,
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem),
            new NoOpOperationSnapshotSecurity(),
            packContentCache: cache
        );

        var first = await materializer.MaterializeAsync(workspace.Path, graph, configuration);
        await using var firstMaterialization = first.RequireValue();
        var firstPack = firstMaterialization.Graph.Packs.Single();

        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        await Assert
            .That(
                workspace.FileSystem.Directory.Exists(
                    workspace.FileSystem.Path.Combine(firstPack.PackDirectory, ".git")
                )
            )
            .IsFalse();
        var entry = workspace
            .FileSystem.Directory.EnumerateDirectories(cache.GetRoot(PackContentCacheProvider.Git))
            .Single();
        await Assert
            .That(
                workspace.FileSystem.Directory.Exists(
                    workspace.FileSystem.Path.Combine(entry, "content", ".git")
                )
            )
            .IsFalse();

        var hitRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);
        var hitMaterializer = new GitPackMaterializer(
            workspace.FileSystem,
            hitRunner,
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem),
            new NoOpOperationSnapshotSecurity(),
            packContentCache: cache
        );
        var hit = await hitMaterializer.MaterializeAsync(workspace.Path, graph, configuration);
        await using var hitMaterialization = hit.RequireValue();

        await Assert.That(hit.IsSuccess).IsTrue().Because(hit.Error ?? string.Empty);
        await Assert.That(hitRunner.Arguments).IsEmpty();
        await Assert
            .That(
                workspace.FileSystem.Directory.Exists(
                    workspace.FileSystem.Path.Combine(
                        hitMaterialization.Graph.Packs.Single().PackDirectory,
                        ".git"
                    )
                )
            )
            .IsFalse();
    }

    [Test]
    public async Task Materializer_WhenCachedContentIsCorrupt_RefetchesAndRepairsEntry()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var graph = CreateRootGraph(source);
        var configuration = new ProjectConfiguration { Sources = [source] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
            )
            .MaterializeAsync(workspace.Path, graph, configuration);
        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        await first.RequireValue().DisposeAsync();
        var entry = GetSingleGitCacheEntry(workspace, cache);
        workspace.FileSystem.File.WriteAllText(
            workspace.FileSystem.Path.Combine(entry, "content", "pack.yml"),
            "id: tampered\nversion: 9.0.0\nauthor: Attacker\nlicense: MIT\n"
        );
        var repairRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);

        var repaired = await CreateMaterializer(workspace, cache, repairRunner)
            .MaterializeAsync(workspace.Path, graph, configuration);
        await Assert.That(repaired.IsSuccess).IsTrue().Because(repaired.Error ?? string.Empty);
        await using var repairedMaterialization = repaired.RequireValue();

        await Assert.That(repairRunner.Arguments.Count).IsEqualTo(5);
        await Assert
            .That(
                workspace.FileSystem.File.ReadAllText(
                    workspace.FileSystem.Path.Combine(entry, "content", "pack.yml")
                )
            )
            .Contains("id: example");
    }

    [Test]
    public async Task Materializer_WhenCorruptContentCannotBeRefetched_DoesNotUseStaleBytes()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var graph = CreateRootGraph(source);
        var configuration = new ProjectConfiguration { Sources = [source] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
            )
            .MaterializeAsync(workspace.Path, graph, configuration);
        await first.RequireValue().DisposeAsync();
        var entry = GetSingleGitCacheEntry(workspace, cache);
        workspace.FileSystem.File.WriteAllText(
            workspace.FileSystem.Path.Combine(entry, "content", "pack.yml"),
            "id: stale\nversion: 9.0.0\nauthor: Attacker\nlicense: MIT\n"
        );

        var failed = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(
                    workspace.FileSystem,
                    rootPack: true,
                    failCheckout: true
                )
            )
            .MaterializeAsync(workspace.Path, graph, configuration);

        await Assert.That(failed.IsSuccess).IsFalse();
        await Assert.That(failed.Error).Contains("checkout unavailable");
    }

    [Test]
    public async Task Materializer_WhenResolvedCommitChanges_DoesNotReuseOldEntry()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var configuration = new ProjectConfiguration { Sources = [source] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
            )
            .MaterializeAsync(workspace.Path, CreateRootGraph(source), configuration);
        await first.RequireValue().DisposeAsync();
        var secondCommit = "abcdef0123456789abcdef0123456789abcdef01";
        var missRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);

        var second = await CreateMaterializer(workspace, cache, missRunner)
            .MaterializeAsync(workspace.Path, CreateRootGraph(source, secondCommit), configuration);
        await Assert.That(second.IsSuccess).IsTrue().Because(second.Error ?? string.Empty);
        await using var secondMaterialization = second.RequireValue();

        await Assert.That(missRunner.Arguments.Count).IsEqualTo(5);
        await Assert
            .That(
                workspace
                    .FileSystem.Directory.EnumerateDirectories(
                        cache.GetRoot(PackContentCacheProvider.Git)
                    )
                    .Count()
            )
            .IsEqualTo(2);
    }

    [Test]
    public async Task Materializer_WhenSourceOrPackRootChanges_DoesNotReuseEntry()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var otherSource = source with { Url = "https://other.test/packs.git" };
        var configuration = new ProjectConfiguration { Sources = [source, otherSource] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
            )
            .MaterializeAsync(workspace.Path, CreateRootGraph(source), configuration);
        await first.RequireValue().DisposeAsync();
        var sourceMissRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);
        var sourceMiss = await CreateMaterializer(workspace, cache, sourceMissRunner)
            .MaterializeAsync(workspace.Path, CreateRootGraph(otherSource), configuration);
        await sourceMiss.RequireValue().DisposeAsync();
        var packMissRunner = new CapturingGitProcessRunner(workspace.FileSystem);
        var packMiss = await CreateMaterializer(workspace, cache, packMissRunner)
            .MaterializeAsync(
                workspace.Path,
                CreateRootGraph(source, packPath: "packs/example"),
                configuration
            );
        await packMiss.RequireValue().DisposeAsync();

        await Assert.That(sourceMiss.IsSuccess).IsTrue();
        await Assert.That(packMiss.IsSuccess).IsTrue();
        await Assert.That(sourceMissRunner.Arguments.Count).IsEqualTo(5);
        await Assert.That(packMissRunner.Arguments.Count).IsEqualTo(5);
        await Assert
            .That(
                workspace
                    .FileSystem.Directory.EnumerateDirectories(
                        cache.GetRoot(PackContentCacheProvider.Git)
                    )
                    .Count()
            )
            .IsEqualTo(3);
    }

    [Test]
    public async Task Materializer_WhenGitTransportsAreEquivalent_SharesImmutableEntry()
    {
        using var workspace = new TestWorkspace();
        var https = CreateSource() with
        {
            Url = "https://github.com/example/packs.git",
            Ref = "main",
        };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
            )
            .MaterializeAsync(
                workspace.Path,
                CreateRootGraph(https),
                new ProjectConfiguration { Sources = [https] }
            );
        await first.RequireValue().DisposeAsync();
        var ssh = https with { Url = "git@github.com:example/packs.git" };
        var hitRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);

        var hit = await CreateMaterializer(workspace, cache, hitRunner)
            .MaterializeAsync(
                workspace.Path,
                CreateRootGraph(ssh),
                new ProjectConfiguration { Sources = [ssh] }
            );
        await Assert.That(hit.IsSuccess).IsTrue().Because(hit.Error ?? string.Empty);
        await using var hitMaterialization = hit.RequireValue();

        await Assert.That(hitRunner.Arguments).IsEmpty();
        await Assert
            .That(
                workspace
                    .FileSystem.Directory.EnumerateDirectories(
                        cache.GetRoot(PackContentCacheProvider.Git)
                    )
                    .Count()
            )
            .IsEqualTo(1);
    }

    [Test]
    public async Task Materializer_WhenCachedContentExists_RechecksTransportPolicy()
    {
        using var workspace = new TestWorkspace();
        var preferences = new CliPreferenceService(
            workspace.FileSystem,
            workspace.StateStore,
            workspace.UserSettingsStore
        );
        var source = CreateSource() with { Url = "http://example.test/packs.git", Ref = "main" };
        var configuration = new ProjectConfiguration { Sources = [source] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var policy = TestGitTransportPolicy.Create(
            workspace.FileSystem,
            workspace.UserSettingsStore
        );
        await preferences.SetAsync(
            workspace.Path,
            "git.allow-insecure-transport",
            "true",
            CliPreferenceService.Scope.Global
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true),
                policy
            )
            .MaterializeAsync(workspace.Path, CreateRootGraph(source), configuration);
        await first.RequireValue().DisposeAsync();
        await preferences.SetAsync(
            workspace.Path,
            "git.allow-insecure-transport",
            "false",
            CliPreferenceService.Scope.Global
        );
        var deniedRunner = new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true);

        var denied = await CreateMaterializer(workspace, cache, deniedRunner, policy)
            .MaterializeAsync(workspace.Path, CreateRootGraph(source), configuration);

        await Assert.That(denied.IsSuccess).IsFalse();
        await Assert.That(denied.Error).Contains("insecure http transport");
        await Assert.That(deniedRunner.Arguments).IsEmpty();
    }

    [Test]
    public async Task Materializer_WhenCacheHitHasScript_CurrentPolicyStillDeniesExecution()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var script = new PackManifest.PackHook
        {
            Type = "script",
            Command = "command-that-must-not-be-resolved",
        };
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example",
            License = "MIT",
            Hooks = new PackManifest.PackHooks { PreInstall = [script] },
        };
        var graph = CreateRootGraph(source, manifest: manifest);
        var configuration = new ProjectConfiguration
        {
            Sources = [source],
            Trust = new ProjectConfiguration.ProjectTrust
            {
                Deny = new ScriptDenial { Scripts = true },
            },
        };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var manifestYaml =
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nhooks:\n  preInstall:\n    - type: script\n      command: command-that-must-not-be-resolved\n";
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(
                    workspace.FileSystem,
                    rootPack: true,
                    manifest: manifestYaml
                )
            )
            .MaterializeAsync(workspace.Path, graph, configuration);
        await first.RequireValue().DisposeAsync();
        var hitRunner = new CapturingGitProcessRunner(
            workspace.FileSystem,
            rootPack: true,
            manifest: manifestYaml
        );
        var hit = await CreateMaterializer(workspace, cache, hitRunner)
            .MaterializeAsync(workspace.Path, graph, configuration);
        await using var hitMaterialization = hit.RequireValue();
        var hitPack = hitMaterialization.Graph.Packs.Single();
        var restoredScript = hitPack
            .Manifest.Hooks.RequireNotNull()
            .PreInstall.RequireNotNull()
            .Single();
        var authorizer = new LifecycleHookAuthorizer(
            workspace.UserSettingsStore,
            new TrustPolicy(workspace.FileSystem),
            new LifecycleCommandResolver(workspace.FileSystem),
            new ConsoleLifecycleHookConfirmer(TestConsole.Create())
        );

        var authorized = await authorizer.AuthorizeAsync(
            workspace.Path,
            configuration,
            ScriptExecutionMode.Run,
            [new LifecycleHookInvocation(hitPack, LifecycleHook.PreInstall, restoredScript, null)]
        );

        await Assert.That(hit.IsSuccess).IsTrue().Because(hit.Error ?? string.Empty);
        await Assert.That(hitRunner.Arguments).IsEmpty();
        await Assert.That(authorized.RequireValue()).IsEmpty();
    }

    [Test]
    public async Task Materializer_WhenCacheHitIsCanceled_PropagatesCancellation()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource() with { Ref = "main" };
        var graph = CreateRootGraph(source);
        var configuration = new ProjectConfiguration { Sources = [source] };
        var cache = new PackContentCache(
            workspace.FileSystem,
            workspace.UserSettingsStore.SettingsDirectory
        );
        var first = await CreateMaterializer(
                workspace,
                cache,
                new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
            )
            .MaterializeAsync(workspace.Path, graph, configuration);
        await first.RequireValue().DisposeAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceled = false;

        try
        {
            await CreateMaterializer(
                    workspace,
                    cache,
                    new CapturingGitProcessRunner(workspace.FileSystem, rootPack: true)
                )
                .MaterializeAsync(
                    workspace.Path,
                    graph,
                    configuration,
                    cancellationToken: cancellation.Token
                );
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        await Assert.That(canceled).IsTrue();
    }

    [Test]
    public async Task Discovery_WhenBooleanParameterHasDefault_PreservesTypedValue()
    {
        var fileSystem = new MockFileSystem();
        var processRunner = new ParameterManifestGitProcessRunner();
        var discovery = new GitPackDiscovery(
            fileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(fileSystem),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(fileSystem)
        );

        var result = await discovery.BrowseAsync(@"C:\project", CreateSource(), 0);

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        var defaultValue = result.RequireValue().Single().Manifest.Parameters["enabled"].Default;
        await Assert.That(defaultValue).IsTypeOf<bool>();
        await Assert.That((bool)defaultValue!).IsTrue();
    }

    [Test]
    public async Task Discovery_WhenHttpIsEnabled_PropagatesTransportToManifestBlobReads()
    {
        using var workspace = new TestWorkspace();
        var preferences = new CliPreferenceService(
            workspace.FileSystem,
            workspace.StateStore,
            workspace.UserSettingsStore
        );
        await preferences.SetAsync(
            workspace.Path,
            "git.allow-insecure-transport",
            "true",
            CliPreferenceService.Scope.Global
        );
        var processRunner = new ParameterManifestGitProcessRunner();
        var discovery = new GitPackDiscovery(
            workspace.FileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore)
        );
        var source = CreateSource() with { Url = "http://example.test/packs.git" };

        var result = await discovery.BrowseAsync(workspace.Path, source, 0);
        var prefetch = processRunner.Calls.Single(call =>
            call.Arguments.Contains("--stdin", StringComparer.Ordinal)
        );
        var batchRead = processRunner.Calls.Single(call =>
            call.Arguments.Contains("cat-file", StringComparer.Ordinal)
        );

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert.That(prefetch.TransportMode).IsEqualTo(GitTransportMode.AllowHttp);
        await Assert.That(prefetch.RepositoryUrl).IsEqualTo(source.Url);
        await Assert.That(batchRead.TransportMode).IsEqualTo(GitTransportMode.AllowHttp);
        await Assert.That(batchRead.RepositoryUrl).IsEqualTo(source.Url);
    }

    [Test]
    public async Task Discovery_WhenCachedCatalogMatchesResolvedCommit_SkipsManifestReads()
    {
        using var workspace = new TestWorkspace();
        var processRunner = new ParameterManifestGitProcessRunner();
        var discovery = new GitPackDiscovery(
            workspace.FileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(workspace.FileSystem, workspace.UserSettingsStore),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore)
        );
        var source = CreateSource();

        var first = await discovery.BrowseAsync(workspace.Path, source, 0);
        var callsAfterFirstBrowse = processRunner.Calls.Count;
        var second = await discovery.BrowseAsync(workspace.Path, source, 0);
        var secondBrowseCalls = processRunner.Calls.Skip(callsAfterFirstBrowse).ToList();

        await Assert.That(first.IsSuccess).IsTrue().Because(first.Error ?? string.Empty);
        await Assert.That(second.IsSuccess).IsTrue().Because(second.Error ?? string.Empty);
        await Assert
            .That(second.RequireValue().Single().Manifest.Id)
            .IsEqualTo(first.RequireValue().Single().Manifest.Id);
        await Assert
            .That(
                secondBrowseCalls.Any(call =>
                    call.Arguments.Contains("ls-tree", StringComparer.Ordinal)
                    || call.Arguments.Contains("cat-file", StringComparer.Ordinal)
                    || call.Arguments.Contains("fetch", StringComparer.Ordinal)
                )
            )
            .IsFalse();
        await Assert
            .That(
                processRunner.Calls.Count(call =>
                    call.Arguments.Contains("cat-file", StringComparer.Ordinal)
                )
            )
            .IsEqualTo(1);
    }

    [Test]
    public async Task Discovery_WhenResolutionFails_DoesNotServeCachedCatalog()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource();
        var cache = new GitSourceCache(workspace.FileSystem, workspace.UserSettingsStore);
        var saved = cache.Save(
            workspace.Path,
            CreateCacheEntry(
                source,
                new PackManifest
                {
                    Id = "example",
                    Version = "1.0.0",
                    Author = "Example",
                    License = "MIT",
                },
                "packs/example"
            )
        );
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Failure("remote unavailable")
        );
        var discovery = new GitPackDiscovery(
            workspace.FileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            cache,
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore)
        );

        var result = await discovery.BrowseAsync(workspace.Path, source, 0);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("remote unavailable");
    }

    [Test]
    public async Task Discovery_WhenLockedCacheIsReused_RechecksCurrentTransportPolicy()
    {
        using var workspace = new TestWorkspace();
        var preferences = new CliPreferenceService(
            workspace.FileSystem,
            workspace.StateStore,
            workspace.UserSettingsStore
        );
        var source = CreateSource() with { Url = "http://example.test/packs.git" };
        var cache = new GitSourceCache(workspace.FileSystem, workspace.UserSettingsStore);
        var saved = cache.Save(
            workspace.Path,
            CreateCacheEntry(
                source,
                new PackManifest
                {
                    Id = "example",
                    Version = "1.0.0",
                    Author = "Example",
                    License = "MIT",
                },
                "packs/example"
            )
        );
        var processRunner = new ParameterManifestGitProcessRunner();
        var discovery = new GitPackDiscovery(
            workspace.FileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            cache,
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore)
        );
        await preferences.SetAsync(
            workspace.Path,
            "git.allow-insecure-transport",
            "true",
            CliPreferenceService.Scope.Global
        );

        var allowed = await discovery.BrowseCommitAsync(
            source,
            0,
            Commit,
            projectDirectory: workspace.Path
        );
        await preferences.SetAsync(
            workspace.Path,
            "git.allow-insecure-transport",
            "false",
            CliPreferenceService.Scope.Global
        );
        var denied = await discovery.BrowseCommitAsync(
            source,
            0,
            Commit,
            projectDirectory: workspace.Path
        );

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(allowed.IsSuccess).IsTrue().Because(allowed.Error ?? string.Empty);
        await Assert.That(denied.IsSuccess).IsFalse();
        await Assert.That(denied.Error).Contains("insecure http transport");
        await Assert.That(processRunner.Calls).Count().IsEqualTo(1);
        await Assert
            .That(processRunner.Calls.Single().TransportMode)
            .IsEqualTo(GitTransportMode.AllowHttp);
        await Assert.That(processRunner.Calls.Single().Arguments[^1]).IsEqualTo("HEAD");
    }

    [Test]
    public async Task Discovery_WhenLockedCatalogIsCached_RemoteFailurePreventsCacheReuse()
    {
        using var workspace = new TestWorkspace();
        var source = CreateSource();
        var cache = new GitSourceCache(workspace.FileSystem, workspace.UserSettingsStore);
        var saved = cache.Save(
            workspace.Path,
            CreateCacheEntry(
                source,
                new PackManifest
                {
                    Id = "example",
                    Version = "1.0.0",
                    Author = "Example",
                    License = "MIT",
                },
                "packs/example"
            )
        );
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Failure("Git authentication failed.")
        );
        var discovery = new GitPackDiscovery(
            workspace.FileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            cache,
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore)
        );

        var result = await discovery.BrowseCommitAsync(
            source,
            0,
            Commit,
            projectDirectory: workspace.Path
        );

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Git source 'git'");
        await Assert.That(processRunner.Arguments[^1]).IsEqualTo("HEAD");
        await Assert.That(processRunner.Calls).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Discovery_WhenLockedCacheLeaseWaitIsCanceled_PropagatesCancellation()
    {
        using var workspace = new TestWorkspace();
        var cache = new GitSourceCache(workspace.FileSystem, workspace.UserSettingsStore);
        var source = CreateSource();
        await Assert
            .That(
                cache
                    .Save(
                        workspace.Path,
                        CreateCacheEntry(
                            source,
                            new PackManifest
                            {
                                Id = "example",
                                Version = "1.0.0",
                                Author = "Example",
                                License = "MIT",
                            },
                            "packs/example"
                        )
                    )
                    .IsSuccess
            )
            .IsTrue();
        var processRunner = new ParameterManifestGitProcessRunner();
        var discovery = new GitPackDiscovery(
            workspace.FileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            cache,
            TestConsole.Create(),
            TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore)
        );
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var canceled = false;

        try
        {
            await discovery.BrowseCommitAsync(
                source,
                0,
                Commit,
                projectDirectory: workspace.Path,
                cancellationToken: cancellation.Token
            );
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }

        await Assert.That(canceled).IsTrue();
        await Assert.That(processRunner.Calls).IsEmpty();
    }

    [Test]
    public async Task Discovery_WhenCapturingManifestBatch_CapsOutputAtAggregateBudget()
    {
        var fileSystem = new MockFileSystem();
        var processRunner = new ParameterManifestGitProcessRunner();
        var discovery = new GitPackDiscovery(
            fileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(fileSystem),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(fileSystem)
        );
        var resourceLimits = ResourceLimits.Default with
        {
            PackManifestBytes = CatalogManifestBudget.MaximumManifestBytes,
        };

        var result = await discovery.BrowseAsync(@"C:\project", CreateSource(), 0, resourceLimits);

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert
            .That(processRunner.ManifestBatchOutputLimits.Single())
            .IsLessThanOrEqualTo(CatalogManifestBudget.MaximumManifestBytes);
    }

    [Test]
    public async Task Discovery_WhenManifestExceedsPerManifestLimit_ReturnsResourceLimitFailure()
    {
        var fileSystem = new MockFileSystem();
        const long manifestLimit = 16;
        var processRunner = new ParameterManifestGitProcessRunner(
            batchOutput: $"{ParameterManifestGitProcessRunner.ManifestObjectId} blob {manifestLimit + 1}\n"
        );
        var discovery = new GitPackDiscovery(
            fileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(fileSystem),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(fileSystem)
        );

        var result = await discovery.BrowseAsync(
            @"C:\project",
            CreateSource(),
            0,
            ResourceLimits.Default with
            {
                PackManifestBytes = manifestLimit,
            }
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(result.Error).Contains($"exceeds its {manifestLimit} byte limit");
    }

    [Test]
    public async Task Discovery_WhenManifestBatchExceedsAggregateLimit_ReturnsResourceLimitFailure()
    {
        var fileSystem = new MockFileSystem();
        var declaredSize = CatalogManifestBudget.MaximumManifestBytes + 1;
        var processRunner = new ParameterManifestGitProcessRunner(
            batchOutput: $"{ParameterManifestGitProcessRunner.ManifestObjectId} blob {declaredSize}\n"
        );
        var discovery = new GitPackDiscovery(
            fileSystem,
            processRunner,
            new GitRefResolver(processRunner),
            new GitSourceCache(fileSystem),
            TestConsole.Create(),
            TestGitTransportPolicy.Create(fileSystem)
        );

        var result = await discovery.BrowseAsync(
            @"C:\project",
            CreateSource(),
            0,
            ResourceLimits.Default with
            {
                PackManifestBytes = declaredSize,
            }
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert
            .That(result.ErrorKind)
            .IsEqualTo(ManifestOperationErrorKind.ResourceLimitExceeded);
        await Assert.That(result.Error).Contains("byte aggregate limit");
    }

    [Test]
    [Arguments("0123456789abcdef0123456789abcdef01234567")]
    [Arguments("0123456789ABCDEF0123456789ABCDEF01234567")]
    [Arguments("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [Arguments("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    public async Task RefResolver_WhenExactCommitIsResolved_ChecksRemoteUsingCurrentTransport(
        string commit
    )
    {
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput(string.Empty, string.Empty)
            )
        );
        var resolver = new GitRefResolver(processRunner);

        var result = await resolver.ResolveAsync(
            CreateSource() with
            {
                Ref = commit,
            },
            null,
            default,
            GitTransportMode.AllowHttp
        );

        await Assert
            .That(result.RequireValue().ResolvedCommit)
            .IsEqualTo(commit.ToLowerInvariant());
        await Assert
            .That(processRunner.Arguments)
            .IsEquivalentTo([
                "ls-remote",
                "--exit-code",
                "--",
                "https://example.test/packs.git",
                "HEAD",
            ]);
        await Assert
            .That(processRunner.Calls.Single().TransportMode)
            .IsEqualTo(GitTransportMode.AllowHttp);
        await Assert
            .That(processRunner.Calls.Single().RepositoryUrl)
            .IsEqualTo("https://example.test/packs.git");
    }

    [Test]
    public async Task RefResolver_WhenExactCommitRemoteCheckFails_DoesNotResolveCommit()
    {
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Failure("Git authentication failed.")
        );
        var resolver = new GitRefResolver(processRunner);

        var result = await resolver.ResolveAsync(
            CreateSource() with
            {
                Name = "engineering",
                Ref = Commit,
            },
            null,
            default
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Git source 'engineering'");
        await Assert.That(processRunner.Arguments[^1]).IsEqualTo("HEAD");
    }

    [Test]
    [Arguments("0123456789abcdef0123456789abcdef01234567")]
    [Arguments("0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    public async Task RefResolverCanonical_WhenExactCommitIsResolved_ChecksRemote(string commit)
    {
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput(string.Empty, string.Empty)
            )
        );
        var resolver = new GitRefResolver(processRunner);

        var result = await resolver.ResolveCanonicalRefAsync(
            "https://example.test/packs.git",
            commit,
            TimeSpan.FromSeconds(12),
            default,
            GitTransportMode.AllowGit,
            "git"
        );

        await Assert
            .That(result.RequireValue().ResolvedCommit)
            .IsEqualTo(commit.ToLowerInvariant());
        await Assert.That(processRunner.Timeout).IsEqualTo(TimeSpan.FromSeconds(12));
        await Assert
            .That(processRunner.Calls.Single().TransportMode)
            .IsEqualTo(GitTransportMode.AllowGit);
        await Assert.That(processRunner.Arguments[^1]).IsEqualTo("HEAD");
    }

    [Test]
    public async Task RefResolverCanonical_WhenExactCommitRemoteCheckFails_DoesNotResolveCommit()
    {
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Failure("repository unavailable")
        );
        var resolver = new GitRefResolver(processRunner);

        var result = await resolver.ResolveCanonicalRefAsync(
            "https://example.test/packs.git",
            Commit,
            null,
            default
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("repository unavailable");
        await Assert.That(processRunner.Arguments[^1]).IsEqualTo("HEAD");
    }

    [Test]
    public async Task RefResolver_WhenCachedDefaultBranchResolves_ReusesCachedBranch()
    {
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput($"{Commit}\trefs/heads/main\n", string.Empty)
            )
        );
        var resolver = new GitRefResolver(processRunner);

        var result = await resolver.ResolveAsync(
            CreateSource() with
            {
                Ref = null,
            },
            "main",
            default
        );

        await Assert.That(result.RequireValue().ResolvedCommit).IsEqualTo(Commit);
        await Assert.That(result.RequireValue().DefaultBranch).IsEqualTo("main");
        await Assert
            .That(processRunner.Arguments)
            .IsEquivalentTo([
                "ls-remote",
                "--exit-code",
                "--",
                "https://example.test/packs.git",
                "main",
            ]);
    }

    [Test]
    public async Task RefResolver_WhenRemoteHeadResolved_ParsesDefaultBranchAndCommit()
    {
        var resolver = new GitRefResolver(
            new FakeGitProcessRunner(
                ManifestOperationResult<GitProcessOutput>.Success(
                    new GitProcessOutput(
                        $"ref: refs/heads/main\tHEAD\n{Commit}\tHEAD\n",
                        string.Empty
                    )
                )
            )
        );

        var result = await resolver.ResolveAsync(CreateSource() with { Ref = null }, null, default);

        await Assert.That(result.RequireValue().ResolvedCommit).IsEqualTo(Commit);
        await Assert.That(result.RequireValue().DefaultBranch).IsEqualTo("main");
    }

    [Test]
    public async Task RefResolver_WhenGitAuthenticationFails_IdentifiesSourceAndIgnoreCommand()
    {
        var resolver = new GitRefResolver(
            new FakeGitProcessRunner(
                ManifestOperationResult<GitProcessOutput>.Failure(
                    "Git exited with code 128: Git authentication failed."
                )
            )
        );

        var result = await resolver.ResolveAsync(
            CreateSource() with
            {
                Name = "engineering",
                Ref = "main",
            },
            null,
            default
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Git source 'engineering'");
        await Assert.That(result.Error).Contains("luna sources ignore engineering");
    }

    [Test]
    public async Task RefResolver_WhenGitOutputIsTruncated_FailsWithoutParsing()
    {
        var resolver = new GitRefResolver(
            new FakeGitProcessRunner(
                ManifestOperationResult<GitProcessOutput>.Success(
                    new GitProcessOutput(
                        $"{Commit}\trefs/heads/main\n",
                        string.Empty,
                        StandardOutputTruncated: true
                    )
                )
            )
        );

        var result = await resolver.ResolveAsync(
            CreateSource() with
            {
                Ref = "main",
            },
            null,
            default
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("truncated");
    }

    [Test]
    public async Task RefResolver_WhenRepositoryLooksLikeGitOption_DoesNotRunGit()
    {
        var processRunner = new FakeGitProcessRunner(
            ManifestOperationResult<GitProcessOutput>.Success(
                new GitProcessOutput("unexpected", string.Empty)
            )
        );
        var resolver = new GitRefResolver(processRunner);

        var result = await resolver.ResolveAsync(
            CreateSource() with
            {
                Url = "--upload-pack=sh -c 'sentinel'@example.test:packs.git",
            },
            null,
            default
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(processRunner.Arguments).IsEmpty();
    }

    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private static ProjectConfiguration.GitSource CreateSource() =>
        new() { Name = "git", Url = "https://example.test/packs.git" };

    private static GitPackMaterializer CreateMaterializer(
        TestWorkspace workspace,
        PackContentCache cache,
        IGitProcessRunner processRunner,
        GitTransportPolicy? transportPolicy = null
    ) =>
        new(
            workspace.FileSystem,
            processRunner,
            TestConsole.Create(),
            transportPolicy
                ?? TestGitTransportPolicy.Create(workspace.FileSystem, workspace.UserSettingsStore),
            new NoOpOperationSnapshotSecurity(),
            packContentCache: cache
        );

    private static ResolvedPackGraph CreateRootGraph(
        ProjectConfiguration.GitSource source,
        string? commit = null,
        PackManifest? manifest = null,
        string packPath = "."
    )
    {
        var provenance = new GitSourceProvenance
        {
            Url = source.Url,
            Ref = source.Ref,
            Path = source.Path,
            ResolvedCommit = commit ?? Commit,
        };
        return new([
            new DiscoveredPack(
                "source",
                packPath,
                manifest
                    ?? new PackManifest
                    {
                        Id = "example",
                        Version = "1.0.0",
                        Author = "Example",
                        License = "MIT",
                    },
                provenance,
                packPath
            ),
        ]);
    }

    private static string GetSingleGitCacheEntry(TestWorkspace workspace, PackContentCache cache) =>
        workspace
            .FileSystem.Directory.EnumerateDirectories(cache.GetRoot(PackContentCacheProvider.Git))
            .Single();

    private static GitSourceCacheEntry CreateCacheEntry(
        ProjectConfiguration.GitSource source,
        PackManifest manifest,
        string packPath
    ) =>
        new()
        {
            Source = GitSourceCacheIdentity.Create(source),
            ResolvedCommit = Commit,
            Packs =
            [
                new GitCachedPack
                {
                    Id = manifest.Id,
                    Version = manifest.Version,
                    Manifest = manifest,
                    PackPath = packPath,
                },
            ],
        };

    private sealed class FakeGitProcessRunner(ManifestOperationResult<GitProcessOutput> result)
        : IGitProcessRunner
    {
        public IReadOnlyList<string> Arguments { get; private set; } = [];

        public List<GitProcessCall> Calls { get; } = [];

        public TimeSpan Timeout { get; private set; }

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        ) =>
            RunAsync(
                arguments,
                timeout,
                GitTransportMode.SecureOnly,
                repositoryUrl: null,
                cancellationToken: cancellationToken
            );

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            GitTransportMode transportMode,
            string? repositoryUrl,
            CancellationToken cancellationToken
        )
        {
            Arguments = arguments;
            Timeout = timeout;
            Calls.Add(new GitProcessCall(arguments, transportMode, repositoryUrl));
            return Task.FromResult(result);
        }
    }

    private sealed class CancellationRecordingGitProcessRunner : IGitProcessRunner
    {
        public List<CancellationToken> CancellationTokens { get; } = [];

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            CancellationTokens.Add(cancellationToken);
            return Task.FromResult(
                string.Equals(arguments[0], "ls-remote", StringComparison.Ordinal)
                    ? ManifestOperationResult<GitProcessOutput>.Success(
                        new GitProcessOutput(
                            $"ref: refs/heads/main\tHEAD\n{Commit}\tHEAD\n",
                            string.Empty
                        )
                    )
                    : ManifestOperationResult<GitProcessOutput>.Failure("Stop after resolution.")
            );
        }
    }

    private sealed class ParameterManifestGitProcessRunner(string? batchOutput = null)
        : IGitProcessRunner
    {
        public List<GitProcessCall> Calls { get; } = [];

        public List<long> ManifestBatchOutputLimits { get; } = [];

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
            Calls.Add(new GitProcessCall(arguments, transportMode, repositoryUrl));
            return ExecuteAsync(arguments);
        }

        public const string ManifestObjectId = "2222222222222222222222222222222222222222";
        private const string Manifest =
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nparameters:\n  enabled:\n    type: bool\n    default: true\n";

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
            Calls.Add(new GitProcessCall(arguments, transportMode, repositoryUrl));
            var isManifestBatch = arguments.Contains("cat-file", StringComparer.Ordinal);
            if (isManifestBatch)
            {
                ManifestBatchOutputLimits.Add(standardOutputByteLimit);
            }

            var output = isManifestBatch
                ? batchOutput
                    ?? $"{ManifestObjectId} blob {Encoding.UTF8.GetByteCount(Manifest)}\n{Manifest}\n"
                : string.Empty;
            return Task.FromResult(
                ManifestOperationResult<byte[]>.Success(Encoding.UTF8.GetBytes(output))
            );
        }

        private static Task<ManifestOperationResult<GitProcessOutput>> ExecuteAsync(
            IReadOnlyList<string> arguments
        )
        {
            var output =
                string.Equals(arguments[0], "ls-remote", StringComparison.Ordinal)
                    ? $"ref: refs/heads/main\tHEAD\n{Commit}\tHEAD\n"
                : arguments.Contains("ls-tree", StringComparer.Ordinal)
                    ? $"100644 blob {ManifestObjectId}\tpacks/example/pack.yml\0"
                : string.Empty;
            return Task.FromResult(
                ManifestOperationResult<GitProcessOutput>.Success(
                    new GitProcessOutput(output, string.Empty)
                )
            );
        }
    }

    private sealed record GitProcessCall(
        IReadOnlyList<string> Arguments,
        GitTransportMode TransportMode,
        string? RepositoryUrl
    );

    private sealed class CapturingGitProcessRunner(
        IFileSystem fileSystem,
        bool rootPack = false,
        string? manifest = null,
        bool failCheckout = false
    ) : IGitProcessRunner
    {
        public Action<IReadOnlyList<string>>? BeforeCommand { get; init; }

        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public List<GitProcessCall> Calls { get; } = [];

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken
        ) => ExecuteAsync(arguments, fileSystem, cancellationToken);

        public Task<ManifestOperationResult<GitProcessOutput>> RunAsync(
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            GitTransportMode transportMode,
            string? repositoryUrl,
            CancellationToken cancellationToken
        )
        {
            Calls.Add(new GitProcessCall(arguments, transportMode, repositoryUrl));
            return ExecuteAsync(arguments, fileSystem, cancellationToken);
        }

        private Task<ManifestOperationResult<GitProcessOutput>> ExecuteAsync(
            IReadOnlyList<string> arguments,
            IFileSystem fileSystem,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            BeforeCommand?.Invoke(arguments);
            Arguments.Add(arguments);
            if (arguments.Contains("checkout", StringComparer.Ordinal))
            {
                if (failCheckout)
                {
                    return Task.FromResult(
                        ManifestOperationResult<GitProcessOutput>.Failure("checkout unavailable")
                    );
                }

                var packDirectory = rootPack
                    ? arguments[1]
                    : fileSystem.Path.Combine(arguments[1], "packs", "example");
                fileSystem.Directory.CreateDirectory(packDirectory);
                fileSystem.File.WriteAllText(
                    fileSystem.Path.Combine(packDirectory, "pack.yml"),
                    manifest ?? "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\n"
                );
                if (rootPack)
                {
                    fileSystem.File.WriteAllText(
                        fileSystem.Path.Combine(arguments[1], ".git"),
                        "gitdir: ../repository.git-metadata\n"
                    );
                }
            }
            return Task.FromResult(
                ManifestOperationResult<GitProcessOutput>.Success(new GitProcessOutput("", ""))
            );
        }
    }

    private sealed class NoOpOperationSnapshotSecurity : IOperationSnapshotSecurity
    {
        public void ApplyDirectory(string path) { }

        public Stream CreateFile(IFileSystem fileSystem, string path) =>
            fileSystem.File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        public void MakeReadOnly(IFileSystem fileSystem, string root) { }

        public void PrepareForDelete(IFileSystem fileSystem, string root) { }
    }
}
