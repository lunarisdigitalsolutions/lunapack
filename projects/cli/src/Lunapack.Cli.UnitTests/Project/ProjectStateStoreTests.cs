using System.IO.Abstractions.TestingHelpers;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;

namespace Lunapack.Cli.UnitTests.Project;

public sealed class ProjectStateStoreTests
{
    [Test]
    public async Task Scenario_ProjectPolicyConfigured_PreservesValuesAndOmittedDefaults()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                "schemaVersion: 1\n"
                    + "sources: []\n"
                    + "packs: []\n"
                    + "policy:\n"
                    + "  version: 1\n"
                    + "  sources:\n"
                    + "    allow:\n"
                    + "      - type: git\n"
                    + "        url: https://github.com/example/packs.git\n"
                    + "        path: 'standards\\shared'\n"
                    + "    deny:\n"
                    + "      - type: local\n"
                    + "  git:\n"
                    + "    requireCommitPin: true\n"
                    + "  scripts:\n"
                    + "    allowedModes: [prompt, skip]\n"
                    + "  waivers:\n"
                    + "    - rule: git-commit-pin-required\n"
                    + "      subject: 'git:github.com/example/packs#/standards/shared'\n"
                    + "      reason: Migrate to commits\n"
                    + "      expiresOn: 2027-01-31\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);
        var saved = await stateStore.SaveAsync(projectDirectory, loaded.RequireValue());
        var reloaded = await stateStore.LoadAsync(projectDirectory);
        var contents = fileSystem.File.ReadAllText(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName)
        );

        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
        var policy = reloaded.RequireValue().Configuration.Policy;
        await Assert.That(policy).IsNotNull();
        await Assert.That(policy.RequireNotNull().Enforcement).IsNull();
        await Assert.That(policy.Sources?.Allow?.Single().Path).IsEqualTo("standards/shared");
        await Assert.That(policy.Git?.RequireCommitPin).IsTrue();
        await Assert.That(policy.Scripts?.AllowedModes).IsEquivalentTo(["prompt", "skip"]);
        await Assert.That(policy.Waivers).HasSingleItem();
        await Assert.That(contents).DoesNotContain("enforcement:");
    }

    [Test]
    public async Task Save_WhenPolicyIsOmitted_DoesNotPersistPolicy()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);

        var saved = await stateStore.SaveAsync(projectDirectory, CreateValidState());
        var contents = fileSystem.File.ReadAllText(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName)
        );

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(contents).DoesNotContain("policy:");
    }

    [Test]
    public async Task Load_WhenPolicyVersionUnsupported_ReturnsFailure()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData("schemaVersion: 1\nsources: []\npacks: []\npolicy:\n  version: 2\n")
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(loaded.IsSuccess).IsFalse();
        await Assert.That(loaded.Error).Contains("policy version must be 1");
    }

    [Test]
    [Arguments("policy:\n")]
    [Arguments("policy: null\n")]
    [Arguments("policy:\n  sources:\n    deny:\n")]
    [Arguments("policy:\n  version: 1\n  scripts:\n")]
    [Arguments("policy:\n  version: 1\n  scripts:\n    allowedModes:\n")]
    public async Task Load_WhenPolicyShapeContainsExplicitNull_ReturnsFailure(string policy)
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData($"schemaVersion: 1\nsources: []\npacks: []\n{policy}")
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );

        var loaded = await new ProjectStateStore(fileSystem).LoadAsync(projectDirectory);

        await Assert.That(loaded.IsSuccess).IsFalse();
        await Assert.That(loaded.Error).Contains("policy");
    }

    [Test]
    public async Task Validate_WhenPolicyValuesInvalid_ReturnsFocusedIssues()
    {
        var policies = new[]
        {
            new ProjectPolicy { Version = 1, Enforcement = "warn" },
            new ProjectPolicy
            {
                Version = 1,
                Scripts = new ProjectPolicy.ScriptRules { AllowedModes = [] },
            },
            new ProjectPolicy
            {
                Version = 1,
                Waivers =
                [
                    new ProjectPolicy.Waiver
                    {
                        Rule = "source-denied",
                        Subject = "git:github.com/example/packs#/",
                        Reason = "Migration",
                        ExpiresOn = "invalid",
                    },
                ],
            },
            new ProjectPolicy
            {
                Version = 1,
                Sources = new ProjectPolicy.SourceRules
                {
                    Deny =
                    [
                        new ProjectPolicy.SourceSelector
                        {
                            Type = "oci",
                            Path = "engineering//packs",
                        },
                    ],
                },
            },
        };

        foreach (var policy in policies)
        {
            var issues = ManifestModelValidator.Validate(
                new ProjectConfiguration { SchemaVersion = 1, Policy = policy }
            );
            await Assert.That(issues).IsNotEmpty();
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task LoadAndSave_WhenProjectScriptDenialConfigured_PreservesValue(bool scripts)
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                $"schemaVersion: 1\nsources: []\npacks: []\ntrust:\n  deny:\n    scripts: {scripts.ToString().ToLowerInvariant()}\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);
        var saved = await stateStore.SaveAsync(projectDirectory, loaded.RequireValue());
        var reloaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert
            .That(reloaded.RequireValue().Configuration.Trust.Deny?.Scripts)
            .IsEqualTo(scripts);
    }

    [Test]
    public async Task Scenario_LifecycleScriptPolicyConfigured_PreservesValues()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                "schemaVersion: 1\nsources: []\npacks: []\ntrust:\n  scripts:\n    allowedEnvironmentVariables:\n      - CUSTOM_PATH\n    timeoutSeconds: 30\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);
        var saved = await stateStore.SaveAsync(projectDirectory, loaded.RequireValue());
        var reloaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(reloaded.IsSuccess).IsTrue();
        await Assert
            .That(reloaded.RequireValue().Configuration.Trust.Scripts?.AllowedEnvironmentVariables)
            .Contains("CUSTOM_PATH");
        await Assert
            .That(reloaded.RequireValue().Configuration.Trust.Scripts?.TimeoutSeconds)
            .IsEqualTo(30);
    }

    [Test]
    public async Task Save_WhenStateValid_PersistsConfigurationAndLockFile()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);

        var saved = await stateStore.SaveAsync(projectDirectory, CreateValidState());
        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert.That(loaded.IsSuccess).IsTrue();
        var state = loaded.RequireValue();
        await Assert.That(state.Configuration.SchemaVersion).IsEqualTo(1);
        await Assert.That(state.Configuration.Trust.Sources).IsEmpty();
        await Assert.That(state.Configuration.Trust.Packs).IsEmpty();
        await Assert.That(state.Configuration.Variables).IsEmpty();
        await Assert.That(state.LockFile.SchemaVersion).IsEqualTo(1);
        var configuration = fileSystem.File.ReadAllText(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName)
        );
        await Assert.That(configuration).Contains("trust:");
        await Assert.That(configuration).Contains("variables: {}");
    }

    [Test]
    public async Task Save_WhenConfigurationContainsManagedTargetRemapping_PersistsRemapping()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);
        var state = CreateValidState() with
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 1,
                Remap = new ProjectConfiguration.Remapping
                {
                    Directories = { ["docs/adr"] = "docs/internal/01-architecture/decisions" },
                    Files = { ["docs/adr/template.md"] = "docs/adr/_template.md" },
                },
            },
        };

        var saved = await stateStore.SaveAsync(projectDirectory, state);
        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue();
        var remapping = loaded.RequireValue().Configuration.Remap;
        await Assert.That(remapping).IsNotNull();
        await Assert
            .That(remapping.RequireNotNull().Directories["docs/adr"])
            .IsEqualTo("docs/internal/01-architecture/decisions");
        await Assert
            .That(remapping.Files["docs/adr/template.md"])
            .IsEqualTo("docs/adr/_template.md");
    }

    [Test]
    public async Task Save_WhenVariableIsStringArray_RoundTripsOrderedValues()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);
        var state = CreateValidState();
        state.Configuration.Variables["features"] = new List<string> { "docker", "api" };

        var saved = await stateStore.SaveAsync(projectDirectory, state);
        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
        await Assert.That(loaded.IsSuccess).IsTrue().Because(loaded.Error ?? string.Empty);
        await Assert
            .That(loaded.RequireValue().Configuration.Variables["features"])
            .IsEquivalentTo(new List<string> { "docker", "api" });
    }

    [Test]
    public async Task LoadAndSave_WhenDocumentsContainWindowsPaths_UsesCanonicalPaths()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                "schemaVersion: 1\nsources:\n  - name: local\n    type: local\n    path: 'packs\\catalog'\npacks:\n  - id: example\n    version: 1.0.0\n    destination: 'docs\\generated'\ntrust:\n  sources: []\n  packs: []\nremap:\n  directories:\n    'docs\\adr': 'docs\\architecture\\adr'\n  files:\n    'docs\\adr\\template.md': 'docs\\adr\\_template.md'\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData(
                "schemaVersion: 1\npacks:\n  - id: example\n    version: 1.0.0\n    sourcePath: 'packs\\catalog'\n    sourceName: local\n    sourceIdentity:\n      type: local\n      path: 'packs\\catalog'\n    packPath: 'templates\\example'\n    destination: 'docs\\generated'\n    packs: []\n    managedFiles:\n      - declaredTargetPath: 'docs\\adr\\template.md'\n        targetPath: 'docs\\generated\\template.md'\n        sha256: 0000000000000000000000000000000000000000000000000000000000000000\n"
            )
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);
        var saved = await stateStore.SaveAsync(projectDirectory, loaded.RequireValue());
        var configuration = fileSystem.File.ReadAllText(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName)
        );
        var lockFile = fileSystem.File.ReadAllText(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName)
        );

        await Assert.That(saved.IsSuccess).IsTrue();
        await Assert
            .That(loaded.RequireValue().Configuration.Packs.Single().Destination)
            .IsEqualTo("docs/generated");
        await Assert
            .That(
                loaded.RequireValue().Configuration.Remap.RequireNotNull().Directories["docs/adr"]
            )
            .IsEqualTo("docs/architecture/adr");
        await Assert
            .That(loaded.RequireValue().LockFile.Packs.Single().ManagedFiles.Single().TargetPath)
            .IsEqualTo("docs/generated/template.md");
        await Assert.That(configuration).DoesNotContain("\\");
        await Assert.That(lockFile).DoesNotContain("\\");
    }

    [Test]
    public async Task Save_WhenConfigurationInvalid_DoesNotCreateProjectDocuments()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);
        var invalidState = CreateValidState() with
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 2,
                Sources =
                [
                    new ProjectConfiguration.LocalSource { Name = "local", Path = @"C:\packs" },
                ],
            },
        };

        var saved = await stateStore.SaveAsync(projectDirectory, invalidState);

        await Assert.That(saved.IsSuccess).IsFalse();
        await Assert.That(saved.Error ?? string.Empty).Contains("lunapack.yml validation failed");
        await Assert.That(saved.Error ?? string.Empty).Contains("schema version must be 1");
        await Assert
            .That(
                fileSystem.File.Exists(
                    fileSystem.Path.Combine(
                        projectDirectory,
                        ProjectStateStore.ConfigurationFileName
                    )
                )
            )
            .IsFalse();
        await Assert
            .That(
                fileSystem.File.Exists(
                    fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName)
                )
            )
            .IsFalse();
    }

    [Test]
    public async Task Save_WhenStateContainsGitSource_PersistsTypedGitSource()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);
        var state = CreateValidState() with
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 1,
                Sources =
                [
                    new ProjectConfiguration.GitSource
                    {
                        Name = "git",
                        Url = "https://example.test/packs.git",
                        Ref = "main",
                        Path = "packs",
                        TimeoutSeconds = 120,
                    },
                ],
            },
        };

        var saved = await stateStore.SaveAsync(projectDirectory, state);
        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue();
        var source = loaded.RequireValue().Configuration.Sources.Single();
        await Assert.That(source).IsTypeOf<ProjectConfiguration.GitSource>();
        var gitSource = (ProjectConfiguration.GitSource)source;
        await Assert.That(gitSource.Url).IsEqualTo("https://example.test/packs.git");
        await Assert.That(gitSource.Ref).IsEqualTo("main");
        await Assert.That(gitSource.Path).IsEqualTo("packs");
        await Assert.That(gitSource.TimeoutSeconds).IsEqualTo(120);
    }

    [Test]
    public async Task Save_WhenStateContainsOciSource_PersistsCanonicalOriginAndPath()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);
        var state = CreateValidState() with
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 1,
                Sources =
                [
                    new ProjectConfiguration.OciSource
                    {
                        Name = "private",
                        Url = "HTTPS://Registry.Example.TEST:443/team//packs/",
                        Username = "publisher",
                    },
                ],
            },
        };

        var saved = await stateStore.SaveAsync(projectDirectory, state);
        var loaded = await stateStore.LoadAsync(projectDirectory);
        var configuration = fileSystem.File.ReadAllText(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName)
        );

        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
        var source = loaded.RequireValue().Configuration.Sources.Single();
        await Assert.That(source).IsTypeOf<ProjectConfiguration.OciSource>();
        var ociSource = (ProjectConfiguration.OciSource)source;
        await Assert.That(ociSource.Url).IsEqualTo("https://registry.example.test");
        await Assert.That(ociSource.Path).IsEqualTo("team/packs");
        await Assert.That(ociSource.Username).IsEqualTo("publisher");
        await Assert.That(configuration).Contains("url: https://registry.example.test");
        await Assert.That(configuration).Contains("path: team/packs");
        await Assert.That(configuration).DoesNotContain("password");
    }

    [Test]
    [Arguments("ref: main")]
    [Arguments("timeoutSeconds: 120")]
    public async Task Load_WhenOciSourceDeclaresGitOnlyProperties_ReturnsFailure(
        string gitOnlyProperty
    )
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                $"schemaVersion: 1\nsources:\n  - name: private\n    type: oci\n    url: https://registry.example.test\n    {gitOnlyProperty}\npacks: []\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(loaded.IsSuccess).IsFalse();
        await Assert.That(loaded.Error).Contains("OCI sources do not support");
    }

    [Test]
    public async Task Save_WhenGitProvenanceUrlHasTrailingSlash_PersistsState()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);

        var saved = await stateStore.SaveAsync(
            projectDirectory,
            CreateGitSourceState($"{GetTestGitSourceUrl()}/")
        );
        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(saved.IsSuccess).IsTrue().Because(saved.Error ?? string.Empty);
        var persistedState = loaded.RequireValue();
        await Assert
            .That(persistedState.LockFile.Packs.Single().GitSource?.Url)
            .IsEqualTo($"{GetTestGitSourceUrl()}/");
    }

    [Test]
    public async Task Save_WhenGitRepositoryDoesNotMatchProvenance_ReturnsContextualError()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);

        var saved = await stateStore.SaveAsync(
            projectDirectory,
            CreateGitSourceState(GetTestGitSourceUrl("other.example.test"))
        );
        var error = saved.Error ?? string.Empty;

        await Assert.That(saved.IsSuccess).IsFalse();
        await Assert.That(error).Contains("lunapack-lock.yml validation failed");
        await Assert
            .That(error)
            .Contains(
                "Resolved pack 'example' from source 'git' has a Git repository URL mismatch between source identity and provenance."
            );
        await Assert.That(error).DoesNotContain("other.example.test");
        await Assert
            .That(
                fileSystem.File.Exists(
                    fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName)
                )
            )
            .IsFalse();
    }

    [Test]
    public async Task Load_WhenUnknownOptionalPropertiesDeclared_IgnoresValuesAndUsesDefaults()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                "schemaVersion: 1\nsources:\n  - name: local\n    type: local\n    path: source\n    futureOptions:\n      enabled: true\npacks: []\nfutureValues: [one, two]\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\nfutureOptions:\n  enabled: true\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(loaded.IsSuccess).IsTrue().Because(loaded.Error ?? string.Empty);
        var state = loaded.RequireValue();
        await Assert.That(state.Configuration.Variables).IsEmpty();
        await Assert.That(state.LockFile.Links).IsEmpty();
    }

    [Test]
    [Arguments(
        "schemaVersion: 1\nsources:\n  - name: local\n    name: replacement\n    type: local\n    path: source\npacks: []\n"
    )]
    [Arguments(
        "schemaVersion: 1\nsources:\n  - name: git\n    type: git\n    url: https://example.test/packs.git\n    timeoutSeconds: invalid\npacks: []\n"
    )]
    [Arguments(
        "schemaVersion: 1\nsources: []\npacks: []\nvariables:\n  mode: first\n  mode: second\n"
    )]
    public async Task Load_WhenConfigurationYamlIsAmbiguousOrMalformed_ReturnsFailure(
        string configuration
    )
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(configuration)
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData("schemaVersion: 1\npacks: []\n")
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(loaded.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Load_WhenLockContainsUnreachablePack_ReturnsFailure()
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.ConfigurationFileName),
            new MockFileData(
                "schemaVersion: 1\nsources:\n  - name: local\n    type: local\n    path: source\npacks:\n  - id: root\n    version: 1.0.0\ntrust:\n  sources: []\n  packs: []\n"
            )
        );
        fileSystem.AddFile(
            fileSystem.Path.Combine(projectDirectory, ProjectStateStore.LockFileName),
            new MockFileData(
                "schemaVersion: 1\npacks:\n  - id: root\n    version: 1.0.0\n    sourcePath: source\n    sourceName: local\n    sourceIdentity:\n      type: local\n      path: source\n    packPath: root\n    packs: []\n    managedFiles: []\n  - id: injected\n    version: 1.0.0\n    sourcePath: source\n    sourceName: local\n    sourceIdentity:\n      type: local\n      path: source\n    packPath: injected\n    packs: []\n    managedFiles: []\n"
            )
        );
        var stateStore = new ProjectStateStore(fileSystem);

        var loaded = await stateStore.LoadAsync(projectDirectory);

        await Assert.That(loaded.IsSuccess).IsFalse();
    }

    [Test]
    [Arguments("other", "source")]
    [Arguments("local", "other-source")]
    public async Task Save_WhenLockSourceDoesNotMatch_ReturnsFailure(
        string sourceName,
        string sourcePath
    )
    {
        var fileSystem = CreateFileSystem();
        const string projectDirectory = @"C:\project";
        fileSystem.AddDirectory(projectDirectory);
        var stateStore = new ProjectStateStore(fileSystem);

        var saved = await stateStore.SaveAsync(
            projectDirectory,
            CreateStateWithSourceIdentity(sourceName, sourcePath)
        );

        await Assert.That(saved.IsSuccess).IsFalse();
    }

    private static ProjectState CreateStateWithSourceIdentity(
        string sourceName,
        string sourcePath
    ) =>
        new()
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 1,
                Sources =
                [
                    new ProjectConfiguration.LocalSource { Name = "local", Path = "source" },
                ],
                Packs = [new ProjectConfiguration.RequestedPack { Id = "root", Version = "1.0.0" }],
            },
            LockFile = new ProjectLockFile
            {
                SchemaVersion = 1,
                Packs =
                [
                    new ProjectLockFile.ResolvedPack
                    {
                        Id = "root",
                        Version = "1.0.0",
                        SourceName = sourceName,
                        SourceIdentity = ConfiguredSourceIdentity.CreateLocal(sourcePath),
                        SourcePath = sourcePath,
                        PackPath = "root",
                    },
                ],
            },
        };

    private static ProjectState CreateGitSourceState(string provenanceUrl)
    {
        var source = new ProjectConfiguration.GitSource
        {
            Name = "git",
            Url = GetTestGitSourceUrl(),
            Ref = "main",
            Path = "packs",
            TimeoutSeconds = 120,
        };

        return new ProjectState
        {
            Configuration = new ProjectConfiguration
            {
                SchemaVersion = 1,
                Sources = [source],
                Packs =
                [
                    new ProjectConfiguration.RequestedPack { Id = "example", Version = "1.0.0" },
                ],
            },
            LockFile = new ProjectLockFile
            {
                SchemaVersion = 1,
                Packs =
                [
                    new ProjectLockFile.ResolvedPack
                    {
                        Id = "example",
                        Version = "1.0.0",
                        SourceName = source.Name,
                        SourceIdentity = ConfiguredSourceIdentity.Create(source),
                        GitSource = new GitSourceProvenance
                        {
                            Url = provenanceUrl,
                            Ref = source.Ref,
                            Path = source.Path,
                            ResolvedCommit = "0123456789abcdef0123456789abcdef01234567",
                        },
                        PackPath = "example",
                    },
                ],
            },
        };
    }

    private static ProjectState CreateValidState() =>
        new()
        {
            Configuration = new ProjectConfiguration { SchemaVersion = 1 },
            LockFile = new ProjectLockFile { SchemaVersion = 1 },
        };

    private static string GetTestGitSourceUrl(string host = "example.test") =>
        $"https://{host}/packs.git";

    private static MockFileSystem CreateFileSystem() => new();
}
