using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.ManagedFiles.Strategies;

internal sealed class MergeJsonManagedFileStrategy : IManagedFileStrategy
{
    private static readonly JsonSerializerOptions _mergedJsonOptions = new(
        LunapackJsonSerializerOptions.Default
    )
    {
        WriteIndented = true,
    };

    public string Method => "json";

    public bool IsMerge => true;

    public bool StoresSectionEvidence => false;

    public ManagedFileRemovalKind? RemovalKind => null;

    public string Type => "merge";

    public ManifestOperationResult<PlannedPackUpdateAction> CreateUpdateAction(
        PlannedManagedFile managedFile,
        ProjectLockFile.ManagedFile? previousManagedFile,
        byte[] targetContents,
        Func<string, string> createBackupPath
    )
    {
        try
        {
            var target = JsonNode.Parse(ManagedFileText.Decode(targetContents));
            var source = JsonNode.Parse(ManagedFileText.Decode(managedFile.Contents));
            JsonNode? merged = (target, source) switch
            {
                (JsonObject targetObject, JsonObject sourceObject) => MergeObjects(
                    targetObject,
                    sourceObject
                ),
                (JsonArray targetArray, JsonArray sourceArray) => MergeArrays(
                    targetArray,
                    sourceArray
                ),
                _ => null,
            };
            if (merged is null)
            {
                return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                    "JSON merge requires source and target JSON objects or arrays of the same kind."
                );
            }

            return ManifestOperationResult<PlannedPackUpdateAction>.Success(
                new MergeJsonManagedFileUpdateAction(
                    managedFile,
                    previousManagedFile,
                    ManagedFileText.Encoding.GetBytes(merged.ToJsonString(_mergedJsonOptions))
                )
            );
        }
        catch (Exception exception) when (exception is DecoderFallbackException or JsonException)
        {
            return ManifestOperationResult<PlannedPackUpdateAction>.Failure(
                $"JSON merge requires valid UTF-8 JSON: {exception.Message}"
            );
        }
    }

    private static JsonObject MergeObjects(JsonObject target, JsonObject source)
    {
        foreach (var (key, sourceValue) in source)
        {
            target.TryGetPropertyValue(key, out var targetValue);
            target[key] = MergeValues(targetValue, sourceValue);
        }

        return target;
    }

    private static JsonArray MergeArrays(JsonArray target, JsonArray source)
    {
        foreach (var sourceValue in source)
        {
            if (!target.Any(targetValue => JsonNode.DeepEquals(targetValue, sourceValue)))
            {
                target.Add(sourceValue?.DeepClone());
            }
        }

        return target;
    }

    private static JsonNode? MergeValues(JsonNode? targetValue, JsonNode? sourceValue) =>
        (targetValue, sourceValue) switch
        {
            (JsonObject targetObject, JsonObject sourceObject) => MergeObjects(
                targetObject,
                sourceObject
            ),
            (JsonArray targetArray, JsonArray sourceArray) => MergeArrays(targetArray, sourceArray),
            _ => sourceValue?.DeepClone(),
        };
}
