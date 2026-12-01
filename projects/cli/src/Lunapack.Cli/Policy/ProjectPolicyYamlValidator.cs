using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Lunapack.Cli.Policy;

internal static class ProjectPolicyYamlValidator
{
    private const string NullTag = "tag:yaml.org,2002:null";

    public static string? Validate(string contents)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(contents));
            if (
                stream.Documents.Count != 1
                || stream.Documents[0].RootNode is not YamlMappingNode root
                || !TryGetNode(root, "policy", out var policyNode)
            )
            {
                return null;
            }

            if (policyNode is not YamlMappingNode policy)
            {
                return "Project 'policy' must be a mapping when present.";
            }

            var invalidValue = ValidateScalarValues(policy, "version", "enforcement");
            if (invalidValue is not null)
            {
                return invalidValue;
            }

            var sourceError = ValidateOptionalMapping(policy, "sources", ValidatePolicySources);
            if (sourceError is not null)
            {
                return sourceError;
            }

            var gitError = ValidateOptionalMapping(
                policy,
                "git",
                git => ValidateScalarValues(git, "requireCommitPin")
            );
            if (gitError is not null)
            {
                return gitError;
            }

            var scriptError = ValidateOptionalMapping(
                policy,
                "scripts",
                scripts => ValidateOptionalSequence(scripts, "allowedModes", ValidateScalarSequence)
            );
            if (scriptError is not null)
            {
                return scriptError;
            }

            return ValidateOptionalSequence(policy, "waivers", ValidateWaivers);
        }
        catch (YamlException)
        {
            return null;
        }
    }

    private static string? ValidatePolicySources(YamlMappingNode sources)
    {
        foreach (var collection in new[] { "allow", "deny" })
        {
            var error = ValidateOptionalSequence(
                sources,
                collection,
                selectors => ValidateSelectors(collection, selectors)
            );
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    private static string? ValidateSelectors(string collection, YamlSequenceNode selectors)
    {
        foreach (var selector in selectors.Children)
        {
            if (selector is not YamlMappingNode mapping)
            {
                return $"Project policy source {collection} selectors must be mappings.";
            }

            var invalidValue = ValidateScalarValues(mapping, "type", "url", "path");
            if (invalidValue is not null)
            {
                return invalidValue;
            }
        }

        return null;
    }

    private static string? ValidateWaivers(YamlSequenceNode waivers)
    {
        foreach (var waiver in waivers.Children)
        {
            if (waiver is not YamlMappingNode mapping)
            {
                return "Project policy waiver entries must be mappings.";
            }

            var invalidValue = ValidateScalarValues(
                mapping,
                "rule",
                "subject",
                "reason",
                "expiresOn"
            );
            if (invalidValue is not null)
            {
                return invalidValue;
            }
        }

        return null;
    }

    private static string? ValidateScalarSequence(YamlSequenceNode sequence)
    {
        return sequence.Children.All(node => node is YamlScalarNode scalar && !IsNullScalar(scalar))
            ? null
            : "Project policy 'allowedModes' values must be non-null scalars.";
    }

    private static string? ValidateOptionalMapping(
        YamlMappingNode parent,
        string key,
        Func<YamlMappingNode, string?> validate
    )
    {
        if (!TryGetNode(parent, key, out var node))
        {
            return null;
        }

        return node is YamlMappingNode mapping
            ? validate(mapping)
            : $"Project policy '{key}' must be a mapping when present.";
    }

    private static string? ValidateOptionalSequence(
        YamlMappingNode parent,
        string key,
        Func<YamlSequenceNode, string?> validate
    )
    {
        if (!TryGetNode(parent, key, out var node))
        {
            return null;
        }

        return node is YamlSequenceNode sequence
            ? validate(sequence)
            : $"Project policy '{key}' must be a sequence when present.";
    }

    private static string? ValidateOptionalScalar(YamlMappingNode mapping, string key)
    {
        if (!TryGetNode(mapping, key, out var node))
        {
            return null;
        }

        return node is YamlSequenceNode or YamlMappingNode || IsNullScalar(node)
            ? $"Project policy '{key}' must be a non-null scalar when present."
            : null;
    }

    private static string? ValidateScalarValues(YamlMappingNode mapping, params string[] keys)
    {
        foreach (var key in keys)
        {
            var error = ValidateOptionalScalar(mapping, key);
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    private static bool IsNullScalar(YamlNode node) =>
        node is YamlScalarNode scalar
        && (
            scalar.Value is null
            || string.Equals(scalar.Tag.ToString(), NullTag, StringComparison.Ordinal)
            || scalar.Value is "" or "~" or "null" or "Null" or "NULL"
        );

    private static bool TryGetNode(
        YamlMappingNode map,
        string key,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out YamlNode? value
    )
    {
        value = map
            .Children.Where(pair =>
                pair.Key is YamlScalarNode scalar
                && string.Equals(scalar.Value, key, StringComparison.Ordinal)
            )
            .Select(pair => pair.Value)
            .FirstOrDefault();
        return value is not null;
    }
}
