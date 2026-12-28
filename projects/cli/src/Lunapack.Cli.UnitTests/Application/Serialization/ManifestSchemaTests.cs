using System.Text.Json;
using System.Text.RegularExpressions;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.UnitTests.Application.Serialization;

public sealed class ManifestSchemaTests
{
    private static readonly string[] _ociSchemaFileNames =
    [
        "lunapack.schema.json",
        "lunapack-lock.schema.json",
        "lunapack-user-settings.schema.json",
    ];

    [Test]
    public async Task Scenario_ProjectSchemaDeclaresVersionedPolicyWithTypedRules()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack.schema.json")
            )
        );
        var root = schema.RootElement;
        var definitions = root.GetProperty("definitions");
        var policyProperty = root.GetProperty("properties").GetProperty("policy");
        var policy = definitions.GetProperty("projectPolicy");
        var required = policy
            .GetProperty("required")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        var selectors = definitions.GetProperty("projectPolicySourceSelector");
        var waiver = definitions.GetProperty("projectPolicyWaiver");

        await Assert
            .That(policyProperty.GetProperty("$ref").GetString())
            .IsEqualTo("#/definitions/projectPolicy");
        await Assert.That(required).Contains("version");
        await Assert.That(policy.GetProperty("additionalProperties").GetBoolean()).IsFalse();
        await Assert
            .That(
                policy
                    .GetProperty("properties")
                    .GetProperty("enforcement")
                    .GetProperty("default")
                    .GetString()
            )
            .IsEqualTo("report");
        await Assert.That(selectors.GetProperty("oneOf").GetArrayLength()).IsEqualTo(3);
        await Assert.That(waiver.GetProperty("required").GetArrayLength()).IsEqualTo(4);
        await Assert
            .That(
                waiver
                    .GetProperty("properties")
                    .GetProperty("expiresOn")
                    .GetProperty("format")
                    .GetString()
            )
            .IsEqualTo("date");
    }

    [Test]
    public async Task PackSchema_WhenManagedFileTargetDeclared_RequiresSafeRelativePath()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var target = schema
            .RootElement.GetProperty("definitions")
            .GetProperty("managedFile")
            .GetProperty("properties")
            .GetProperty("target")
            .GetProperty("$ref")
            .GetString();

        await Assert.That(target).IsEqualTo("#/definitions/sourceRelativePath");
    }

    [Test]
    public async Task PackSchema_WhenJsonTemplateFormatDeclared_RequiresTemplateOptIn()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var managedFile = schema.RootElement.GetProperty("definitions").GetProperty("managedFile");
        var format = managedFile.GetProperty("properties").GetProperty("templateFormat");
        var requiredWhen = managedFile.GetProperty("if").GetProperty("required");
        var consequence = managedFile.GetProperty("then");

        await Assert.That(format.GetProperty("const").GetString()).IsEqualTo("json");
        await Assert.That(requiredWhen[0].GetString()).IsEqualTo("templateFormat");
        await Assert.That(consequence.GetProperty("required")[0].GetString()).IsEqualTo("template");
        await Assert
            .That(
                consequence
                    .GetProperty("properties")
                    .GetProperty("template")
                    .GetProperty("const")
                    .GetBoolean()
            )
            .IsTrue();
    }

    [Test]
    public async Task LockSchema_WhenEffectiveTargetDeclared_RequiresSafeRelativePath()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack-lock.schema.json")
            )
        );
        var definitions = schema.RootElement.GetProperty("definitions");

        await Assert
            .That(
                definitions
                    .GetProperty("managedFile")
                    .GetProperty("properties")
                    .GetProperty("targetPath")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo("#/definitions/repositoryRelativePath");
        await Assert
            .That(
                definitions
                    .GetProperty("linkFile")
                    .GetProperty("properties")
                    .GetProperty("targetPath")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo("#/definitions/repositoryRelativePath");
    }

    [Test]
    [Arguments("localResolvedPack", "localManifestSha256")]
    [Arguments("managedFile", "localCopySourcePath")]
    public async Task LockSchema_WhenLocalExportEvidenceIsOmitted_KeepsLegacyLocksValid(
        string definition,
        string property
    )
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack-lock.schema.json")
            )
        );
        var entry = schema.RootElement.GetProperty("definitions").GetProperty(definition);

        await Assert.That(entry.GetProperty("properties").TryGetProperty(property, out _)).IsTrue();
        await Assert
            .That(entry.GetProperty("required").EnumerateArray().Select(field => field.GetString()))
            .DoesNotContain(property);
    }

    [Test]
    public async Task Scenario_OciLockSchema_RequiresSerializedProvenanceFields()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack-lock.schema.json")
            )
        );
        var provenance = schema
            .RootElement.GetProperty("definitions")
            .GetProperty("ociSourceProvenance");
        var definitions = schema.RootElement.GetProperty("definitions");
        var requiredFields = provenance
            .GetProperty("required")
            .EnumerateArray()
            .Select(property => property.GetString())
            .ToHashSet(StringComparer.Ordinal);
        var properties = provenance.GetProperty("properties");
        var ociResolvedPack = definitions.GetProperty("ociResolvedPack");
        var resolvedPackTypes = definitions
            .GetProperty("resolvedPack")
            .GetProperty("oneOf")
            .EnumerateArray()
            .Select(schemaType => schemaType.GetProperty("$ref").GetString());

        foreach (
            var field in new[]
            {
                "contentSize",
                "contentDigest",
                "manifestDigest",
                "registryUrl",
                "repository",
                "tag",
            }
        )
        {
            await Assert.That(requiredFields.Contains(field)).IsTrue();
            await Assert.That(properties.TryGetProperty(field, out _)).IsTrue();
        }

        await Assert.That(resolvedPackTypes).Contains("#/definitions/ociResolvedPack");
        await Assert
            .That(
                definitions
                    .GetProperty("gitResolvedPack")
                    .GetProperty("properties")
                    .TryGetProperty("ociResolvedPack", out _)
            )
            .IsFalse();
        await Assert
            .That(
                ociResolvedPack
                    .GetProperty("properties")
                    .GetProperty("ociSource")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo("#/definitions/ociSourceProvenance");
        await Assert
            .That(properties.GetProperty("contentSize").GetProperty("type").GetString())
            .IsEqualTo("integer");
    }

    [Test]
    public async Task Scenario_OciPublicSchemas_RequireHttpsRegistryUrls()
    {
        foreach (var schemaFileName in _ociSchemaFileNames)
        {
            var isProjectSchema = string.Equals(
                schemaFileName,
                "lunapack.schema.json",
                StringComparison.Ordinal
            );
            var urlDefinition = isProjectSchema ? "ociRegistryUrl" : "ociRegistryOrigin";
            var sourceDefinition = isProjectSchema ? "ociSource" : "ociSourceIdentity";
            await Assert
                .That(GetSchemaReference(schemaFileName, sourceDefinition, "url"))
                .IsEqualTo($"#/definitions/{urlDefinition}");
            await Assert.That(GetSchemaFormat(schemaFileName, urlDefinition)).IsEqualTo("uri");
            await Assert
                .That(GetSchemaFormat(schemaFileName, "ociRegistryOrigin"))
                .IsEqualTo("uri");
            await AssertValidOciRegistryUrlPatternsAsync(
                schemaFileName,
                urlDefinition,
                isProjectSchema
            );
            await AssertInvalidOciRegistryUrlPatternsAsync(schemaFileName, urlDefinition);
        }
    }

    [Test]
    public async Task Scenario_OciPublicSchemas_RejectInvalidRepositoryPaths()
    {
        foreach (var schemaFileName in _ociSchemaFileNames)
        {
            var sourceDefinition = string.Equals(
                schemaFileName,
                "lunapack.schema.json",
                StringComparison.Ordinal
            )
                ? "ociSource"
                : "ociSourceIdentity";
            await Assert
                .That(GetSchemaReference(schemaFileName, sourceDefinition, "path"))
                .IsEqualTo("#/definitions/ociRepositoryPath");
            await Assert
                .That(GetSchemaMaxLength(schemaFileName, "ociRepositoryPath"))
                .IsEqualTo(255);

            await Assert
                .That(MatchesSchemaPattern(schemaFileName, "ociRepositoryPath", "packs/backend"))
                .IsTrue();
            await Assert
                .That(
                    MatchesSchemaPattern(schemaFileName, "ociRepositoryPath", "engineering__team")
                )
                .IsTrue();

            foreach (
                var invalidPath in new[]
                {
                    "Packs/backend",
                    "packs/../backend",
                    "/packs",
                    "-invalid",
                }
            )
            {
                await Assert
                    .That(MatchesSchemaPattern(schemaFileName, "ociRepositoryPath", invalidPath))
                    .IsFalse();
            }

            if (
                string.Equals(schemaFileName, "lunapack-lock.schema.json", StringComparison.Ordinal)
            )
            {
                await Assert
                    .That(GetSchemaReference(schemaFileName, "ociSourceProvenance", "registryUrl"))
                    .IsEqualTo("#/definitions/ociRegistryOrigin");
                await Assert
                    .That(GetSchemaReference(schemaFileName, "ociSourceProvenance", "repository"))
                    .IsEqualTo("#/definitions/ociRepositoryPath");
            }
        }
    }

    [Test]
    public async Task ProjectSchema_WhenRequestedPackDeclared_AllowsPackRemapping()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack.schema.json")
            )
        );
        var remap = schema
            .RootElement.GetProperty("definitions")
            .GetProperty("requestedPack")
            .GetProperty("properties")
            .GetProperty("remap")
            .GetProperty("$ref")
            .GetString();

        await Assert.That(remap).IsEqualTo("#/definitions/remapping");
    }

    [Test]
    public async Task PackSchema_WhenCompositeReferenceDeclared_AllowsPackRemapping()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var definitions = schema.RootElement.GetProperty("definitions");
        var remap = definitions
            .GetProperty("packReference")
            .GetProperty("properties")
            .GetProperty("remap")
            .GetProperty("$ref")
            .GetString();
        var mapping = definitions.GetProperty("pathMapping");

        await Assert.That(remap).IsEqualTo("#/definitions/remapping");
        await Assert
            .That(mapping.GetProperty("additionalProperties").GetProperty("$ref").GetString())
            .IsEqualTo("#/definitions/sourceRelativePath");
    }

    [Test]
    public async Task ProjectSchema_WhenTrustDeclared_AllowsDenialWithoutGrantCollections()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack.schema.json")
            )
        );
        var definitions = schema.RootElement.GetProperty("definitions");
        var projectTrust = definitions.GetProperty("projectTrust");
        var denial = definitions.GetProperty("scriptDenial");

        await Assert.That(projectTrust.TryGetProperty("required", out _)).IsFalse();
        await Assert
            .That(projectTrust.GetProperty("properties").TryGetProperty("deny", out _))
            .IsTrue();
        await Assert
            .That(
                denial
                    .GetProperty("properties")
                    .GetProperty("scripts")
                    .GetProperty("default")
                    .GetBoolean()
            )
            .IsFalse();
    }

    [Test]
    public async Task Scenario_ProjectSchemaDeclaresLifecyclePolicy_UsesOptionalBoundedFields()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack.schema.json")
            )
        );
        var definitions = schema.RootElement.GetProperty("definitions");
        var projectTrust = definitions.GetProperty("projectTrust");
        var policy = definitions.GetProperty("lifecycleHookPolicy");
        var policyProperties = policy.GetProperty("properties");
        var variableNames = policyProperties.GetProperty("allowedEnvironmentVariables");
        var timeout = policyProperties.GetProperty("timeoutSeconds");

        await Assert.That(projectTrust.TryGetProperty("required", out _)).IsFalse();
        await Assert
            .That(
                projectTrust
                    .GetProperty("properties")
                    .GetProperty("scripts")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo("#/definitions/lifecycleHookPolicy");
        await Assert.That(policy.GetProperty("additionalProperties").GetBoolean()).IsFalse();
        await Assert.That(variableNames.GetProperty("uniqueItems").GetBoolean()).IsTrue();
        await Assert
            .That(variableNames.GetProperty("items").GetProperty("minLength").GetInt32())
            .IsEqualTo(1);
        await Assert.That(timeout.GetProperty("type").GetString()).IsEqualTo("integer");
        await Assert.That(timeout.GetProperty("minimum").GetInt32()).IsEqualTo(1);
        await Assert.That(timeout.GetProperty("maximum").GetInt32()).IsEqualTo(1800);
    }

    [Test]
    public async Task ProjectSchema_WhenPreferencesDeclared_AllowsOnlyOptionalBooleanValues()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(AppContext.BaseDirectory, "TestData", "lunapack.schema.json")
            )
        );
        var root = schema.RootElement;
        var preferences = root.GetProperty("properties").GetProperty("preferences");
        var preferenceSchema = root.GetProperty("definitions").GetProperty("cliPreferences");
        var gitPreferences = root.GetProperty("definitions").GetProperty("gitPreferences");
        var catalogPreferences = root.GetProperty("definitions").GetProperty("catalogPreferences");
        var nextStepPreferences = root.GetProperty("definitions")
            .GetProperty("nextStepPreferences");
        var requiredProperties = root.GetProperty("required")
            .EnumerateArray()
            .Select(property => property.GetString())
            .ToArray();

        await Assert
            .That(preferences.GetProperty("$ref").GetString())
            .IsEqualTo("#/definitions/cliPreferences");
        await Assert.That(requiredProperties).DoesNotContain("preferences");
        await Assert
            .That(preferenceSchema.GetProperty("additionalProperties").GetBoolean())
            .IsFalse();
        await Assert
            .That(
                preferenceSchema
                    .GetProperty("properties")
                    .GetProperty("git")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo("#/definitions/gitPreferences");
        await Assert
            .That(gitPreferences.GetProperty("additionalProperties").GetBoolean())
            .IsFalse();
        await Assert
            .That(
                gitPreferences
                    .GetProperty("properties")
                    .GetProperty("allowInsecureTransport")
                    .GetProperty("type")
                    .GetString()
            )
            .IsEqualTo("boolean");
        await Assert
            .That(catalogPreferences.GetProperty("additionalProperties").GetBoolean())
            .IsFalse();
        await Assert
            .That(
                catalogPreferences
                    .GetProperty("properties")
                    .GetProperty("onlyComposites")
                    .GetProperty("type")
                    .GetString()
            )
            .IsEqualTo("boolean");
        await Assert
            .That(nextStepPreferences.GetProperty("additionalProperties").GetBoolean())
            .IsFalse();
        await Assert
            .That(
                nextStepPreferences
                    .GetProperty("properties")
                    .GetProperty("enabled")
                    .GetProperty("type")
                    .GetString()
            )
            .IsEqualTo("boolean");
    }

    [Test]
    public async Task UserSettingsSchema_WhenTrustDeclared_SeparatesDenialFromAcknowledgements()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "TestData",
                    "lunapack-user-settings.schema.json"
                )
            )
        );
        var definitions = schema.RootElement.GetProperty("definitions");
        var userTrust = definitions.GetProperty("userTrust");
        var localTrust = definitions.GetProperty("localProjectTrust");
        var acknowledgements = definitions.GetProperty("trustAcknowledgements");

        await Assert.That(userTrust.TryGetProperty("required", out _)).IsFalse();
        await Assert.That(localTrust.TryGetProperty("required", out _)).IsFalse();
        await Assert
            .That(userTrust.GetProperty("properties").TryGetProperty("deny", out _))
            .IsTrue();
        await Assert
            .That(localTrust.GetProperty("properties").TryGetProperty("deny", out _))
            .IsTrue();
        await Assert
            .That(localTrust.GetProperty("properties").TryGetProperty("ignoredSources", out _))
            .IsFalse();
        await Assert
            .That(acknowledgements.GetProperty("properties").TryGetProperty("deny", out _))
            .IsFalse();
    }

    [Test]
    public async Task UserSettingsSchema_WhenPreferencesDeclared_SharesTypedPreferenceContract()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "TestData",
                    "lunapack-user-settings.schema.json"
                )
            )
        );
        var definitions = schema.RootElement.GetProperty("definitions");
        var expectedReference = "#/definitions/cliPreferences";
        var gitPreferences = definitions.GetProperty("gitPreferences");

        await Assert
            .That(
                definitions
                    .GetProperty("userTrust")
                    .GetProperty("properties")
                    .GetProperty("preferences")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo(expectedReference);
        await Assert
            .That(
                definitions
                    .GetProperty("localProjectTrust")
                    .GetProperty("properties")
                    .GetProperty("preferences")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo(expectedReference);
        await Assert
            .That(
                definitions
                    .GetProperty("cliPreferences")
                    .GetProperty("additionalProperties")
                    .GetBoolean()
            )
            .IsFalse();
        await Assert
            .That(
                definitions
                    .GetProperty("cliPreferences")
                    .GetProperty("properties")
                    .GetProperty("git")
                    .GetProperty("$ref")
                    .GetString()
            )
            .IsEqualTo("#/definitions/gitPreferences");
        await Assert
            .That(
                gitPreferences
                    .GetProperty("properties")
                    .GetProperty("allowInsecureTransport")
                    .GetProperty("type")
                    .GetString()
            )
            .IsEqualTo("boolean");
    }

    [Test]
    public async Task PackManifest_WhenRequiredMetadataMissing_IsRejected()
    {
        var manifest = new PackManifest { Id = "example", Version = "1.0.0" };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Contains("Pack author is required.");
        await Assert.That(issues).Contains("Pack license is required.");
    }

    [Test]
    public async Task PackManifest_WhenOptionalMetadataEmpty_IsRejected()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = string.Empty,
            License = "MIT",
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Contains("Pack author cannot be empty.");
    }

    [Test]
    public async Task PackManifest_WhenParameterDefaultMatchesType_IsAccepted()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Parameters = new Dictionary<string, PackManifest.PackParameter>(StringComparer.Ordinal)
            {
                ["includeCi"] = new() { Type = "bool", Default = true },
            },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task PackManifest_WhenRequiredWhenUsesEarlierParameters_IsAccepted()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters = new Dictionary<string, PackManifest.PackParameter>(
            StringComparer.Ordinal
        )
        {
            ["features"] = new()
            {
                Type = "enum",
                Multiple = true,
                Values = ["api"],
                Default = new List<object> { "api" },
            },
            ["includeApi"] = new() { Type = "bool", Default = true },
            ["apiName"] = new()
            {
                Type = "string",
                RequiredWhen = "isDefault(includeApi) && \"api\" in features",
            },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task PackManifest_WhenRequiredWhenReferencesLaterParameter_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters = new Dictionary<string, PackManifest.PackParameter>(
            StringComparer.Ordinal
        )
        {
            ["apiName"] = new() { Type = "string", RequiredWhen = "includeApi" },
            ["includeApi"] = new() { Type = "bool", Default = true },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains(
                "Parameter 'apiName' requiredWhen references parameter 'includeApi', which must be defined earlier."
            );
    }

    [Test]
    public async Task PackManifest_WhenRequiredAndRequiredWhenAreDeclared_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["apiName"] = new PackManifest.PackParameter
        {
            Type = "string",
            Required = true,
            RequiredWhen = "includeApi",
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains("Parameter 'apiName' cannot declare both required and requiredWhen.");
    }

    [Test]
    public async Task PackManifest_WhenEnumDefaultIsNotAllowed_IsRejected()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Parameters = new Dictionary<string, PackManifest.PackParameter>(StringComparer.Ordinal)
            {
                ["license"] = new()
                {
                    Type = "enum",
                    Values = ["mit"],
                    Default = "apache-2.0",
                },
            },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains("Enum parameter 'license' default must be one of its values.");
    }

    [Test]
    public async Task PackManifest_WhenMultiSelectEnumDefaultIsAllowed_IsAccepted()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["features"] = new PackManifest.PackParameter
        {
            Type = "enum",
            Multiple = true,
            Values = ["api", "docker"],
            Default = new List<object> { "api", "docker" },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task PackManifest_WhenMultiSelectEnumDefaultContainsUnknownValue_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["features"] = new PackManifest.PackParameter
        {
            Type = "enum",
            Multiple = true,
            Values = ["api"],
            Default = new List<object> { "docker" },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains("Enum parameter 'features' defaults must be among its values.");
    }

    [Test]
    public async Task PackManifest_WhenMultiSelectEnumDefaultContainsDuplicate_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["features"] = new PackManifest.PackParameter
        {
            Type = "enum",
            Multiple = true,
            Values = ["api"],
            Default = new List<object> { "api", "api" },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains("Parameter 'features' has a default value incompatible with its type.");
    }

    [Test]
    public async Task PackManifest_WhenMultipleUsedForString_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["features"] = new PackManifest.PackParameter
        {
            Type = "string",
            Multiple = true,
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains("Parameter 'features' can only set multiple for enum values.");
    }

    [Test]
    [Arguments("example-pack", true)]
    [Arguments("Example-Pack2", true)]
    [Arguments("example_pack", false)]
    [Arguments("-example", false)]
    [Arguments("example-", false)]
    [Arguments("example--pack", false)]
    public async Task PackManifest_WhenIdProvided_RequiresKebabCase(string id, bool expectedValid)
    {
        var manifest = new PackManifest
        {
            Id = id,
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues.Count == 0).IsEqualTo(expectedValid);
    }

    [Test]
    public async Task PackManifest_WhenCompositeReferenceIdIsNotKebabCase_IsRejected()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Packs = [new PackManifest.PackReference { Id = "example_pack", Version = "1.0.0" }],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains(
                "Pack reference ID 'example_pack' must use hyphen-separated alphanumeric segments."
            );
    }

    [Test]
    public async Task PackManifest_WhenCompositeReferenceConditionIsEmpty_IsRejected()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Packs =
            [
                new PackManifest.PackReference
                {
                    Id = "dependency",
                    Version = "1.0.0",
                    Condition = string.Empty,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Contains("Pack reference condition cannot be empty.");
    }

    [Test]
    public async Task PackManifest_WhenLifecycleRuntimeConditionValid_IsAccepted()
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Hooks = new PackManifest.PackHooks
            {
                PreInstall =
                [
                    new PackManifest.PackHook
                    {
                        Type = "script",
                        Command = "tool",
                        Condition = "previousScriptState() == \"failed\" || scriptsSkipped()",
                    },
                ],
            },
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    [Arguments("previousScriptState() == \"unsupported\"", true)]
    [Arguments("scriptsSkipped()", false)]
    public async Task PackManifest_WhenRuntimeConditionInvalidForContext_IsRejected(
        string condition,
        bool lifecycle
    )
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            ManagedFiles = lifecycle
                ? []
                :
                [
                    new PackManifest.PackManagedFile
                    {
                        Source = "source",
                        Target = "target",
                        Condition = condition,
                    },
                ],
            Hooks = lifecycle
                ? new PackManifest.PackHooks
                {
                    PreInstall =
                    [
                        new PackManifest.PackHook
                        {
                            Type = "script",
                            Command = "tool",
                            Condition = condition,
                        },
                    ],
                }
                : null,
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(
                issues.Any(issue =>
                    issue.Contains("condition is invalid", StringComparison.Ordinal)
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task PackManifest_WhenPackReferenceConditionUsesSingleQuotes_NamesPackReferenceAndCondition()
    {
        var manifest = CreateConditionManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "some-pack",
                Version = "1.0.0",
                Condition = "platform == 'github'",
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert
            .That(issues)
            .Contains(
                "Pack reference 'some-pack' condition is invalid in pack 'example': "
                    + "Condition contains unexpected token ''' at position 12. "
                    + "Write string literals in double quotes. Condition: platform == 'github'"
            );
    }

    [Test]
    [Arguments("platform == 'github'")]
    [Arguments("platform ==")]
    [Arguments("platform == \"github\" &&")]
    [Arguments("(includeApi")]
    [Arguments("includeApi == \"true\"")]
    [Arguments("otherPackParameter = \"value\"")]
    public async Task PackManifest_WhenConditionCannotBeParsed_IsRejectedEverywhere(
        string condition
    )
    {
        var manifest = CreateConditionManifest();
        manifest.ManagedFiles =
        [
            new PackManifest.PackManagedFile
            {
                Source = "source",
                Target = "target.txt",
                Condition = condition,
            },
        ];
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "some-pack",
                Version = "1.0.0",
                Condition = condition,
            },
        ];
        manifest.Hooks = new PackManifest.PackHooks
        {
            PostInstall =
            [
                new PackManifest.PackHook
                {
                    Type = "script",
                    Command = "tool",
                    Condition = condition,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        string[] subjects =
        [
            "Managed file 'target.txt' condition is invalid in pack 'example': ",
            "Pack reference 'some-pack' condition is invalid in pack 'example': ",
            "Lifecycle hook in 'postInstall' condition is invalid in pack 'example': ",
        ];
        foreach (var subject in subjects)
        {
            await Assert
                .That(
                    issues.Count(issue =>
                        issue.StartsWith(subject, StringComparison.Ordinal)
                        && issue.EndsWith($" Condition: {condition}", StringComparison.Ordinal)
                    )
                )
                .IsEqualTo(1);
        }
    }

    [Test]
    [Arguments("platform == \"github\"")]
    [Arguments("includeApi && (platform != \"azure\" || !includeApi)")]
    [Arguments("\"api\" in features || isDefault(platform)")]
    [Arguments("otherPackFlag && otherPackName == \"value\" && \"x\" in otherPackList")]
    public async Task PackManifest_WhenConditionIsValid_IsAcceptedEverywhere(string condition)
    {
        var manifest = CreateConditionManifest();
        manifest.ManagedFiles =
        [
            new PackManifest.PackManagedFile
            {
                Source = "source",
                Target = "target.txt",
                Condition = condition,
            },
        ];
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "some-pack",
                Version = "1.0.0",
                Condition = condition,
            },
        ];
        manifest.Hooks = new PackManifest.PackHooks
        {
            PostInstall =
            [
                new PackManifest.PackHook
                {
                    Type = "script",
                    Command = "tool",
                    Condition = condition,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    private static PackManifest CreateConditionManifest() =>
        new()
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Parameters = new Dictionary<string, PackManifest.PackParameter>(StringComparer.Ordinal)
            {
                ["platform"] = new()
                {
                    Type = "enum",
                    Values = ["github", "azure"],
                    Default = "github",
                },
                ["includeApi"] = new() { Type = "bool", Default = false },
                ["features"] = new()
                {
                    Type = "enum",
                    Multiple = true,
                    Values = ["api", "docs"],
                },
            },
        };

    [Test]
    public async Task PackSchema_WhenIdDeclared_RequiresKebabCase()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var pattern = schema
            .RootElement.GetProperty("properties")
            .GetProperty("id")
            .GetProperty("pattern")
            .GetString()
            ?? throw new InvalidOperationException("Pack ID schema pattern is missing.");
        await Assert
            .That(
                Regex.IsMatch(
                    "example-pack",
                    pattern,
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(1)
                )
            )
            .IsTrue();
        await Assert
            .That(
                Regex.IsMatch(
                    "example_pack",
                    pattern,
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(1)
                )
            )
            .IsFalse();
    }

    [Test]
    [Arguments("https://lunapack.dev/packs/example", true)]
    [Arguments("HTTPS://lunapack.dev/packs/example", true)]
    [Arguments("http://", false)]
    [Arguments("https://exa mple.test", false)]
    [Arguments("relative/home", false)]
    [Arguments("ftp://lunapack.dev/example", false)]
    public async Task PackManifest_WhenHomepageProvided_ValidatesAbsoluteWebUri(
        string homepage,
        bool expectedValid
    )
    {
        var manifest = new PackManifest
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Example Author",
            License = "MIT",
            Homepage = homepage,
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues.Count == 0).IsEqualTo(expectedValid);
    }

    [Test]
    [Arguments("https://lunapack.dev/packs/example", true)]
    [Arguments("HTTPS://lunapack.dev/packs/example", true)]
    [Arguments("http://", false)]
    [Arguments("https://exa mple.test", false)]
    [Arguments("ftp://lunapack.dev/example", false)]
    public async Task PackSchema_WhenHomepageProvided_MatchesRuntimeUriBoundary(
        string homepage,
        bool expectedValid
    )
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var pattern = schema
            .RootElement.GetProperty("properties")
            .GetProperty("homepage")
            .GetProperty("pattern")
            .GetString()
            ?? throw new InvalidOperationException("Pack homepage schema pattern is missing.");
        await Assert
            .That(
                Regex.IsMatch(
                    homepage,
                    pattern,
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromSeconds(1)
                )
            )
            .IsEqualTo(expectedValid);
    }

    [Test]
    public async Task PackSchema_WhenRequiredMetadataDeclared_RequiresAuthorAndLicense()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );

        var requiredProperties = schema
            .RootElement.GetProperty("required")
            .EnumerateArray()
            .Select(property => property.GetString())
            .ToArray();

        await Assert.That(requiredProperties).Contains("author");
        await Assert.That(requiredProperties).Contains("license");
    }

    [Test]
    public async Task PackSchema_WhenDraftDeclared_DefinesOptionalFalseDefault()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );

        var draft = schema.RootElement.GetProperty("properties").GetProperty("draft");
        var requiredProperties = schema
            .RootElement.GetProperty("required")
            .EnumerateArray()
            .Select(property => property.GetString())
            .ToArray();

        await Assert.That(draft.GetProperty("type").GetString()).IsEqualTo("boolean");
        await Assert.That(draft.GetProperty("default").GetBoolean()).IsFalse();
        await Assert.That(requiredProperties).DoesNotContain("draft");
    }

    [Test]
    public async Task PackSchema_WhenDirectInstallableDeclared_DefinesOptionalTrueDefault()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var directInstallable = schema
            .RootElement.GetProperty("properties")
            .GetProperty("directInstallable");
        var requiredProperties = schema
            .RootElement.GetProperty("required")
            .EnumerateArray()
            .Select(property => property.GetString())
            .ToArray();

        await Assert.That(directInstallable.GetProperty("type").GetString()).IsEqualTo("boolean");
        await Assert.That(directInstallable.GetProperty("default").GetBoolean()).IsTrue();
        await Assert.That(requiredProperties).DoesNotContain("directInstallable");
    }

    [Test]
    public async Task PackSchema_WhenHooksDeclared_DefinesOrderedTypedUnionAndRejectsLegacyProperty()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var root = schema.RootElement;
        var properties = root.GetProperty("properties");
        var definitions = root.GetProperty("definitions");
        var hookVariants = definitions
            .GetProperty("lifecycleHook")
            .GetProperty("oneOf")
            .EnumerateArray()
            .Select(variant => variant.GetProperty("$ref").GetString())
            .ToArray();

        await Assert.That(properties.TryGetProperty("hooks", out _)).IsTrue();
        await Assert.That(properties.TryGetProperty("scripts", out _)).IsFalse();
        await Assert
            .That(definitions.GetProperty("lifecycleHookList").GetProperty("minItems").GetInt32())
            .IsEqualTo(1);
        await Assert
            .That(string.Join(",", hookVariants))
            .IsEqualTo("#/definitions/scriptHook,#/definitions/instructionHook");
        await Assert
            .That(
                definitions
                    .GetProperty("scriptHook")
                    .GetProperty("properties")
                    .TryGetProperty("condition", out _)
            )
            .IsTrue();
        await Assert
            .That(
                definitions
                    .GetProperty("instructionHook")
                    .GetProperty("properties")
                    .TryGetProperty("condition", out _)
            )
            .IsTrue();
    }

    [Test]
    public async Task PackSchema_WhenMultiSelectDeclared_DefinesArrayContracts()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var definitions = schema.RootElement.GetProperty("definitions");
        var parameter = definitions.GetProperty("parameter");
        var parameterVariants = parameter.GetProperty("oneOf").EnumerateArray().ToArray();

        await Assert
            .That(parameter.GetProperty("properties").TryGetProperty("multiple", out _))
            .IsTrue();
        await Assert.That(parameterVariants).Count().IsEqualTo(4);
        await Assert
            .That(definitions.GetProperty("stringArray").GetProperty("uniqueItems").GetBoolean())
            .IsTrue();
    }

    [Test]
    public async Task PackSchema_WhenRequiredWhenDeclared_DefinesExclusiveConditionContract()
    {
        using var schema = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "pack.schema.json"))
        );
        var parameter = schema.RootElement.GetProperty("definitions").GetProperty("parameter");
        var exclusion = parameter
            .GetProperty("allOf")[0]
            .GetProperty("not")
            .GetProperty("required")
            .EnumerateArray()
            .Select(property => property.GetString() ?? string.Empty)
            .ToArray();

        await Assert
            .That(parameter.GetProperty("properties").TryGetProperty("requiredWhen", out _))
            .IsTrue();
        await Assert.That(exclusion).IsEquivalentTo(["required", "requiredWhen"]);
    }

    [Test]
    public async Task PackManifest_WhenManagedFileStrategyInvalid_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.ManagedFiles[0].Strategy = new PackManifest.PackManagedFileStrategy
        {
            Type = "copy",
            Method = "lines",
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task PackManifest_WhenEnumValuesDuplicated_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["environment"] = new PackManifest.PackParameter
        {
            Type = "enum",
            Values = ["development", "development"],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task PackManifest_WhenHooksOmitted_IsAccepted()
    {
        var manifest = CreateValidPackManifest();

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task PackManifest_WhenMixedHooksValid_PreservesDeclarationOrder()
    {
        var manifest = CreateValidPackManifest();
        manifest.Hooks = new PackManifest.PackHooks
        {
            PreInstall =
            [
                new PackManifest.PackHook { Type = "instruction", File = "instructions/setup.md" },
                new PackManifest.PackHook
                {
                    Type = "script",
                    Command = "dotnet",
                    Arguments = ["tool", "restore"],
                },
                new PackManifest.PackHook
                {
                    Type = "script",
                    File = "scripts/setup.ps1",
                    Runner = "pwsh",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
        await Assert
            .That(string.Join(",", manifest.Hooks.PreInstall.Select(hook => hook.Type)))
            .IsEqualTo("instruction,script,script");
    }

    [Test]
    public async Task PackManifest_WhenInstructionOnly_IsAccepted()
    {
        var manifest = CreateValidPackManifest();
        manifest.ManagedFiles = [];
        manifest.Hooks = new PackManifest.PackHooks
        {
            PostInstall =
            [
                new PackManifest.PackHook
                {
                    Type = "instruction",
                    File = "instructions/setup.md",
                    Templating = true,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task PackManifest_WhenHookEventEmpty_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Hooks = new PackManifest.PackHooks { PreInstall = [] };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    [Arguments("script", "scripts/setup.ps1", "pwsh", "dotnet")]
    [Arguments("script", "scripts/setup.ps1", null, null)]
    [Arguments("instruction", "instructions/setup.txt", null, null)]
    [Arguments("instruction", "../instructions/setup.md", null, null)]
    [Arguments("unknown", "instructions/setup.md", null, null)]
    public async Task PackManifest_WhenHookMalformed_IsRejected(
        string type,
        string file,
        string? runner,
        string? command
    )
    {
        var manifest = CreateValidPackManifest();
        manifest.Hooks = new PackManifest.PackHooks
        {
            PreInstall =
            [
                new PackManifest.PackHook
                {
                    Type = type,
                    File = file,
                    Runner = runner,
                    Command = command,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task PackManifest_WhenTypeSpecificPropertiesMixed_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Hooks = new PackManifest.PackHooks
        {
            PreInstall =
            [
                new PackManifest.PackHook
                {
                    Type = "instruction",
                    File = "instructions/setup.md",
                    Command = "dotnet",
                },
                new PackManifest.PackHook
                {
                    Type = "script",
                    Command = "dotnet",
                    Templating = false,
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).Count().IsEqualTo(2);
    }

    [Test]
    public async Task PackManifest_WhenHookFilesUseWindowsSeparators_NormalizesBothTypes()
    {
        var manifest = CreateValidPackManifest();
        manifest.Hooks = new PackManifest.PackHooks
        {
            PreInstall =
            [
                new PackManifest.PackHook
                {
                    Type = "script",
                    File = @"scripts\setup.ps1",
                    Runner = "pwsh",
                },
                new PackManifest.PackHook { Type = "instruction", File = @"instructions\setup.md" },
            ],
        };

        var normalized = PackManifestPathNormalizer.Normalize(manifest);

        await Assert
            .That(
                normalized
                    .Hooks.RequireNotNull()
                    .PreInstall.RequireNotNull()
                    .Select(hook => hook.File ?? throw new InvalidOperationException())
            )
            .IsEquivalentTo(["scripts/setup.ps1", "instructions/setup.md"]);
    }

    [Test]
    public async Task PackManifest_WhenReferenceSuppressionValid_IsAccepted()
    {
        var manifest = CreateValidPackManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                DisabledHooks = ["preInstall", "postUpdate"],
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task PackManifest_WhenReferenceRemappingValid_IsNormalizedAndAccepted()
    {
        var manifest = CreateValidPackManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                Remap = new PackManifest.PackRemapping
                {
                    Directories = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [@"docs\adr"] = @"docs\internal\adr",
                    },
                    Files = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [@"docs\generated.md"] = "@ignore",
                    },
                },
            },
        ];

        var normalized = PackManifestPathNormalizer.Normalize(manifest);
        var issues = ManifestModelValidator.Validate(normalized);

        await Assert.That(issues).IsEmpty();
        await Assert
            .That(normalized.Packs.Single().Remap.RequireNotNull().Directories)
            .ContainsKey("docs/adr");
        await Assert
            .That(normalized.Packs.Single().Remap.RequireNotNull().Files["docs/generated.md"])
            .IsEqualTo("@ignore");
    }

    [Test]
    [Arguments("../docs", "docs")]
    [Arguments("docs", "../outside")]
    [Arguments("", "docs")]
    public async Task PackManifest_WhenReferenceRemappingUnsafe_IsRejected(
        string source,
        string target
    )
    {
        var manifest = CreateValidPackManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                Remap = new PackManifest.PackRemapping
                {
                    Directories = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [source] = target,
                    },
                },
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task PackManifest_WhenReferenceParameterIsUniqueStringArray_IsAccepted()
    {
        var manifest = CreateValidPackManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                Parameters = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["features"] = new List<object> { "api", "docker" },
                },
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    [Arguments("${{ parentName }}")]
    [Arguments("${{ iif(isAngular, \"angular\", \"react\") }}")]
    [Arguments("prefix-${{ parentName }}")]
    [Arguments("${{ parentName }} suffix")]
    public async Task PackManifest_WhenReferenceParameterExpressionValid_IsAccepted(string value)
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["parentName"] = new() { Type = "string" };
        manifest.Parameters["isAngular"] = new() { Type = "bool" };
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                Parameters = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["framework"] = value,
                },
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    [Arguments("${{ unknown }}")]
    [Arguments("${{ scriptsSkipped() }}")]
    [Arguments("${{ iif(isAngular, true, \"false\") }}")]
    [Arguments("${{ parentName")]
    public async Task PackManifest_WhenReferenceParameterExpressionInvalid_IsRejected(string value)
    {
        var manifest = CreateValidPackManifest();
        manifest.Parameters["parentName"] = new() { Type = "string" };
        manifest.Parameters["isAngular"] = new() { Type = "bool" };
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                Parameters = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["framework"] = value,
                },
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task PackManifest_WhenReferenceSuppressionDuplicated_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                DisabledHooks = ["preInstall", "preInstall"],
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task PackManifest_WhenReferenceSuppressionUnknown_IsRejected()
    {
        var manifest = CreateValidPackManifest();
        manifest.Packs =
        [
            new PackManifest.PackReference
            {
                Id = "dependency",
                Version = "1.0.0",
                DisabledHooks = ["preRemove"],
            },
        ];

        var issues = ManifestModelValidator.Validate(manifest);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenLocalSourceAbsolute_IsRejected()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Sources = [new ProjectConfiguration.LocalSource { Name = "local", Path = @"C:\packs" }],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenGitSourcePathUnsafe_IsRejected()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Sources =
            [
                new ProjectConfiguration.GitSource
                {
                    Name = "git",
                    Url = "https://example.test/packs.git",
                    Path = "../packs",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenSourceAndRequestedPackValid_IsAccepted()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Sources = [new ProjectConfiguration.LocalSource { Name = "local", Path = "packs" }],
            Packs =
            [
                new ProjectConfiguration.RequestedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    Destination = "config",
                },
            ],
            Variables = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["enableFeature"] = true,
            },
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenVariableIsUniqueStringArray_IsAccepted()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Variables = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["features"] = new List<object> { "api", "docker" },
            },
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenVariableArrayContainsDuplicate_IsRejected()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Variables = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["features"] = new List<object> { "api", "api" },
            },
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenSourceNamesDuplicated_IsRejected()
    {
        var configuration = new ProjectConfiguration
        {
            SchemaVersion = 1,
            Sources =
            [
                new ProjectConfiguration.LocalSource { Name = "shared", Path = "packs" },
                new ProjectConfiguration.GitSource
                {
                    Name = "shared",
                    Url = "https://example.test/packs.git",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenProjectTrustValid_IsAccepted()
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust = new ProjectConfiguration.ProjectTrust
        {
            Sources = ["local"],
            Packs = [new ProjectConfiguration.TrustedPack { Id = "example", Source = "local" }],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenProjectTrustDuplicated_IsRejected()
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust = new ProjectConfiguration.ProjectTrust
        {
            Sources = ["local", "local"],
            Packs =
            [
                new ProjectConfiguration.TrustedPack { Id = "example", Source = "local" },
                new ProjectConfiguration.TrustedPack { Id = "example", Source = "local" },
            ],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    [Arguments(1)]
    [Arguments(1800)]
    public async Task Scenario_LifecycleTimeoutIsAtBoundary_IsAccepted(int timeoutSeconds)
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust.Scripts = new LifecycleHookPolicy
        {
            AllowedEnvironmentVariables = ["CUSTOM_PATH"],
            TimeoutSeconds = timeoutSeconds,
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    [Arguments(0)]
    [Arguments(1801)]
    public async Task Scenario_LifecycleTimeoutIsOutOfRange_IsRejected(int timeoutSeconds)
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust.Scripts = new LifecycleHookPolicy { TimeoutSeconds = timeoutSeconds };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    [Arguments("")]
    [Arguments("CUSTOM=VALUE")]
    [Arguments("CUSTOM\0VALUE")]
    public async Task Scenario_LifecycleVariableNameIsInvalid_IsRejected(string variableName)
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust.Scripts = new LifecycleHookPolicy
        {
            AllowedEnvironmentVariables = [variableName],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task Scenario_LifecycleVariableNameIsDuplicated_IsRejected()
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust.Scripts = new LifecycleHookPolicy
        {
            AllowedEnvironmentVariables = ["CUSTOM_PATH", "CUSTOM_PATH"],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectConfiguration_WhenPackTrustUnboundOrVersioned_IsRejected()
    {
        var configuration = CreateConfigurationWithSource();
        configuration.Trust = new ProjectConfiguration.ProjectTrust
        {
            Packs =
            [
                new ProjectConfiguration.TrustedPack { Id = "example@1.0.0", Source = "unknown" },
            ],
        };

        var issues = ManifestModelValidator.Validate(configuration);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenGitCommitMissing_IsRejected()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    PackPath = "example",
                    GitSource = new GitSourceProvenance
                    {
                        Url = "https://example.test/packs.git",
                        ResolvedCommit = "not-a-commit",
                    },
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenManagedFileHashInvalid_IsRejected()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    SourcePath = "packs",
                    PackPath = "example",
                    ManagedFiles =
                    [
                        new ProjectLockFile.ManagedFile
                        {
                            TargetPath = "content.txt",
                            Sha256 = "invalid",
                        },
                    ],
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenLocalSourceIdentityValid_IsAccepted()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    SourceName = "local",
                    SourceIdentity = new ConfiguredSourceIdentity
                    {
                        Type = "local",
                        Path = "packs",
                    },
                    SourcePath = "packs",
                    PackPath = "example",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenSourceIdentityMissing_IsRejected()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    SourcePath = "packs",
                    PackPath = "example",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenGitIdentityAndProvenanceValid_IsAccepted()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    SourceName = "git",
                    SourceIdentity = new ConfiguredSourceIdentity
                    {
                        Type = "git",
                        Url = GetTestGitSourceUrl("example.test"),
                        Ref = "main",
                        Path = "packs",
                    },
                    GitSource = new GitSourceProvenance
                    {
                        Url = GetTestGitSourceUrl("example.test"),
                        Ref = "main",
                        Path = "packs",
                        ResolvedCommit = "0123456789abcdef0123456789abcdef01234567",
                    },
                    PackPath = "example",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenGitUrlsDifferOnlyByTrailingSlash_IsAccepted()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    SourceName = "git",
                    SourceIdentity = new ConfiguredSourceIdentity
                    {
                        Type = "git",
                        Url = GetTestGitSourceUrl("example.test"),
                        Ref = "main",
                        Path = "packs",
                    },
                    GitSource = new GitSourceProvenance
                    {
                        Url = $"{GetTestGitSourceUrl("example.test")}/",
                        Ref = "main",
                        Path = "packs",
                        ResolvedCommit = "0123456789abcdef0123456789abcdef01234567",
                    },
                    PackPath = "example",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task ProjectLockFile_WhenGitIdentityDiffersFromProvenance_IsRejected()
    {
        var lockFile = new ProjectLockFile
        {
            SchemaVersion = 1,
            Packs =
            [
                new ProjectLockFile.ResolvedPack
                {
                    Id = "example",
                    Version = "1.0.0",
                    SourceName = "git",
                    SourceIdentity = new ConfiguredSourceIdentity
                    {
                        Type = "git",
                        Url = GetTestGitSourceUrl("other.example.test"),
                    },
                    GitSource = new GitSourceProvenance
                    {
                        Url = GetTestGitSourceUrl("example.test"),
                        ResolvedCommit = "0123456789abcdef0123456789abcdef01234567",
                    },
                    PackPath = "example",
                },
            ],
        };

        var issues = ManifestModelValidator.Validate(lockFile);

        await Assert.That(issues).IsNotEmpty();
        await Assert
            .That(
                issues.Any(issue =>
                    issue.Contains(
                        "Resolved pack 'example' from source 'git' has a Git repository URL mismatch between source identity and provenance.",
                        StringComparison.Ordinal
                    )
                )
            )
            .IsTrue();
        await Assert.That(string.Join("; ", issues)).DoesNotContain("other.example.test");
    }

    [Test]
    public async Task UserSettings_WhenProjectPathRelative_IsRejected()
    {
        var settings = new UserSettings
        {
            Projects = new Dictionary<string, LocalProjectTrust>(StringComparer.Ordinal)
            {
                ["relative/project"] = new(),
            },
        };

        var issues = ManifestModelValidator.Validate(settings);

        await Assert.That(issues).IsNotEmpty();
    }

    [Test]
    public async Task UserSettings_WhenGlobalSourceAndPackTrustValid_IsAccepted()
    {
        var source = new ConfiguredSourceIdentity
        {
            Type = "local",
            Path = ProjectPath.Normalize(Path.GetFullPath("packs")),
        };
        var settings = new UserSettings
        {
            Global = new UserTrust
            {
                Sources = [source],
                Packs = [new TrustedPackIdentity { Id = "example", Source = source }],
            },
        };

        var issues = ManifestModelValidator.Validate(settings);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task UserSettings_WhenCanonicalProjectKeyValid_IsAccepted()
    {
        var projectPath = ProjectPath.Normalize(Path.GetFullPath("project"));
        var settings = new UserSettings
        {
            Projects = new Dictionary<string, LocalProjectTrust>(StringComparer.Ordinal)
            {
                [projectPath] = new(),
            },
        };

        var issues = ManifestModelValidator.Validate(settings);

        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task UserSettings_WhenTrustEntriesDuplicated_IsRejected()
    {
        var source = new ConfiguredSourceIdentity
        {
            Type = "local",
            Path = ProjectPath.Normalize(Path.GetFullPath("packs")),
        };
        var pack = new TrustedPackIdentity { Id = "example", Source = source };
        var settings = new UserSettings
        {
            Global = new UserTrust { Sources = [source, source], Packs = [pack, pack] },
        };

        var issues = ManifestModelValidator.Validate(settings);

        await Assert.That(issues).IsNotEmpty();
    }

    private static ProjectConfiguration CreateConfigurationWithSource() =>
        new()
        {
            SchemaVersion = 1,
            Sources = [new ProjectConfiguration.LocalSource { Name = "local", Path = "packs" }],
        };

    private static string GetSchemaFormat(string schemaFileName, string definitionName)
    {
        using var schema = LoadOciSchema(schemaFileName);
        return schema
            .RootElement.GetProperty("definitions")
            .GetProperty(definitionName)
            .GetProperty("format")
            .GetString()
            ?? throw new InvalidOperationException(
                $"Schema format for '{definitionName}' is missing."
            );
    }

    private static int GetSchemaMaxLength(string schemaFileName, string definitionName)
    {
        using var schema = LoadOciSchema(schemaFileName);
        return schema
            .RootElement.GetProperty("definitions")
            .GetProperty(definitionName)
            .GetProperty("maxLength")
            .GetInt32();
    }

    private static string GetSchemaReference(
        string schemaFileName,
        string definitionName,
        string propertyName
    )
    {
        using var schema = LoadOciSchema(schemaFileName);
        return schema
            .RootElement.GetProperty("definitions")
            .GetProperty(definitionName)
            .GetProperty("properties")
            .GetProperty(propertyName)
            .GetProperty("$ref")
            .GetString()
            ?? throw new InvalidOperationException(
                $"Schema reference for '{definitionName}.{propertyName}' is missing."
            );
    }

    private static async Task AssertValidOciRegistryUrlPatternsAsync(
        string schemaFileName,
        string urlDefinition,
        bool isProjectSchema
    )
    {
        foreach (
            var validOrigin in new[]
            {
                "https://registry.example.test",
                "https://registry.example.test:5443",
                "https://registry.example.test:65535",
                "HTTPS://registry.example.test",
                "https://[2001:db8::1]:5443",
            }
        )
        {
            await Assert
                .That(MatchesSchemaPattern(schemaFileName, urlDefinition, validOrigin))
                .IsTrue();
            await Assert
                .That(MatchesSchemaPattern(schemaFileName, "ociRegistryOrigin", validOrigin))
                .IsTrue();
        }

        if (!isProjectSchema)
        {
            return;
        }

        await Assert
            .That(
                MatchesSchemaPattern(
                    schemaFileName,
                    "ociRegistryUrl",
                    "https://registry.example.test/engineering/packs"
                )
            )
            .IsTrue();
        await Assert
            .That(
                MatchesSchemaPattern(
                    schemaFileName,
                    "ociRegistryOrigin",
                    "https://registry.example.test/engineering/packs"
                )
            )
            .IsFalse();
        await Assert
            .That(
                MatchesSchemaPattern(
                    schemaFileName,
                    "ociRegistryUrl",
                    "https://registry.example.test/"
                )
            )
            .IsTrue();
        await Assert
            .That(
                MatchesSchemaPattern(
                    schemaFileName,
                    "ociRegistryUrl",
                    $"https://registry.example.test/{new string('a', 256)}"
                )
            )
            .IsFalse();
    }

    private static async Task AssertInvalidOciRegistryUrlPatternsAsync(
        string schemaFileName,
        string urlDefinition
    )
    {
        foreach (
            var invalidUrl in new[]
            {
                "http://registry.example.test",
                "https://user:password@registry.example.test",
                "https://registry.example.test?catalog=true",
                "https://registry.example.test/#fragment",
                "https://registry.example.test:0",
                "https://registry.example.test:65536",
                "https://registry.example.test/Packs/backend",
                "https://registry.example.test/packs/../backend",
            }
        )
        {
            await Assert
                .That(MatchesSchemaPattern(schemaFileName, urlDefinition, invalidUrl))
                .IsFalse();
            await Assert
                .That(MatchesSchemaPattern(schemaFileName, "ociRegistryOrigin", invalidUrl))
                .IsFalse();
        }
    }

    private static JsonDocument LoadOciSchema(string schemaFileName) =>
        JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", schemaFileName))
        );

    private static bool MatchesSchemaPattern(
        string schemaFileName,
        string definitionName,
        string value
    )
    {
        using var schema = LoadOciSchema(schemaFileName);
        var pattern = schema
            .RootElement.GetProperty("definitions")
            .GetProperty(definitionName)
            .GetProperty("pattern")
            .GetString()
            ?? throw new InvalidOperationException(
                $"Schema pattern for '{definitionName}' is missing."
            );

        return Regex.IsMatch(
            value,
            pattern,
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );
    }

    private static string GetTestGitSourceUrl(string host) => $"https://{host}/packs.git";

    private static PackManifest CreateValidPackManifest() =>
        new()
        {
            Id = "example",
            Version = "1.0.0",
            Author = "Lunaris Digital Solutions",
            License = "MIT",
            ManagedFiles =
            [
                new PackManifest.PackManagedFile { Source = "source.txt", Target = "target.txt" },
            ],
        };
}
