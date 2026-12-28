using System.Text.Json.Serialization;
using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Cache.PackContent;
using Lunapack.Cli.Links;
using Lunapack.Cli.Packs.Lifecycle;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources.Git;
using Lunapack.Cli.Sources.Oci;

namespace Lunapack.Cli.Application.Serialization;

[JsonSourceGenerationOptions(
    Converters = [typeof(ScalarValueJsonConverter)],
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase
)]
[JsonSerializable(typeof(ProjectManifest))]
[JsonSerializable(typeof(PackManifest))]
[JsonSerializable(typeof(List<object>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(GitSourceCacheEntry))]
[JsonSerializable(typeof(LifecycleHookHistoryEntry))]
[JsonSerializable(typeof(GitLinkCacheMetadata))]
[JsonSerializable(typeof(PackContentCacheMetadata))]
[JsonSerializable(typeof(PackContentIntegrityManifest))]
[JsonSerializable(typeof(OciPackArtifact.OciPackConfig))]
[JsonSerializable(typeof(OciPackArtifact.OciPackImageManifest))]
[JsonSerializable(typeof(OciPackRedirectArtifact.OciPackRedirectConfig))]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonAuditResult>),
    TypeInfoPropertyName = "CliJsonAuditEnvelope"
)]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonStrictAuditResult>),
    TypeInfoPropertyName = "CliJsonStrictAuditEnvelope"
)]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonOutdatedResult>),
    TypeInfoPropertyName = "CliJsonOutdatedEnvelope"
)]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonValidationResult>),
    TypeInfoPropertyName = "CliJsonValidationEnvelope"
)]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonDiscoverResult>),
    TypeInfoPropertyName = "CliJsonDiscoverEnvelope"
)]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonSearchResult>),
    TypeInfoPropertyName = "CliJsonSearchEnvelope"
)]
[JsonSerializable(
    typeof(CliJsonEnvelope<CliJsonPackPlanResult>),
    TypeInfoPropertyName = "CliJsonPackPlanEnvelope"
)]
internal partial class LunapackJsonContext : JsonSerializerContext { }
