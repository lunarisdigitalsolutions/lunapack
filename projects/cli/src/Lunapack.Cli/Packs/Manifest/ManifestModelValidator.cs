using System.Collections;
using System.Text.RegularExpressions;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Policy;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using Lunapack.Cli.Sources.Oci;
using Lunapack.Cli.Trust;

namespace Lunapack.Cli.Packs.Manifest;

internal static partial class ManifestModelValidator
{
    private static readonly string[] _lifecycleHookNames =
    [
        "preInstall",
        "postInstall",
        "preUpdate",
        "postUpdate",
        "preUninstall",
        "postUninstall",
    ];

    private const int MaximumTagCount = 15;

    public static IReadOnlyList<string> Validate(PackManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var issues = new List<string>();
        ValidateRequiredValue(manifest.Id, "id", issues);
        ValidatePackId(manifest.Id, "Pack", issues);
        ValidateRequiredValue(manifest.Version, "version", issues);
        ValidateRequiredMetadata(manifest.Author, "author", issues);
        ValidateRequiredMetadata(manifest.License, "license", issues);
        ValidateOptionalValue(manifest.Name, "name", issues);
        ValidateOptionalValue(manifest.Author, "author", issues);
        ValidateOptionalValue(manifest.License, "license", issues);
        ValidateHomepage(manifest.Homepage, issues);
        if (manifest.LegacyScripts is not null)
        {
            issues.Add("Pack scripts are no longer supported; use hooks instead.");
        }

        if (!IsSemanticVersion(manifest.Version))
        {
            issues.Add($"Version '{manifest.Version}' is not a valid semantic version.");
        }

        ValidateTags(manifest.Tags, issues);
        ValidateParameters(manifest.Parameters, issues);
        var conditionDeclarations = CreateConditionDeclarations(manifest.Parameters);
        ValidatePackSources(manifest.Sources, issues);
        ValidateManagedFiles(
            manifest.ManagedFiles,
            manifest.Sources,
            conditionDeclarations,
            issues
        );
        ValidatePackReferences(manifest.Packs, conditionDeclarations, issues);
        ValidateHooks(manifest.Hooks, conditionDeclarations, issues);

        return issues;
    }

    private static void ValidateOptionalValue(
        string? value,
        string propertyName,
        List<string> issues
    )
    {
        if (value is not null && value.Length == 0)
        {
            issues.Add($"Pack {propertyName} cannot be empty.");
        }
    }

    private static void ValidateHomepage(string? homepage, List<string> issues)
    {
        var hasInvalidHomepage =
            homepage is not null
            && (
                !Uri.TryCreate(homepage, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
            );
        if (hasInvalidHomepage)
        {
            issues.Add("Pack homepage must be an absolute HTTP or HTTPS URI.");
        }
    }

    private static void ValidateRequiredValue(
        string? value,
        string propertyName,
        List<string> issues
    )
    {
        if (string.IsNullOrEmpty(value))
        {
            issues.Add($"Pack {propertyName} is required.");
        }
    }

    private static void ValidateRequiredMetadata(
        string? value,
        string propertyName,
        List<string> issues
    )
    {
        if (value is null)
        {
            issues.Add($"Pack {propertyName} is required.");
        }
    }

    private static void ValidatePackId(string? id, string subject, List<string> issues)
    {
        if (!string.IsNullOrEmpty(id) && !PackIdRegex().IsMatch(id))
        {
            issues.Add($"{subject} ID '{id}' must use hyphen-separated alphanumeric segments.");
        }
    }

    private static void ValidateTags(List<string> tags, List<string> issues)
    {
        if (tags.Count > MaximumTagCount)
        {
            issues.Add($"Pack cannot define more than {MaximumTagCount} tags.");
        }

        var hasInvalidTags =
            tags.Any(string.IsNullOrEmpty)
            || tags.Distinct(StringComparer.Ordinal).Count() != tags.Count;
        if (hasInvalidTags)
        {
            issues.Add("Pack tags must be non-empty and unique.");
        }
    }

    private static void ValidateParameters(
        IReadOnlyDictionary<string, PackManifest.PackParameter> parameters,
        List<string> issues
    )
    {
        foreach (var (name, parameter) in parameters)
        {
            if (!ParameterNameRegex().IsMatch(name))
            {
                issues.Add($"Parameter '{name}' has an invalid name.");
            }

            if (parameter is null)
            {
                issues.Add($"Parameter '{name}' is required.");
                continue;
            }

            if (parameter.Type is not ("string" or "bool" or "enum"))
            {
                issues.Add($"Parameter '{name}' has an invalid type.");
            }

            var hasMultipleForNonEnum =
                parameter.Multiple is not null
                && !string.Equals(parameter.Type, "enum", StringComparison.Ordinal);
            if (hasMultipleForNonEnum)
            {
                issues.Add($"Parameter '{name}' can only set multiple for enum values.");
            }

            ValidateParameterDefault(name, parameter, issues);

            var hasEmptyMetadata =
                string.Equals(parameter.Description, string.Empty, StringComparison.Ordinal)
                || string.Equals(parameter.DisplayName, string.Empty, StringComparison.Ordinal);
            if (hasEmptyMetadata)
            {
                issues.Add($"Parameter '{name}' metadata cannot be empty.");
            }

            if (string.Equals(parameter.Type, "enum", StringComparison.Ordinal))
            {
                var hasInvalidEnumValues =
                    parameter.Values is not { Count: > 0 }
                    || parameter.Values.Any(string.IsNullOrEmpty)
                    || parameter.Values.Distinct(StringComparer.Ordinal).Count()
                        != parameter.Values.Count;
                if (hasInvalidEnumValues)
                {
                    issues.Add($"Enum parameter '{name}' must define unique values.");
                }
            }
            else if (parameter.Values is not null)
            {
                issues.Add($"Parameter '{name}' cannot define values.");
            }
        }

        ValidateRequiredWhen(parameters, issues);
    }

    private static void ValidateRequiredWhen(
        IReadOnlyDictionary<string, PackManifest.PackParameter> parameters,
        List<string> issues
    )
    {
        var declarations = parameters
            .Where(parameter => parameter.Value is not null)
            .ToDictionary(
                parameter => parameter.Key,
                parameter => CreateConditionDefinition(parameter.Value),
                StringComparer.Ordinal
            );
        var earlierParameters = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, parameter) in parameters)
        {
            if (parameter is null)
            {
                continue;
            }

            if (parameter.Required is not null && parameter.RequiredWhen is not null)
            {
                issues.Add($"Parameter '{name}' cannot declare both required and requiredWhen.");
            }

            if (parameter.RequiredWhen is not null)
            {
                ValidateRequiredWhen(
                    name,
                    parameter.RequiredWhen,
                    declarations,
                    earlierParameters,
                    issues
                );
            }

            earlierParameters.Add(name);
        }
    }

    private static void ValidateRequiredWhen(
        string name,
        string requiredWhen,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        HashSet<string> earlierParameters,
        List<string> issues
    )
    {
        if (requiredWhen.Length == 0)
        {
            issues.Add($"Parameter '{name}' requiredWhen cannot be empty.");
            return;
        }

        var parsed = ManagedFileConditionParser.Parse(requiredWhen, declarations);
        if (parsed.Value is not { } condition)
        {
            issues.Add($"Parameter '{name}' requiredWhen is invalid: {parsed.Error}");
            return;
        }

        foreach (var referencedParameter in condition.ReferencedParameters)
        {
            if (!earlierParameters.Contains(referencedParameter))
            {
                issues.Add(
                    $"Parameter '{name}' requiredWhen references parameter '{referencedParameter}', which must be defined earlier."
                );
            }
        }
    }

    private static PackParameterDefinition CreateConditionDefinition(
        PackManifest.PackParameter parameter
    ) =>
        new(
            parameter.Type switch
            {
                "bool" => PackParameterType.Bool,
                "enum" => PackParameterType.Enum,
                _ => PackParameterType.String,
            },
            parameter.Required is true,
            parameter.Values ?? [],
            Default: parameter.Default,
            Multiple: parameter.Multiple is true,
            RequiredWhen: parameter.RequiredWhen
        );

    private static Dictionary<string, PackParameterDefinition> CreateConditionDeclarations(
        IReadOnlyDictionary<string, PackManifest.PackParameter> parameters
    ) =>
        parameters
            .Where(parameter => parameter.Value is not null)
            .ToDictionary(
                parameter => parameter.Key,
                parameter => CreateConditionDefinition(parameter.Value),
                StringComparer.Ordinal
            );

    private static void ValidateParameterDefault(
        string name,
        PackManifest.PackParameter parameter,
        List<string> issues
    )
    {
        var isMultiSelect =
            string.Equals(parameter.Type, "enum", StringComparison.Ordinal)
            && parameter.Multiple is true;
        var hasIncompatibleDefault =
            parameter.Default is not null
            && (
                string.Equals(parameter.Type, "bool", StringComparison.Ordinal)
                    && parameter.Default is not bool
                || string.Equals(parameter.Type, "string", StringComparison.Ordinal)
                    && parameter.Default is not string
                || string.Equals(parameter.Type, "enum", StringComparison.Ordinal)
                    && !isMultiSelect
                    && parameter.Default is not string
                || isMultiSelect && !TryGetUniqueStringValues(parameter.Default, out _)
            );
        if (hasIncompatibleDefault)
        {
            issues.Add($"Parameter '{name}' has a default value incompatible with its type.");
        }

        var hasInvalidEnumDefault =
            string.Equals(parameter.Type, "enum", StringComparison.Ordinal)
            && parameter.Default is string defaultValue
            && parameter.Values is { } values
            && !values.Contains(defaultValue, StringComparer.Ordinal);
        if (hasInvalidEnumDefault)
        {
            issues.Add($"Enum parameter '{name}' default must be one of its values.");
        }

        var hasInvalidMultiSelectDefaults =
            isMultiSelect
            && parameter.Default is not null
            && TryGetUniqueStringValues(parameter.Default, out var defaultValues)
            && parameter.Values is { } allowedValues
            && defaultValues.Any(value => !allowedValues.Contains(value, StringComparer.Ordinal));
        if (hasInvalidMultiSelectDefaults)
        {
            issues.Add($"Enum parameter '{name}' defaults must be among its values.");
        }
    }

    private static void ValidatePackSources(
        IReadOnlyDictionary<string, PackManifest.PackSource> sources,
        List<string> issues
    )
    {
        foreach (var (alias, source) in sources)
        {
            if (!IsSourceAlias(alias))
            {
                issues.Add(
                    $"Pack source alias '{alias}' must use alphanumeric segments separated by '.', '_', or '-'."
                );
            }

            if (source is null)
            {
                issues.Add($"Pack source '{alias}' is required.");
                continue;
            }

            ValidatePackSource(alias, source, issues);
        }
    }

    private static void ValidatePackSource(
        string alias,
        PackManifest.PackSource source,
        List<string> issues
    )
    {
        if (!string.Equals(source.Type, "git", StringComparison.Ordinal))
        {
            issues.Add($"Pack source '{alias}' must declare type 'git'.");
        }

        if (!GitRefSafety.IsSafe(source.Ref))
        {
            issues.Add($"Pack source '{alias}' must pin a ref.");
        }

        var repository = SourceIdentityNormalizer.NormalizeRepository(source.Url);
        if (!repository.IsSuccess)
        {
            issues.Add($"Pack source '{alias}' URL is invalid: {repository.Error}");
        }

        if (ContainsCredentialPlaceholder(source.Url))
        {
            issues.Add($"Pack source '{alias}' URL must not embed credentials.");
        }

        if (source.Path is not null && !IsSafeProjectRelativePath(source.Path))
        {
            issues.Add($"Pack source '{alias}' path must stay inside the repository.");
        }

        if (source.Description is "")
        {
            issues.Add($"Pack source '{alias}' description cannot be empty.");
        }
    }

    private static bool ContainsCredentialPlaceholder(string? url) =>
        url is not null
        && (
            url.Contains("${", StringComparison.Ordinal)
            || url.Contains("$(", StringComparison.Ordinal)
        );

    private static void ValidateManagedFiles(
        IReadOnlyList<PackManifest.PackManagedFile> managedFiles,
        IReadOnlyDictionary<string, PackManifest.PackSource> sources,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        List<string> issues
    )
    {
        foreach (var managedFile in managedFiles)
        {
            if (managedFile is null)
            {
                issues.Add("Managed file is required.");
                continue;
            }

            var targetIsValid =
                !string.IsNullOrEmpty(managedFile.Target)
                && IsSafeProjectRelativePath(managedFile.Target);
            if (string.IsNullOrEmpty(managedFile.Target))
            {
                issues.Add("Managed file target is required.");
            }
            else if (!targetIsValid)
            {
                issues.Add("Managed file target must stay inside the project.");
            }

            if (managedFile.Condition is "")
            {
                issues.Add("Managed file condition cannot be empty.");
            }
            else if (managedFile.Condition is { } condition)
            {
                ValidateCondition(condition, declarations, "Managed file condition", false, issues);
            }

            if (!targetIsValid)
            {
                continue;
            }

            ValidateSelector(managedFile, sources, issues);
            ValidateManagedFileStrategy(managedFile.Strategy, issues);
        }
    }

    private static void ValidateSelector(
        PackManifest.PackManagedFile managedFile,
        IReadOnlyDictionary<string, PackManifest.PackSource> sources,
        List<string> issues
    )
    {
        var hasEmptySelector =
            managedFile.Source is ""
            || managedFile.Glob is ""
            || managedFile.Directory is ""
            || managedFile.Path is "";
        if (hasEmptySelector)
        {
            issues.Add("Managed file selector cannot be empty.");
            return;
        }

        var createdSelector = PackManagedFileSelector.Create(managedFile);
        if (createdSelector.Value is not { } selector)
        {
            issues.Add(createdSelector.Error ?? "Managed file selector is invalid.");
            return;
        }

        ValidateSelectorSourceAlias(managedFile, selector, sources, issues);
        ValidateSelectorPaths(selector, issues);
    }

    private static void ValidateSelectorSourceAlias(
        PackManifest.PackManagedFile managedFile,
        PackManagedFileSelector selector,
        IReadOnlyDictionary<string, PackManifest.PackSource> sources,
        List<string> issues
    )
    {
        if (selector.SourceAlias is { } alias)
        {
            if (!sources.ContainsKey(alias))
            {
                issues.Add($"Managed file references undeclared pack source '{alias}'.");
            }

            return;
        }

        if (
            managedFile.Source is { } legacySource
            && managedFile.Path is null
            && sources.ContainsKey(legacySource)
        )
        {
            issues.Add(
                $"Managed file referencing pack source '{legacySource}' must declare 'path'."
            );
        }
    }

    private static void ValidateSelectorPaths(PackManagedFileSelector selector, List<string> issues)
    {
        var hasUnsafeSelectorPath =
            selector.Kind != PackManagedFileSelectorKind.Glob
            && !IsSafeProjectRelativePath(selector.Value);
        if (hasUnsafeSelectorPath)
        {
            issues.Add("Managed file selector must stay inside its source.");
        }

        foreach (var exclusion in selector.Exclusions)
        {
            if (string.IsNullOrEmpty(exclusion) || !IsSafeProjectRelativePath(exclusion))
            {
                issues.Add("Managed file exclusions must be non-empty source-relative patterns.");
            }
        }

        var hasDuplicateExclusions =
            selector.Exclusions.Distinct(StringComparer.Ordinal).Count()
            != selector.Exclusions.Count;
        if (hasDuplicateExclusions)
        {
            issues.Add("Managed file exclusions must be unique.");
        }
    }

    private static void ValidateManagedFileStrategy(
        PackManifest.PackManagedFileStrategy? strategy,
        List<string> issues
    )
    {
        if (
            strategy is null
            || (strategy.Type, strategy.Method)
                is not (

                    ("copy", "overwrite")
                    or
                    ("copy", "fail-if-exists")
                    or
                    ("copy", "skip-if-exists")
                    or
                    ("copy", "backup-and-overwrite")
                    or
                    ("merge", "lines")
                    or
                    ("merge", "section")
                    or
                    ("merge", "json")
                )
        )
        {
            issues.Add("Managed file strategy has an invalid type and method combination.");
        }
    }

    private static void ValidatePackReferences(
        IReadOnlyList<PackManifest.PackReference> packReferences,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        List<string> issues
    )
    {
        foreach (var packReference in packReferences)
        {
            if (packReference is null)
            {
                issues.Add("Pack reference is required.");
                continue;
            }

            if (string.IsNullOrEmpty(packReference.Id) || !IsSemanticVersion(packReference.Version))
            {
                issues.Add("Pack reference must define an ID and semantic version.");
            }
            else
            {
                ValidatePackId(packReference.Id, "Pack reference", issues);
            }

            if (packReference.Condition is "")
            {
                issues.Add("Pack reference condition cannot be empty.");
            }
            else if (packReference.Condition is { } condition)
            {
                ValidateCondition(
                    condition,
                    declarations,
                    $"Pack reference '{packReference.Id}' condition",
                    false,
                    issues
                );
            }

            foreach (var (name, value) in packReference.Parameters)
            {
                ValidatePackReferenceParameter(name, value, declarations, issues);
            }

            var hasInvalidDisabledHooks =
                packReference.DisabledHooks.Distinct(StringComparer.Ordinal).Count()
                    != packReference.DisabledHooks.Count
                || packReference.DisabledHooks.Any(hook =>
                    !_lifecycleHookNames.Contains(hook, StringComparer.Ordinal)
                );
            if (hasInvalidDisabledHooks)
            {
                issues.Add(
                    $"Pack reference '{packReference.Id}' disabled hooks must be unique lifecycle types."
                );
            }

            ValidateRemapping(
                packReference.Remap?.Directories,
                packReference.Remap?.Files,
                $"Pack reference '{packReference.Id}'",
                issues
            );
        }
    }

    private static void ValidatePackReferenceParameter(
        string name,
        object value,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        List<string> issues
    )
    {
        var hasInvalidParameter =
            !ParameterNameRegex().IsMatch(name)
            || value is not string and not bool && !TryGetUniqueStringValues(value, out _);
        if (hasInvalidParameter)
        {
            issues.Add(
                $"Pack reference parameter '{name}' must be a named string, Boolean, or unique string array."
            );
            return;
        }

        if (
            value is not string stringValue
            || !ManagedFileConditionParser.IsBindingExpression(stringValue)
        )
        {
            return;
        }

        var expression = ManagedFileConditionParser.ParseBinding(stringValue, declarations);
        if (!expression.IsSuccess)
        {
            issues.Add(
                $"Pack reference parameter '{name}' has an invalid expression: {expression.Error}"
            );
        }
    }

    private static void ValidateHooks(
        PackManifest.PackHooks? hooks,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        List<string> issues
    )
    {
        if (hooks is null)
        {
            return;
        }

        ValidateHooks("postInstall", hooks.PostInstall, declarations, issues);
        ValidateHooks("postUninstall", hooks.PostUninstall, declarations, issues);
        ValidateHooks("postUpdate", hooks.PostUpdate, declarations, issues);
        ValidateHooks("preInstall", hooks.PreInstall, declarations, issues);
        ValidateHooks("preUninstall", hooks.PreUninstall, declarations, issues);
        ValidateHooks("preUpdate", hooks.PreUpdate, declarations, issues);
    }

    private static void ValidateHooks(
        string eventName,
        List<PackManifest.PackHook>? hooks,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        List<string> issues
    )
    {
        if (hooks is null)
        {
            return;
        }

        if (hooks.Count == 0)
        {
            issues.Add($"Lifecycle hook event '{eventName}' must not be empty.");
        }

        foreach (var hook in hooks)
        {
            if (hook is null)
            {
                issues.Add($"Lifecycle hook event '{eventName}' contains an invalid declaration.");
                continue;
            }

            if (hook.Condition is "")
            {
                issues.Add($"Lifecycle hook in '{eventName}' condition cannot be empty.");
            }
            else if (hook.Condition is { } condition)
            {
                ValidateCondition(
                    condition,
                    declarations,
                    $"Lifecycle hook in '{eventName}' condition",
                    true,
                    issues
                );
            }

            switch (hook.Type)
            {
                case "script":
                    ValidateScriptHook(eventName, hook, issues);
                    break;
                case "instruction":
                    ValidateInstructionHook(eventName, hook, issues);
                    break;
                default:
                    issues.Add($"Lifecycle hook event '{eventName}' has an invalid type.");
                    break;
            }
        }
    }

    private static void ValidateCondition(
        string condition,
        IReadOnlyDictionary<string, PackParameterDefinition> declarations,
        string subject,
        bool allowLifecycleFunctions,
        List<string> issues
    )
    {
        var usesRuntimeFunction =
            condition.Contains("scriptsSkipped", StringComparison.Ordinal)
            || condition.Contains("previousScriptState", StringComparison.Ordinal);
        if (!usesRuntimeFunction)
        {
            return;
        }

        var parsed = allowLifecycleFunctions
            ? ManagedFileConditionParser.ParseLifecycle(condition, declarations)
            : ManagedFileConditionParser.Parse(condition, declarations);
        if (!parsed.IsSuccess)
        {
            issues.Add($"{subject} is invalid: {parsed.Error}");
        }
    }

    private static void ValidateScriptHook(
        string eventName,
        PackManifest.PackHook hook,
        List<string> issues
    )
    {
        var hasCommand = hook.Command is not null;
        var hasFile = hook.File is not null;
        var hasRunner = hook.Runner is not null;
        if (hasCommand == hasFile || hasFile != hasRunner)
        {
            issues.Add(
                $"Script hook in '{eventName}' must define either command or file and runner."
            );
        }

        if (hook.Command is "" || hook.File is "" || hook.Runner is "")
        {
            issues.Add($"Script hook in '{eventName}' execution values cannot be empty.");
        }

        if (hook.Description is "")
        {
            issues.Add($"Script hook in '{eventName}' description cannot be empty.");
        }

        if (hook.File is not null && !IsSafeProjectRelativePath(hook.File))
        {
            issues.Add($"Script hook in '{eventName}' file must be a safe relative path.");
        }

        if (hook.Templating is not null)
        {
            issues.Add($"Script hook in '{eventName}' cannot define templating.");
        }
    }

    private static void ValidateInstructionHook(
        string eventName,
        PackManifest.PackHook hook,
        List<string> issues
    )
    {
        var hasInvalidMarkdownFile =
            string.IsNullOrEmpty(hook.File)
            || !IsSafeProjectRelativePath(hook.File)
            || !hook.File.EndsWith(".md", StringComparison.Ordinal);
        if (hasInvalidMarkdownFile)
        {
            issues.Add(
                $"Instruction hook in '{eventName}' file must be a safe relative Markdown path."
            );
        }

        var hasUnsupportedProperties =
            hook.Command is not null
            || hook.Runner is not null
            || hook.Arguments.Count > 0
            || hook.Description is not null;
        if (hasUnsupportedProperties)
        {
            issues.Add($"Instruction hook in '{eventName}' has unsupported properties.");
        }
    }

    public static bool IsSemanticVersion(string? value) =>
        value is not null && SemanticVersionRegex().IsMatch(value);

    public static bool IsPackId(string? value) =>
        !string.IsNullOrEmpty(value) && PackIdRegex().IsMatch(value);

    public static IReadOnlyList<string> Validate(ProjectConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var issues = new List<string>();
        if (configuration.SchemaVersion != 1)
        {
            issues.Add("Project configuration schema version must be 1.");
        }

        var sources = configuration.Sources ?? [];
        var sourceNames = ValidateProjectSources(configuration.Sources, sources, issues);
        ValidateRemapping(configuration.Remap, issues);
        ValidateRequestedPacks(configuration.Packs, issues);
        ValidateLinks(configuration.Links, sourceNames, issues);
        ValidateProjectTrust(configuration.Trust, sourceNames, issues);
        ValidateProjectPolicy(configuration.Policy, issues);
        ValidateVariables(configuration.Variables, issues);
        issues.AddRange(
            ResourceLimits.ValidateOverrides(
                configuration.Preferences?.ResourceLimits,
                projectScope: true
            )
        );

        return issues;
    }

    private static HashSet<string> ValidateProjectSources(
        List<ProjectConfiguration.Source>? configuredSources,
        List<ProjectConfiguration.Source> sources,
        List<string> issues
    )
    {
        if (configuredSources is null)
        {
            issues.Add("Project sources must be a list.");
        }

        var sourceNames = sources
            .OfType<ProjectConfiguration.Source>()
            .Select(source => source.Name)
            .ToHashSet(StringComparer.Ordinal);
        var hasInvalidSourceNames =
            sourceNames.Count != sources.Count || sourceNames.Any(string.IsNullOrEmpty);
        if (hasInvalidSourceNames)
        {
            issues.Add("Project sources must have non-empty unique names.");
        }

        foreach (var source in sources)
        {
            if (source is null)
            {
                issues.Add("Project source entries must define a source.");
                continue;
            }

            switch (source)
            {
                case ProjectConfiguration.LocalSource localSource:
                    var isInvalidLocalSource =
                        !string.Equals(localSource.Type, "local", StringComparison.Ordinal)
                        || !IsRelativePath(localSource.Path);
                    if (isInvalidLocalSource)
                    {
                        issues.Add("Local sources must have type 'local' and a relative path.");
                    }

                    break;
                case ProjectConfiguration.GitSource gitSource:
                    ValidateGitSource(gitSource, issues);
                    break;
                case ProjectConfiguration.OciSource ociSource:
                    ValidateOciSource(ociSource, issues);
                    break;
                default:
                    issues.Add("Project configuration contains an unsupported source type.");
                    break;
            }
        }

        ValidateSourceFingerprintUniqueness(sources, issues);
        return sourceNames;
    }

    private static void ValidateProjectPolicy(ProjectPolicy? policy, List<string> issues)
    {
        if (policy is null)
        {
            return;
        }

        if (policy.Version != ProjectPolicy.CurrentVersion)
        {
            issues.Add("Project policy version must be 1.");
        }

        if (
            policy.Enforcement is not null
            && policy.Enforcement
                is not (
                    ProjectPolicy.EnforcementModes.Report
                    or ProjectPolicy.EnforcementModes.Block
                )
        )
        {
            issues.Add("Project policy enforcement must be 'report' or 'block'.");
        }

        ValidatePolicySelectors(policy.Sources?.Allow, "allow", issues);
        ValidatePolicySelectors(policy.Sources?.Deny, "deny", issues);
        ValidatePolicyScriptModes(policy.Scripts?.AllowedModes, issues);
        ValidatePolicyWaivers(policy.Waivers, issues);
    }

    private static void ValidatePolicySelectors(
        List<ProjectPolicy.SourceSelector>? selectors,
        string collection,
        List<string> issues
    )
    {
        if (selectors is null)
        {
            return;
        }

        if (selectors.Any(selector => selector is null))
        {
            issues.Add($"Project policy source {collection} selectors must define a selector.");
        }

        var duplicateSelectors = selectors
            .Where(selector => selector is not null)
            .GroupBy(selector => selector)
            .Any(group => group.Skip(1).Any());
        if (duplicateSelectors)
        {
            issues.Add($"Project policy source {collection} selectors must be unique.");
        }

        foreach (var selector in selectors.Where(selector => selector is not null))
        {
            ValidatePolicySelector(selector, collection, issues);
        }
    }

    private static void ValidatePolicySelector(
        ProjectPolicy.SourceSelector selector,
        string collection,
        List<string> issues
    )
    {
        switch (selector.Type)
        {
            case "local":
                if (
                    selector.Url is not null
                    || selector.Path is { } && !IsSafeProjectRelativePath(selector.Path)
                )
                {
                    issues.Add(
                        $"Project policy local {collection} selector must use an optional safe relative path."
                    );
                }

                break;
            case "git":
                var invalidRepository =
                    selector.Url is not null
                    && !SourceIdentityNormalizer.NormalizeRepository(selector.Url).IsSuccess;
                var invalidPath =
                    selector.Path is not null && !IsSafeProjectRelativePath(selector.Path);
                if (invalidRepository || invalidPath)
                {
                    issues.Add(
                        $"Project policy Git {collection} selector must use a valid optional repository and path."
                    );
                }

                break;
            case "oci":
                ValidatePolicyOciSelector(selector, collection, issues);
                break;
            default:
                issues.Add($"Project policy source {collection} selector has an unsupported type.");
                break;
        }
    }

    private static void ValidatePolicyOciSelector(
        ProjectPolicy.SourceSelector selector,
        string collection,
        List<string> issues
    )
    {
        var hasInvalidPath =
            selector.Path is not null
            && (
                string.IsNullOrWhiteSpace(selector.Path)
                || !selector
                    .Path.Split(
                        '/',
                        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                    )
                    .All(component =>
                        SourceIdentityNormalizer.ValidateOciRepositoryComponent(component).IsSuccess
                    )
            );
        var hasInvalidUrl =
            selector.Url is not null
            && !SourceIdentityNormalizer
                .NormalizeOciLocation(selector.Url, selector.Path)
                .IsSuccess;
        if (hasInvalidPath || hasInvalidUrl)
        {
            issues.Add(
                $"Project policy OCI {collection} selector must use a valid optional HTTPS registry and repository path."
            );
        }
    }

    private static void ValidatePolicyScriptModes(List<string>? allowedModes, List<string> issues)
    {
        if (allowedModes is null)
        {
            return;
        }

        var hasInvalidMode =
            allowedModes.Count == 0
            || allowedModes.Any(mode => !ScriptExecutionMode.Parse(mode).IsSuccess)
            || allowedModes.Distinct(StringComparer.Ordinal).Count() != allowedModes.Count;
        if (hasInvalidMode)
        {
            issues.Add("Project policy allowed script modes must be unique and non-empty.");
        }
    }

    private static void ValidatePolicyWaivers(
        List<ProjectPolicy.Waiver>? waivers,
        List<string> issues
    )
    {
        if (waivers is null)
        {
            return;
        }

        foreach (var waiver in waivers)
        {
            if (waiver is null)
            {
                issues.Add("Project policy waiver entries must define a waiver.");
                continue;
            }

            if (
                waiver.Rule is null
                || !ProjectPolicy.RuleCodes.All.Contains(waiver.Rule)
                || string.IsNullOrWhiteSpace(waiver.Subject)
                || string.IsNullOrWhiteSpace(waiver.Reason)
                || !ProjectPolicySubject.IsCanonical(waiver.Rule, waiver.Subject)
                || !DateOnly.TryParseExact(
                    waiver.ExpiresOn,
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None,
                    out _
                )
            )
            {
                issues.Add(
                    "Project policy waivers require a supported rule, subject, reason, and expiration date."
                );
            }
        }

        var duplicateScopes = waivers
            .Where(waiver =>
                waiver is not null && waiver.Rule is not null && waiver.Subject is not null
            )
            .GroupBy(waiver => $"{waiver.Rule}\0{waiver.Subject}", StringComparer.Ordinal)
            .Any(group => group.Skip(1).Any());
        if (duplicateScopes)
        {
            issues.Add("Project policy waiver rule and subject pairs must be unique.");
        }
    }

    private static void ValidateSourceFingerprintUniqueness(
        IReadOnlyList<ProjectConfiguration.Source> sources,
        List<string> issues
    )
    {
        var fingerprints = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (source is null)
            {
                continue;
            }

            var created = SourceIdentityNormalizer.Create(source);
            if (created.Value is not { } fingerprint)
            {
                continue;
            }

            if (fingerprints.TryGetValue(fingerprint.Value, out var existingName))
            {
                issues.Add(
                    $"Source '{source.Name}' duplicates source '{existingName}' after canonicalization."
                );
                continue;
            }

            fingerprints.Add(fingerprint.Value, source.Name);
        }
    }

    private static void ValidateLinks(
        Dictionary<string, ProjectConfiguration.Link>? links,
        HashSet<string> configuredSourceNames,
        List<string> issues
    )
    {
        if (links is null)
        {
            issues.Add("Project links must be a map.");
            return;
        }

        foreach (var (name, link) in links)
        {
            if (!IsPackId(name))
            {
                issues.Add($"Link name '{name}' must use pack-ID syntax.");
            }

            if (link is null)
            {
                issues.Add($"Link '{name}' is required.");
                continue;
            }

            if (string.IsNullOrEmpty(link.Source) || !configuredSourceNames.Contains(link.Source))
            {
                issues.Add($"Link '{name}' must reference a configured source name.");
            }

            var includes = link.Includes ?? [];
            var excludes = link.Excludes ?? [];
            if (link.Includes is null || link.Excludes is null)
            {
                issues.Add($"Link '{name}' include and exclude values must be lists.");
            }

            if (includes.Count == 0 || includes.Any(string.IsNullOrEmpty))
            {
                issues.Add($"Link '{name}' must declare at least one non-empty include pattern.");
            }

            var hasUnsafePatterns = includes
                .Concat(excludes)
                .Any(pattern => !IsSafeProjectRelativePath(pattern));
            if (hasUnsafePatterns)
            {
                issues.Add($"Link '{name}' patterns must be safe source-relative paths.");
            }

            var hasUnsafePaths =
                (link.Path is not null && !IsSafeProjectRelativePath(link.Path))
                || (link.Target is not null && !IsSafeProjectRelativePath(link.Target))
                || (link.StripPrefix is not null && !IsSafeProjectRelativePath(link.StripPrefix));
            if (hasUnsafePaths)
            {
                issues.Add($"Link '{name}' paths must be safe relative paths.");
            }

            if (link.Ref is not null && !GitRefSafety.IsSafe(link.Ref))
            {
                issues.Add($"Link '{name}' ref must not be empty.");
            }
        }
    }

    private static void ValidateProjectTrust(
        ProjectConfiguration.ProjectTrust? trust,
        HashSet<string> configuredSourceNames,
        List<string> issues
    )
    {
        if (trust is null)
        {
            issues.Add("Project trust must be an object.");
            return;
        }

        var sources = trust.Sources ?? [];
        var packs = trust.Packs ?? [];
        if (trust.Sources is null || trust.Packs is null)
        {
            issues.Add("Project trust sources and packs must be lists.");
        }

        var hasInvalidTrustedSources =
            sources.Any(source =>
                string.IsNullOrEmpty(source) || !configuredSourceNames.Contains(source)
            )
            || sources.Distinct(StringComparer.Ordinal).Count() != sources.Count;
        if (hasInvalidTrustedSources)
        {
            issues.Add("Trusted sources must be unique configured source names.");
        }

        var hasInvalidTrustedPacks =
            packs.Any(pack =>
                pack is null
                || string.IsNullOrEmpty(pack.Id)
                || pack.Id.Contains('@')
                || !configuredSourceNames.Contains(pack.Source)
            )
            || packs
                .OfType<ProjectConfiguration.TrustedPack>()
                .Select(pack => (pack.Source, pack.Id))
                .Distinct()
                .Count() != packs.OfType<ProjectConfiguration.TrustedPack>().Count();
        if (hasInvalidTrustedPacks)
        {
            issues.Add(
                "Trusted packs must be unique bare pack IDs bound to configured source names."
            );
        }

        if (trust.Scripts is not null)
        {
            ValidateLifecycleHookPolicy(trust.Scripts, "Project lifecycle script policy", issues);
        }
    }

    public static IReadOnlyList<string> Validate(ProjectLockFile lockFile)
    {
        ArgumentNullException.ThrowIfNull(lockFile);

        var issues = new List<string>();
        if (lockFile.SchemaVersion != 1)
        {
            issues.Add("Project lock file schema version must be 1.");
        }

        var packs = lockFile.Packs ?? [];
        var links = lockFile.Links ?? [];
        if (lockFile.Packs is null || lockFile.Links is null)
        {
            issues.Add("Project lock packs and links must be lists or maps.");
        }

        foreach (var resolvedPack in packs)
        {
            if (resolvedPack is null)
            {
                issues.Add("Resolved packs must define a pack.");
                continue;
            }

            ValidateResolvedPack(resolvedPack, issues);
        }

        foreach (var (name, resolvedLink) in links)
        {
            if (resolvedLink is null)
            {
                issues.Add($"Resolved link '{name}' is required.");
                continue;
            }

            ValidateResolvedLink(name, resolvedLink, issues);
        }

        return issues;
    }

    private static void ValidateResolvedLink(
        string name,
        ProjectLockFile.ResolvedLink resolvedLink,
        List<string> issues
    )
    {
        if (!IsPackId(name))
        {
            issues.Add($"Resolved link name '{name}' must use pack-ID syntax.");
        }

        if (string.IsNullOrEmpty(resolvedLink.SourceName) || resolvedLink.SourceIdentity is null)
        {
            issues.Add($"Resolved link '{name}' must define source name and identity.");
        }

        if (!IsSha256(resolvedLink.DefinitionSha256))
        {
            issues.Add($"Resolved link '{name}' must define a SHA-256 definition hash.");
        }

        ValidateResolvedLinkProvenance(name, resolvedLink, issues);

        var files = resolvedLink.Files ?? [];
        if (resolvedLink.Files is null)
        {
            issues.Add($"Resolved link '{name}' files must be a list.");
        }

        foreach (var file in files)
        {
            if (file is null)
            {
                issues.Add($"Resolved link '{name}' file entries must define a file.");
                continue;
            }

            var hasInvalidFile =
                !IsSafeProjectRelativePath(file.SourcePath)
                || !IsSafeProjectRelativePath(file.DeclaredTargetPath)
                || !IsSafeProjectRelativePath(file.TargetPath)
                || !IsSha256(file.Sha256);
            if (hasInvalidFile)
            {
                issues.Add(
                    $"Resolved link '{name}' files must define safe source, declared, and effective target paths and a SHA-256 hash."
                );
            }
        }

        var duplicateTarget = files
            .OfType<ProjectLockFile.LinkFile>()
            .GroupBy(file => file.TargetPath, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateTarget is not null)
        {
            issues.Add(
                $"Resolved link '{name}' contains duplicate managed-file target '{duplicateTarget.Key}'."
            );
        }
    }

    private static void ValidateResolvedLinkProvenance(
        string name,
        ProjectLockFile.ResolvedLink resolvedLink,
        List<string> issues
    )
    {
        if (resolvedLink.SourceIdentity is { Type: "git" } sourceIdentity)
        {
            if (resolvedLink.GitSource is not { } gitSource)
            {
                issues.Add($"Resolved link '{name}' must record Git provenance.");
                return;
            }

            ValidateGitSource(gitSource, issues);
            var identityRepository = SourceIdentityNormalizer.NormalizeRepository(
                sourceIdentity.Url ?? string.Empty
            );
            var provenanceRepository = SourceIdentityNormalizer.NormalizeRepository(
                gitSource.Url ?? string.Empty
            );
            var invalidIdentity =
                (sourceIdentity.Ref is not null && !GitRefSafety.IsSafe(sourceIdentity.Ref))
                || !identityRepository.IsSuccess
                || !provenanceRepository.IsSuccess
                || !string.Equals(
                    identityRepository.Value,
                    provenanceRepository.Value,
                    StringComparison.Ordinal
                )
                || !string.Equals(sourceIdentity.Path, gitSource.Path, StringComparison.Ordinal);
            if (invalidIdentity)
            {
                issues.Add(
                    $"Resolved link '{name}' Git source identity and provenance must match."
                );
            }

            return;
        }

        if (resolvedLink.SourceIdentity is { Type: "local" } localIdentity)
        {
            var invalidLocalIdentity =
                localIdentity.Url is not null
                || localIdentity.Ref is not null
                || !IsRelativePath(localIdentity.Path);
            if (invalidLocalIdentity)
            {
                issues.Add($"Resolved link '{name}' has an invalid local source identity.");
            }

            if (resolvedLink.GitSource is not null)
            {
                issues.Add($"Resolved local link '{name}' cannot define Git provenance.");
            }

            return;
        }

        if (resolvedLink.SourceIdentity is not null)
        {
            issues.Add($"Resolved link '{name}' source identity type is unsupported.");
        }
    }

    public static IReadOnlyList<string> Validate(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var issues = new List<string>();
        ValidateTrustEntries(
            settings.Global.Sources,
            settings.Global.Packs,
            "Global user trust",
            issues
        );
        issues.AddRange(
            ResourceLimits.ValidateOverrides(
                settings.Global.Preferences?.ResourceLimits,
                projectScope: false
            )
        );

        foreach (var (projectPath, projectTrust) in settings.Projects)
        {
            if (!IsCanonicalAbsolutePath(projectPath))
            {
                issues.Add($"Local project trust key '{projectPath}' is not a canonical path.");
            }

            ValidateTrustEntries(
                projectTrust.Sources,
                projectTrust.Packs,
                $"Local project trust '{projectPath}'",
                issues
            );
            ValidateTrustEntries(
                projectTrust.Acknowledgements.Sources,
                projectTrust.Acknowledgements.Packs,
                $"Project trust acknowledgement '{projectPath}'",
                issues
            );
            issues.AddRange(
                ResourceLimits.ValidateOverrides(
                    projectTrust.Preferences?.ResourceLimits,
                    projectScope: false
                )
            );
        }

        return issues;
    }

    public static IReadOnlyList<string> Validate(SourceIgnoreSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var issues = new List<string>();
        if (settings.Projects is null)
        {
            issues.Add("Source-ignore settings must contain project identities.");
            return issues;
        }

        foreach (var (projectPath, identities) in settings.Projects)
        {
            if (!IsCanonicalAbsolutePath(projectPath))
            {
                issues.Add($"Source-ignore project key '{projectPath}' is not a canonical path.");
            }

            var hasInvalidIdentities =
                identities is null
                || identities.Any(source => source is null || !IsValidSourceIdentity(source))
                || identities.Distinct().Count() != identities.Count;
            if (hasInvalidIdentities)
            {
                issues.Add(
                    $"Source-ignore identities for project '{projectPath}' must be unique configured-source identities."
                );
            }
        }

        return issues;
    }

    public static IReadOnlyList<string> Validate(LifecycleHookPolicySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var issues = new List<string>();
        if (settings.Global is null)
        {
            issues.Add("Global lifecycle script policy must be an object.");
        }
        else
        {
            ValidateLifecycleHookPolicy(
                settings.Global,
                "Global user lifecycle script policy",
                issues
            );
        }

        if (settings.Projects is null)
        {
            issues.Add("Lifecycle script policy must contain project identities.");
            return issues;
        }

        foreach (var (projectPath, policy) in settings.Projects)
        {
            if (!IsCanonicalAbsolutePath(projectPath))
            {
                issues.Add(
                    $"Local project lifecycle script policy key '{projectPath}' is not a canonical path."
                );
            }

            if (policy is null)
            {
                issues.Add(
                    $"Local project lifecycle script policy '{projectPath}' must be an object."
                );
                continue;
            }

            ValidateLifecycleHookPolicy(
                policy,
                $"Local project lifecycle script policy '{projectPath}'",
                issues
            );
        }

        return issues;
    }

    private static void ValidateLifecycleHookPolicy(
        LifecycleHookPolicy? policy,
        string context,
        List<string> issues
    )
    {
        if (policy is null)
        {
            return;
        }

        var variableNames = policy.AllowedEnvironmentVariables;
        var comparer = OperatingSystemStringComparer.EnvironmentVariableNames;
        var hasInvalidVariableNames =
            variableNames is null
            || variableNames.Any(name =>
                string.IsNullOrEmpty(name) || name.Contains('=') || name.Contains('\0')
            )
            || variableNames.Distinct(comparer).Count() != variableNames.Count;
        if (hasInvalidVariableNames)
        {
            issues.Add(
                $"{context} allowed environment variable names must be unique, non-empty, and contain neither '=' nor NUL."
            );
        }

        if (
            policy.TimeoutSeconds
            is < LifecycleHookPolicy.MinimumTimeoutSeconds
                or > LifecycleHookPolicy.MaximumTimeoutSeconds
        )
        {
            issues.Add($"{context} timeoutSeconds must be from 1 through 1,800.");
        }
    }

    private static void ValidateTrustEntries(
        List<ConfiguredSourceIdentity> sources,
        List<TrustedPackIdentity> packs,
        string context,
        List<string> issues
    )
    {
        var hasInvalidSources =
            sources.Any(source => !IsValidSourceIdentity(source))
            || sources.Distinct().Count() != sources.Count;
        if (hasInvalidSources)
        {
            issues.Add($"{context} sources must contain unique configured-source identities.");
        }

        var hasInvalidPacks =
            packs.Any(pack =>
                string.IsNullOrEmpty(pack.Id)
                || pack.Id.Contains('@')
                || !IsValidSourceIdentity(pack.Source)
            )
            || packs.Distinct().Count() != packs.Count;
        if (hasInvalidPacks)
        {
            issues.Add(
                $"{context} packs must contain unique bare IDs bound to configured-source identities."
            );
        }
    }

    private static bool IsValidSourceIdentity(ConfiguredSourceIdentity source) =>
        source.Type switch
        {
            "local" => IsCanonicalAbsolutePath(source.Path)
                && source.Url is null
                && source.Ref is null,
            "git" => !string.IsNullOrEmpty(source.Url)
                && (source.Ref is null || GitRefSafety.IsSafe(source.Ref))
                && (source.Path is null || IsSafeProjectRelativePath(source.Path)),
            "oci" => IsValidOciSourceIdentity(source),
            _ => false,
        };

    private static bool IsValidOciSourceIdentity(ConfiguredSourceIdentity source)
    {
        if (source.Url is null || source.Ref is not null)
        {
            return false;
        }

        var normalized = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        return normalized.Value is { } location
            && string.Equals(location.Url, source.Url, StringComparison.Ordinal)
            && string.Equals(location.Path, source.Path, StringComparison.Ordinal);
    }

    private static bool IsCanonicalAbsolutePath(string? value)
    {
        if (string.IsNullOrEmpty(value) || !Path.IsPathFullyQualified(value))
        {
            return false;
        }

        try
        {
            var canonicalPath = ProjectPath.Normalize(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(value))
            );
            var suppliedPath = ProjectPath.Normalize(Path.TrimEndingDirectorySeparator(value));
            return string.Equals(canonicalPath, suppliedPath, StringComparison.Ordinal);
        }
        catch (Exception exception)
            when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    public static IReadOnlyList<string> Validate(ProjectManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var issues = new List<string>();
        if (manifest.SchemaVersion != 1)
        {
            issues.Add("Project manifest schema version must be 1.");
        }

        foreach (var source in manifest.Sources)
        {
            var isInvalidLocalSource =
                !string.Equals(source.Type, "local", StringComparison.Ordinal)
                || !IsRelativePath(source.Path);
            if (isInvalidLocalSource)
            {
                issues.Add("Project manifest sources must be local relative paths.");
            }
        }

        foreach (var installedPack in manifest.Packs)
        {
            var hasInvalidInstalledPack =
                string.IsNullOrEmpty(installedPack.Id)
                || !IsSemanticVersion(installedPack.Version)
                || !IsRelativePath(installedPack.SourcePath);
            if (hasInvalidInstalledPack)
            {
                issues.Add(
                    "Installed packs must define an ID, semantic version, and relative source path."
                );
            }

            foreach (var managedFile in installedPack.ManagedFiles)
            {
                if (!IsRelativePath(managedFile.TargetPath) || !IsSha256(managedFile.Sha256))
                {
                    issues.Add(
                        "Installed managed files must define a relative target path and SHA-256 hash."
                    );
                }
            }
        }

        return issues;
    }

    private static void ValidateGitSource(
        ProjectConfiguration.GitSource source,
        List<string> issues
    )
    {
        var repository = SourceIdentityNormalizer.NormalizeRepository(source.Url);
        var isInvalidGitSource =
            !string.Equals(source.Type, "git", StringComparison.Ordinal)
            || string.IsNullOrEmpty(source.Url)
            || (source.Ref is not null && !GitRefSafety.IsSafe(source.Ref))
            || (source.Path is not null && !IsSafeProjectRelativePath(source.Path))
            || source.TimeoutSeconds is < 1 or > 300;
        if (isInvalidGitSource)
        {
            issues.Add("Git sources must define a URL and valid optional ref, path, and timeout.");
        }

        if (!repository.IsSuccess)
        {
            issues.Add($"Git source '{source.Name}' URL is invalid.");
        }
    }

    private static void ValidateOciSource(
        ProjectConfiguration.OciSource source,
        List<string> issues
    )
    {
        var location = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        var hasInvalidSource =
            !string.Equals(source.Type, "oci", StringComparison.Ordinal)
            || !location.IsSuccess
            || (
                source.Username is { } username
                && (string.IsNullOrWhiteSpace(username) || username.Any(char.IsControl))
            );
        if (hasInvalidSource)
        {
            issues.Add(
                $"OCI source '{source.Name}' must define an HTTPS registry URL and valid optional repository path and username."
            );
        }
    }

    private static void ValidateRequestedPacks(
        IReadOnlyList<ProjectConfiguration.RequestedPack>? requestedPacks,
        List<string> issues
    )
    {
        if (requestedPacks is null)
        {
            issues.Add("Project packs must be a list.");
            return;
        }

        foreach (var requestedPack in requestedPacks)
        {
            if (requestedPack is null)
            {
                issues.Add("Requested pack entries must define a pack.");
                continue;
            }

            if (string.IsNullOrEmpty(requestedPack.Id))
            {
                issues.Add("Requested packs must define an ID.");
            }

            if (requestedPack.Version is not null && !IsSemanticVersion(requestedPack.Version))
            {
                issues.Add($"Requested pack '{requestedPack.Id}' has an invalid version.");
            }

            var hasUnsafeDestination =
                requestedPack.Destination is not null
                && !IsSafeProjectRelativePath(requestedPack.Destination);
            if (hasUnsafeDestination)
            {
                issues.Add($"Requested pack '{requestedPack.Id}' has an unsafe destination.");
            }

            ValidateRemapping(requestedPack.Remap, issues);
        }
    }

    private static void ValidateRemapping(
        ProjectConfiguration.Remapping? remapping,
        List<string> issues
    )
    {
        if (remapping is not null && (remapping.Directories is null || remapping.Files is null))
        {
            issues.Add("Managed file remapping directories and files must be maps.");
        }

        ValidateRemapping(remapping?.Directories, remapping?.Files, "Managed file", issues);
    }

    private static void ValidateRemapping(
        IReadOnlyDictionary<string, string>? directories,
        IReadOnlyDictionary<string, string>? files,
        string subject,
        List<string> issues
    )
    {
        var hasUnsafeMapping =
            directories?.Any(mapping =>
                !IsSafeProjectRelativePath(mapping.Key) || !IsSafeProjectRelativePath(mapping.Value)
            ) == true
            || files?.Any(mapping =>
                !IsSafeProjectRelativePath(mapping.Key) || !IsSafeProjectRelativePath(mapping.Value)
            ) == true;
        if (hasUnsafeMapping)
        {
            issues.Add($"{subject} remappings must stay inside the project.");
        }
    }

    private static void ValidateVariables(
        IReadOnlyDictionary<string, object>? variables,
        List<string> issues
    )
    {
        if (variables is null)
        {
            issues.Add("Project variables must be a map.");
            return;
        }

        foreach (var (name, value) in variables)
        {
            var hasInvalidVariable =
                !ParameterNameRegex().IsMatch(name)
                || value is not string and not bool && !TryGetUniqueStringValues(value, out _);
            if (hasInvalidVariable)
            {
                issues.Add(
                    $"Variable '{name}' must be a named string, Boolean, or unique string array."
                );
            }
        }
    }

    private static bool TryGetUniqueStringValues(
        object value,
        out IReadOnlyList<string> stringValues
    )
    {
        if (value is string || value is not IEnumerable values)
        {
            stringValues = [];
            return false;
        }

        var materializedValues = new List<string>();
        var uniqueValues = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in values)
        {
            if (item is not string stringValue || !uniqueValues.Add(stringValue))
            {
                stringValues = [];
                return false;
            }

            materializedValues.Add(stringValue);
        }

        stringValues = materializedValues;
        return true;
    }

    private static void ValidateResolvedPack(
        ProjectLockFile.ResolvedPack resolvedPack,
        List<string> issues
    )
    {
        var hasInvalidResolvedPack =
            string.IsNullOrEmpty(resolvedPack.Id)
            || !IsSemanticVersion(resolvedPack.Version)
            || !IsRelativePath(resolvedPack.PackPath)
            || (
                resolvedPack.Destination is not null
                && !IsSafeProjectRelativePath(resolvedPack.Destination)
            );
        if (hasInvalidResolvedPack)
        {
            issues.Add(
                "Resolved packs must define an ID, semantic version, safe destination, and relative pack path."
            );
        }

        if (string.IsNullOrEmpty(resolvedPack.SourceName) || resolvedPack.SourceIdentity is null)
        {
            issues.Add("Resolved packs must define source name and identity.");
        }

        if (resolvedPack.GitSource is not null && resolvedPack.OciSource is not null)
        {
            issues.Add($"Resolved pack '{resolvedPack.Id}' has conflicting source provenance.");
        }
        else if (resolvedPack.GitSource is { } provenance)
        {
            ValidateGitResolvedPackSource(resolvedPack, provenance, issues);
        }
        else if (resolvedPack.OciSource is { } ociProvenance)
        {
            ValidateOciResolvedPackSource(resolvedPack, ociProvenance, issues);
        }
        else
        {
            ValidateLocalResolvedPackSource(resolvedPack, issues);
        }

        var packReferences = resolvedPack.Packs ?? [];
        if (resolvedPack.Packs is null)
        {
            issues.Add($"Resolved pack '{resolvedPack.Id}' references must be a list.");
        }

        foreach (var packReference in packReferences)
        {
            if (packReference is null)
            {
                issues.Add($"Resolved pack '{resolvedPack.Id}' references must define a pack.");
                continue;
            }

            if (string.IsNullOrEmpty(packReference.Id) || !IsSemanticVersion(packReference.Version))
            {
                issues.Add("Resolved pack references must define an ID and semantic version.");
            }
        }

        ValidateResolvedPackExternalSources(resolvedPack, issues);

        ValidateResolvedManagedFiles(resolvedPack, issues);
    }

    private static void ValidateResolvedManagedFiles(
        ProjectLockFile.ResolvedPack resolvedPack,
        List<string> issues
    )
    {
        var managedFiles = resolvedPack.ManagedFiles ?? [];
        if (resolvedPack.ManagedFiles is null)
        {
            issues.Add($"Resolved pack '{resolvedPack.Id}' managed files must be a list.");
        }

        foreach (var managedFile in managedFiles)
        {
            if (managedFile is null)
            {
                issues.Add(
                    $"Resolved pack '{resolvedPack.Id}' managed file entries must define a file."
                );
                continue;
            }

            var hasInvalidManagedFile =
                !IsSafeProjectRelativePath(managedFile.DeclaredTargetPath)
                || !IsSafeProjectRelativePath(managedFile.TargetPath)
                || !IsSha256(managedFile.Sha256)
                || (
                    managedFile.Strategy is not null
                    && (
                        string.IsNullOrEmpty(managedFile.Strategy.Type)
                        || string.IsNullOrEmpty(managedFile.Strategy.Method)
                    )
                );
            if (hasInvalidManagedFile)
            {
                issues.Add(
                    "Resolved managed files must define safe declared and effective target paths and a SHA-256 hash."
                );
            }

            ValidateResolvedManagedFileProvenance(resolvedPack, managedFile, issues);
        }

        var duplicateTarget = managedFiles
            .OfType<ProjectLockFile.ManagedFile>()
            .GroupBy(file => file.TargetPath, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateTarget is not null)
        {
            issues.Add(
                $"Resolved pack '{resolvedPack.Id}' contains duplicate managed-file target '{duplicateTarget.Key}'."
            );
        }
    }

    private static void ValidateResolvedPackExternalSources(
        ProjectLockFile.ResolvedPack resolvedPack,
        List<string> issues
    )
    {
        var externalSources = resolvedPack.ExternalSources ?? [];
        if (resolvedPack.ExternalSources is null)
        {
            issues.Add($"Resolved pack '{resolvedPack.Id}' external sources must be a map.");
        }

        foreach (var (alias, externalSource) in externalSources)
        {
            if (!IsSourceAlias(alias))
            {
                issues.Add(
                    $"Resolved pack '{resolvedPack.Id}' external source alias '{alias}' is invalid."
                );
            }

            if (externalSource is null)
            {
                issues.Add(
                    $"Resolved pack '{resolvedPack.Id}' external source '{alias}' is required."
                );
                continue;
            }

            var hasInvalidExternalSource =
                string.IsNullOrEmpty(externalSource.SourceName)
                || !GitRefSafety.IsSafe(externalSource.Ref)
                || !IsSourceFingerprint(externalSource.Fingerprint)
                || !IsGitCommit(externalSource.ResolvedCommit);
            if (hasInvalidExternalSource)
            {
                issues.Add(
                    $"Resolved pack '{resolvedPack.Id}' external source '{alias}' must record source name, fingerprint, ref, and resolved commit."
                );
            }
        }
    }

    private static void ValidateResolvedManagedFileProvenance(
        ProjectLockFile.ResolvedPack resolvedPack,
        ProjectLockFile.ManagedFile managedFile,
        List<string> issues
    )
    {
        var provided = new[]
        {
            managedFile.SourceAlias,
            managedFile.SourceName,
            managedFile.SourceFingerprint,
            managedFile.SourcePath,
        }.Count(static value => value is not null);
        if (provided == 0)
        {
            return;
        }

        if (provided != 4)
        {
            issues.Add(
                "Resolved managed files with external provenance must record source alias, source name, fingerprint, and source path."
            );
            return;
        }

        if (
            managedFile.SourceAlias is not { } sourceAlias
            || !IsSourceAlias(sourceAlias)
            || string.IsNullOrEmpty(managedFile.SourceName)
            || !IsSourceFingerprint(managedFile.SourceFingerprint)
            || !IsSafeProjectRelativePath(managedFile.SourcePath)
        )
        {
            issues.Add("Resolved managed file external provenance is invalid.");
            return;
        }

        if (
            resolvedPack.ExternalSources is null
            || !resolvedPack.ExternalSources.TryGetValue(sourceAlias, out var declared)
        )
        {
            issues.Add(
                $"Resolved managed file references external source '{managedFile.SourceAlias}' that pack '{resolvedPack.Id}' does not record."
            );
            return;
        }

        if (declared is null)
        {
            issues.Add(
                $"Resolved managed file external source '{managedFile.SourceAlias}' in pack '{resolvedPack.Id}' is required."
            );
            return;
        }

        var hasMismatchedExternalSource =
            !string.Equals(
                declared.Fingerprint,
                managedFile.SourceFingerprint,
                StringComparison.Ordinal
            )
            || !string.Equals(
                declared.SourceName,
                managedFile.SourceName,
                StringComparison.Ordinal
            );
        if (hasMismatchedExternalSource)
        {
            issues.Add(
                $"Resolved managed file provenance for '{managedFile.SourceAlias}' does not match the recorded external source."
            );
        }
    }

    private static bool IsSourceFingerprint(string? value) =>
        !string.IsNullOrEmpty(value)
        && (
            value.StartsWith("git:", StringComparison.Ordinal)
            || value.StartsWith("local:", StringComparison.Ordinal)
        );

    private static void ValidateLocalResolvedPackSource(
        ProjectLockFile.ResolvedPack resolvedPack,
        List<string> issues
    )
    {
        if (!IsRelativePath(resolvedPack.SourcePath))
        {
            issues.Add("Local resolved packs must define a relative source path.");
        }

        var hasInvalidSourceIdentity =
            resolvedPack.SourceIdentity is { } identity
            && (
                !string.Equals(identity.Type, "local", StringComparison.Ordinal)
                || !IsRelativePath(identity.Path)
                || identity.Url is not null
                || identity.Ref is not null
                || !string.Equals(identity.Path, resolvedPack.SourcePath, StringComparison.Ordinal)
            );
        if (hasInvalidSourceIdentity)
        {
            issues.Add("Local resolved pack source identity is invalid.");
        }
    }

    private static void ValidateGitResolvedPackSource(
        ProjectLockFile.ResolvedPack resolvedPack,
        GitSourceProvenance provenance,
        List<string> issues
    )
    {
        if (resolvedPack.SourcePath is not null)
        {
            issues.Add("Git resolved packs cannot define a local source path.");
        }

        ValidateGitSource(provenance, issues);
        if (resolvedPack.SourceIdentity is not { } identity)
        {
            return;
        }

        var identityRepository = SourceIdentityNormalizer.NormalizeRepository(identity.Url ?? "");
        var provenanceRepository = SourceIdentityNormalizer.NormalizeRepository(provenance.Url);
        var hasInvalidSourceIdentity =
            !string.Equals(identity.Type, "git", StringComparison.Ordinal)
            || !identityRepository.IsSuccess
            || (identity.Ref is not null && !GitRefSafety.IsSafe(identity.Ref))
            || (identity.Path is not null && !IsSafeProjectRelativePath(identity.Path));
        if (hasInvalidSourceIdentity)
        {
            issues.Add(
                $"Resolved pack '{resolvedPack.Id}' source '{resolvedPack.SourceName}' has an invalid Git source identity."
            );
        }

        if (
            identityRepository.Value is { } identityRepositoryName
            && provenanceRepository.Value is { } provenanceRepositoryName
            && !string.Equals(
                identityRepositoryName,
                provenanceRepositoryName,
                StringComparison.Ordinal
            )
        )
        {
            issues.Add(
                $"Resolved pack '{resolvedPack.Id}' from source '{resolvedPack.SourceName}' has a Git repository URL mismatch between source identity and provenance. Ensure both identify the same repository."
            );
        }

        if (!string.Equals(identity.Ref, provenance.Ref, StringComparison.Ordinal))
        {
            issues.Add(
                $"Resolved pack '{resolvedPack.Id}' source '{resolvedPack.SourceName}' Git source identity ref does not match Git provenance."
            );
        }

        if (!string.Equals(identity.Path, provenance.Path, StringComparison.Ordinal))
        {
            issues.Add(
                $"Resolved pack '{resolvedPack.Id}' source '{resolvedPack.SourceName}' Git source identity path does not match Git provenance."
            );
        }
    }

    private static void ValidateOciResolvedPackSource(
        ProjectLockFile.ResolvedPack resolvedPack,
        OciSourceProvenance provenance,
        List<string> issues
    )
    {
        if (
            resolvedPack.SourcePath is not null
            || !string.Equals(resolvedPack.PackPath, ".", StringComparison.Ordinal)
        )
        {
            issues.Add(
                $"OCI resolved pack '{resolvedPack.Id}' must identify its archive root without a local source path."
            );
        }

        if (resolvedPack.SourceIdentity is not { } identity)
        {
            issues.Add($"OCI resolved pack '{resolvedPack.Id}' is missing its source identity.");
            return;
        }

        var sourceName = resolvedPack.SourceName;
        if (string.IsNullOrWhiteSpace(sourceName))
        {
            issues.Add($"OCI resolved pack '{resolvedPack.Id}' is missing its source name.");
            return;
        }

        var source = new ProjectConfiguration.OciSource
        {
            Name = sourceName,
            Url = identity.Url ?? string.Empty,
            Path = identity.Path,
        };
        var location = SourceIdentityNormalizer.NormalizeOciLocation(source.Url, source.Path);
        var repository = OciRepositoryTagMapper.CreateRepository(source, resolvedPack.Id);
        var version = string.IsNullOrWhiteSpace(provenance.Tag)
            ? ManifestOperationResult<string>.Failure("OCI tag is required.")
            : OciRepositoryTagMapper.ReadVersion(provenance.Tag);
        var hasInvalidIdentity =
            !string.Equals(identity.Type, "oci", StringComparison.Ordinal)
            || identity.Ref is not null
            || !location.IsSuccess
            || !repository.IsSuccess
            || !version.IsSuccess
            || string.IsNullOrWhiteSpace(provenance.RegistryUrl)
            || string.IsNullOrWhiteSpace(provenance.Repository)
            || !string.Equals(identity.Url, location.Value.Url, StringComparison.Ordinal)
            || !string.Equals(identity.Path, location.Value.Path, StringComparison.Ordinal)
            || !IsOciDigest(provenance.ManifestDigest)
            || !IsOciDigest(provenance.ContentDigest)
            || provenance.ContentSize < 1
            || provenance.ContentSize
                > ResourceLimits
                    .GetDefinition(ResourceLimits.ResourceLimitKey.OciDownloadBytes)
                    .MaximumValue
            || !string.Equals(provenance.RegistryUrl, location.Value.Url, StringComparison.Ordinal)
            || !string.Equals(provenance.Repository, repository.Value, StringComparison.Ordinal)
            || !string.Equals(version.Value, resolvedPack.Version, StringComparison.Ordinal);
        if (hasInvalidIdentity)
        {
            issues.Add(
                $"Resolved pack '{resolvedPack.Id}' has invalid OCI identity or digest provenance."
            );
        }
    }

    private static bool IsOciDigest(string? value)
    {
        if (value is not { Length: 71 } || !value.StartsWith("sha256:", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var character in value.AsSpan(7))
        {
            if (character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateGitSource(GitSourceProvenance source, List<string> issues)
    {
        var isInvalidGitSource =
            !string.Equals(source.Type, "git", StringComparison.Ordinal)
            || string.IsNullOrEmpty(source.Url)
            || !SourceIdentityNormalizer.NormalizeRepository(source.Url).IsSuccess
            || (source.Ref is not null && !GitRefSafety.IsSafe(source.Ref))
            || (source.Path is not null && !IsSafeProjectRelativePath(source.Path))
            || !IsGitCommit(source.ResolvedCommit);
        if (isInvalidGitSource)
        {
            issues.Add(
                "Git provenance must define a URL, resolved commit, and valid optional ref and path."
            );
        }
    }

    private static bool IsRelativePath(string? value) =>
        !string.IsNullOrEmpty(value)
        && !IsAbsolutePath(value)
        && !ProjectPath.ContainsUnsafePathCharacters(value);

    private static bool IsSafeProjectRelativePath(string? value)
    {
        if (
            string.IsNullOrEmpty(value)
            || IsAbsolutePath(value)
            || ProjectPath.ContainsUnsafePathCharacters(value)
        )
        {
            return false;
        }

        return !value
            .Split(['/', '\\'], StringSplitOptions.None)
            .Contains("..", StringComparer.Ordinal);
    }

    private static bool IsAbsolutePath(string value) =>
        value.StartsWith('/')
        || value.StartsWith('\\')
        || (value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':');

    private static bool IsGitCommit(string? value) =>
        value is not null && GitCommitRegex().IsMatch(value);

    private static bool IsSha256(string? value) =>
        value is not null && Sha256Regex().IsMatch(value);

    public static bool IsSourceAlias(string? value) =>
        !string.IsNullOrEmpty(value) && SourceAliasRegex().IsMatch(value);

    [GeneratedRegex(
        "^[A-Za-z_][A-Za-z0-9_]*$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    )]
    private static partial Regex ParameterNameRegex();

    [GeneratedRegex(
        "^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    )]
    private static partial Regex PackIdRegex();

    [GeneratedRegex(
        "^[0-9]+\\.[0-9]+\\.[0-9]+(?:-[0-9A-Za-z.-]+)?(?:\\+[0-9A-Za-z.-]+)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    )]
    private static partial Regex SemanticVersionRegex();

    [GeneratedRegex(
        "^[A-Fa-f0-9]{40}(?:[A-Fa-f0-9]{24})?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    )]
    private static partial Regex GitCommitRegex();

    [GeneratedRegex(
        "^[A-Fa-f0-9]{64}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    )]
    private static partial Regex Sha256Regex();

    [GeneratedRegex(
        "^[A-Za-z0-9]+(?:[._-][A-Za-z0-9]+)*$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking
    )]
    private static partial Regex SourceAliasRegex();
}
