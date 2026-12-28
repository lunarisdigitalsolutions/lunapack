using Lunapack.Cli.Packs.Manifest;

namespace Lunapack.Cli.UnitTests.Packs.Manifest;

public sealed class PackManifestStoreTests
{
    [Test]
    [Arguments("json", false, "templateFormat requires 'template: true'.")]
    [Arguments("xml", true, "templateFormat must be 'json'.")]
    [Arguments("JSON", true, "templateFormat must be 'json'.")]
    [Arguments("''", true, "templateFormat must be 'json'.")]
    [Arguments("null", true, "templateFormat must be 'json'.")]
    [Arguments("Null", true, "templateFormat must be 'json'.")]
    [Arguments("NULL", true, "templateFormat must be 'json'.")]
    [Arguments("~", true, "templateFormat must be 'json'.")]
    [Arguments("", true, "templateFormat must be 'json'.")]
    [Arguments("!!null null", true, "unresolved tag")]
    public async Task Load_WhenTemplateFormatIsInvalid_RejectsManifest(
        string format,
        bool template,
        string expectedIssue
    )
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            $"id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nmanagedFiles:\n  - path: settings.sbn\n    target: settings.json\n    template: {(template ? "true" : "false")}\n    templateFormat: {format}\n"
        );

        var result = await new PackManifestStore(workspace.FileSystem).LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains(expectedIssue);
    }

    [Test]
    public async Task Update_WhenTemplateFormatIsNull_DoesNotMutateOrWrite()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        const string original =
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nmanagedFiles:\n- source: file\n  target: file\n  template: true\n  templateFormat: null\n";
        File.WriteAllText(path, original);
        var called = false;

        var result = await new PackManifestStore(workspace.FileSystem).UpdateAsync(
            workspace.Path,
            _ =>
            {
                called = true;
                return null;
            }
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("templateFormat must be 'json'.");
        await Assert.That(called).IsFalse();
        await Assert.That(File.ReadAllText(path)).IsEqualTo(original);
    }

    [Test]
    [Arguments(null, true)]
    [Arguments("json", false)]
    public async Task Validate_WhenJsonParameterIsDeclared_ReservesNameOnlyForJsonTemplates(
        string? format,
        bool isValid
    )
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example",
            License = "MIT",
            Parameters = { ["json"] = new PackManifest.PackParameter { Type = "string" } },
            ManagedFiles =
            [
                new PackManifest.PackManagedFile
                {
                    Path = "settings.sbn",
                    Target = "settings.json",
                    Template = true,
                    TemplateFormat = format,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        string[] expected = isValid
            ? []
            :
            [
                "Managed file 'settings.json' templateFormat reserves the pack parameter name 'json'.",
            ];
        await Assert.That(issues).IsEquivalentTo(expected);
    }

    [Test]
    public async Task Load_WhenReplacesDeclared_ReadsEarlierIds()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nreplaces:\n  - earlier\n  - original\n"
        );

        var result = await new PackManifestStore(workspace.FileSystem).LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert
            .That(string.Join(',', result.RequireValue().Replaces ?? []))
            .IsEqualTo("earlier,original");
    }

    [Test]
    [Arguments("earlier", "earlier", "Replaced pack IDs must be non-empty and unique.")]
    [Arguments("", "earlier", "Replaced pack IDs must be non-empty and unique.")]
    [Arguments("example", "earlier", "Pack 'example' cannot replace itself.")]
    [Arguments(
        "not_valid",
        "earlier",
        "Replaced pack ID 'not_valid' must use hyphen-separated alphanumeric segments."
    )]
    public async Task Validate_WhenReplacesIsInvalid_ReportsIssue(
        string first,
        string second,
        string expectedIssue
    )
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example",
            License = "MIT",
            Replaces = [first, second],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Contains(expectedIssue);
    }

    [Test]
    public async Task Validate_WhenReplacesExceedsLimit_ReportsIssue()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example",
            License = "MIT",
            Replaces = [.. Enumerable.Range(0, 17).Select(index => $"earlier-{index}")],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Contains("Pack cannot replace more than 16 pack IDs.");
    }

    [Test]
    [Arguments("\u001B")]
    [Arguments("\n")]
    [Arguments("\u202E")]
    public async Task Validate_WhenManagedPathContainsUnsafeUnicode_ReportsIssue(string suffix)
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example",
            License = "MIT",
            ManagedFiles =
            [
                new PackManifest.PackManagedFile
                {
                    Path = "README.md",
                    Target = $"docs/file{suffix}.md",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Contains("Managed file target must stay inside the project.");
        await Assert
            .That(issues.Any(issue => issue.Contains(suffix, StringComparison.Ordinal)))
            .IsFalse();
    }

    [Test]
    public async Task Validate_WhenManagedSelectorContainsTerminalControl_DoesNotEchoPath()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example",
            License = "MIT",
            ManagedFiles =
            [
                new PackManifest.PackManagedFile
                {
                    Path = "templates/\u001Bfile.txt",
                    Target = "docs/file.txt",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);
        var output = string.Join(Environment.NewLine, issues);

        await Assert.That(output).Contains("Managed file selector must stay inside its source.");
        await Assert.That(output).DoesNotContain("\u001B");
    }

    [Test]
    public async Task Load_WhenUnknownOptionalPropertiesDeclared_IgnoresValuesAndUsesDefaults()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nfutureOptions:\n  enabled: true\nparameters:\n  environment:\n    type: string\n    futureValues: [one, two]\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        var manifest = result.RequireValue();
        await Assert.That(manifest.Description).IsNull();
        await Assert.That(manifest.Parameters["environment"].Required).IsNull();
    }

    [Test]
    public async Task Load_WhenManifestMatchesByteLimit_AcceptsInput()
    {
        using var workspace = new TestWorkspace();
        const string contents = "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\n";
        File.WriteAllText(Path.Combine(workspace.Path, PackManifestStore.FileName), contents);
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path, contents.Length);

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
    }

    [Test]
    public async Task Load_WhenManifestExceedsByteLimit_RejectsBeforeParsing()
    {
        using var workspace = new TestWorkspace();
        const string contents = "id: example\nversion: 1.0.0\n#";
        File.WriteAllText(Path.Combine(workspace.Path, PackManifestStore.FileName), contents);
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path, contents.Length - 1);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("pack.yml");
        await Assert.That(result.Error).Contains($"{contents.Length - 1} byte limit");
        await Assert.That(result.Error).Contains("at least");
    }

    [Test]
    public async Task Load_WhenDirectInstallableIsNotBoolean_ReturnsFailure()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\ndirectInstallable: not-a-boolean\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Load_WhenDirectInstallableOmitted_DefaultsToTrue()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.RequireValue().DirectInstallable).IsTrue();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Load_WhenDirectInstallableDeclared_PreservesValue(bool directInstallable)
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            $"id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\ndirectInstallable: {directInstallable.ToString().ToLowerInvariant()}\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.RequireValue().DirectInstallable).IsEqualTo(directInstallable);
    }

    [Test]
    public async Task Update_WhenParameterHasRequiredWhen_PreservesExpressionAndOrder()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        File.WriteAllText(
            path,
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nparameters:\n  includeApi:\n    type: bool\n    default: true\n  apiName:\n    type: string\n    requiredWhen: includeApi\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Description = "Updated";
            return null;
        });

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        var content = File.ReadAllText(path);
        await Assert.That(content).Contains("requiredWhen: includeApi");
        await Assert
            .That(content.IndexOf("includeApi:", StringComparison.Ordinal))
            .IsLessThan(content.IndexOf("apiName:", StringComparison.Ordinal));
    }

    [Test]
    public async Task Update_WhenCandidateInvalid_PreservesOriginalBytes()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        const string original = "id: example\nversion: 1.0.0\n";
        File.WriteAllText(path, original);
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Version = "invalid";
            return null;
        });

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(File.ReadAllText(path)).IsEqualTo(original);
    }

    [Test]
    public async Task Update_WhenManifestExceedsByteLimit_PreservesOriginalBytes()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        const string original = "id: example\nversion: 1.0.0\n#";
        File.WriteAllText(path, original);
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(
            workspace.Path,
            manifest =>
            {
                manifest.Description = "Updated";
                return null;
            },
            original.Length - 1
        );

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("at least");
        await Assert.That(File.ReadAllText(path)).IsEqualTo(original);
    }

    [Test]
    public async Task Update_WhenDestinationChanges_PreservesConcurrentContent()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        const string original = "id: example\nversion: 1.0.0\n";
        const string concurrent = "id: concurrent\nversion: 2.0.0\n";
        File.WriteAllText(path, original);
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Description = "stale write";
            File.WriteAllText(path, concurrent);
            return null;
        });

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(File.ReadAllText(path)).IsEqualTo(concurrent);
    }

    [Test]
    public async Task Update_WhenAnotherWriterHoldsLock_PreservesOriginalBytes()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        var lockPath = Path.Combine(workspace.Path, $".{PackManifestStore.FileName}.lock");
        const string original = "id: example\nversion: 1.0.0\n";
        File.WriteAllText(path, original);
        using var writeLock = File.Open(
            lockPath,
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Description = "competing write";
            return null;
        });

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(File.ReadAllText(path)).IsEqualTo(original);
    }

    [Test]
    public async Task Update_WhenClosedLockFileExists_RecoversAndWritesManifest()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        var lockPath = Path.Combine(workspace.Path, $".{PackManifestStore.FileName}.lock");
        File.WriteAllText(
            path,
            "id: example\nversion: 1.0.0\nauthor: Example Author\nlicense: MIT\n"
        );
        File.WriteAllText(lockPath, string.Empty);
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Description = "Recovered";
            return null;
        });

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(File.ReadAllText(path)).Contains("description: Recovered");
    }

    [Test]
    public async Task Load_WhenManifestInvalid_ReportsStableManifestLocations()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        File.WriteAllText(
            path,
            "id: ''\nversion: invalid\nmanagedFiles:\n- source: ''\n  target: ''\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("$.id:");
        await Assert.That(result.Error).Contains("$.version:");
        await Assert.That(result.Error).Contains("$.managedFiles:");
    }

    [Test]
    public async Task Load_WhenTagsAndEnumInvalid_ReportsCollectionLocations()
    {
        using var workspace = new TestWorkspace();
        var tags = string.Join('\n', Enumerable.Range(1, 16).Select(index => $"- tag-{index}"));
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            $"id: example\nversion: 1.0.0\ntags:\n{tags}\nparameters:\n  environment:\n    type: enum\n    values:\n    - dev\n    - dev\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.Error).Contains("$.tags:");
        await Assert.That(result.Error).Contains("$.parameters:");
    }

    [Test]
    public async Task Load_WhenParameterPropertyIsDuplicated_ReturnsFailure()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\nparameters:\n  environment:\n    type: string\n    type: bool\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("Duplicate pack parameter property 'type'");
    }

    [Test]
    public async Task Load_WhenCompositeBindingIsStringArray_PreservesOrderedValues()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example\nlicense: MIT\npacks:\n  - id: child\n    version: 1.0.0\n    parameters:\n      features: [docker, api]\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsTrue().Because(result.Error ?? string.Empty);
        await Assert
            .That(result.RequireValue().Packs.Single().Parameters["features"])
            .IsEquivalentTo(new List<string> { "docker", "api" });
    }

    [Test]
    public async Task Load_WhenMixedHooksDeclared_PreservesOrderAndNormalizesFiles()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example Author\nlicense: MIT\nhooks:\n  preInstall:\n    - type: instruction\n      file: instructions\\setup.md\n    - type: script\n      command: dotnet\n      arguments:\n        - tool\n        - restore\n    - type: script\n      file: scripts\\setup.ps1\n      runner: pwsh\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsTrue();
        var hooks = result.RequireValue().Hooks.RequireNotNull().PreInstall.RequireNotNull();
        await Assert
            .That(string.Join(",", hooks.Select(hook => hook.Type)))
            .IsEqualTo("instruction,script,script");
        await Assert.That(hooks[0].File).IsEqualTo("instructions/setup.md");
        await Assert.That(hooks[2].File).IsEqualTo("scripts/setup.ps1");
        await Assert.That(hooks[0].Templating ?? false).IsFalse();
    }

    [Test]
    public async Task Update_WhenHooksSerialized_WritesTypedItemsInOrder()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        File.WriteAllText(
            path,
            "id: example\nversion: 1.0.0\nauthor: Example Author\nlicense: MIT\nmanagedFiles:\n- source: README.md\n  target: README.md\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Hooks = new PackManifest.PackHooks
            {
                PostInstall =
                [
                    new PackManifest.PackHook
                    {
                        Type = "instruction",
                        File = "instructions/setup.md",
                    },
                    new PackManifest.PackHook { Type = "script", Command = "dotnet" },
                ],
            };
            return null;
        });
        var contents = File.ReadAllText(path);

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(contents).Contains("hooks:");
        await Assert.That(contents).Contains("type: instruction");
        await Assert.That(contents).Contains("type: script");
        await Assert
            .That(contents.IndexOf("type: instruction", StringComparison.Ordinal))
            .IsLessThan(contents.IndexOf("type: script", StringComparison.Ordinal));
        await Assert.That(contents).DoesNotContain("scripts:");
    }

    [Test]
    public async Task Load_WhenLegacyScriptsDeclared_IsRejected()
    {
        using var workspace = new TestWorkspace();
        File.WriteAllText(
            Path.Combine(workspace.Path, PackManifestStore.FileName),
            "id: example\nversion: 1.0.0\nauthor: Example Author\nlicense: MIT\nscripts:\n  postInstall:\n    command: dotnet\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.LoadAsync(workspace.Path);

        await Assert.That(result.IsSuccess).IsFalse();
        await Assert.That(result.Error).Contains("scripts");
    }

    [Test]
    public async Task Update_WhenMutationValid_PreservesUnrelatedModeledValues()
    {
        using var workspace = new TestWorkspace();
        var path = Path.Combine(workspace.Path, PackManifestStore.FileName);
        File.WriteAllText(
            path,
            "id: example\nname: Example\nversion: 1.0.0\nauthor: Example Author\nlicense: MIT\nparameters:\n  enabled:\n    type: bool\nmanagedFiles:\n- source: README.md\n  target: README.md\n"
        );
        var store = new PackManifestStore(workspace.FileSystem);

        var result = await store.UpdateAsync(workspace.Path, manifest =>
        {
            manifest.Description = "Description";
            return null;
        });
        var loaded = await store.LoadAsync(workspace.Path);
        var loadedManifest = loaded.RequireValue();

        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(loadedManifest.Name).IsEqualTo("Example");
        await Assert.That(loadedManifest.Parameters).ContainsKey("enabled");
        await Assert.That(loadedManifest.ManagedFiles.Single().Target).IsEqualTo("README.md");
    }
}
