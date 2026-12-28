using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Lunapack.Cli.Application;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Preferences;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Packs;
using Lunapack.Cli.Packs.Authoring;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;
using Lunapack.Cli.Sources;
using NuGet.Versioning;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Lunapack.Cli.Catalog;

internal sealed class LocalPackDiscovery(IFileSystem fileSystem, CliConsole console)
{
    private static readonly IDeserializer _deserializer = new StaticDeserializerBuilder(
        new LunapackYamlContext()
    )
        .IgnoreUnmatchedProperties()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new PackParameterYamlTypeConverter())
        .WithTypeConverter(new ScalarValueDictionaryYamlTypeConverter())
        .Build();

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly CliConsole _console = console;

    public async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowseAsync(
        string sourcePath,
        int sourceOrder,
        string sourceName,
        ConfiguredSourceIdentity sourceIdentity,
        ResourceLimits? resourceLimits = null
    )
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var manifests = EnumerateManifestPaths(sourcePath, effectiveResourceLimits.FilesPerGraph);
        if (manifests.Value is not { } manifestPaths)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                manifests.Error ?? "Unable to enumerate pack source.",
                manifests.ErrorKind
            );
        }

        var packs = new List<CatalogPack>(manifestPaths.Count);
        var manifestBudget = new CatalogManifestBudget(effectiveResourceLimits);
        foreach (var manifestPath in manifestPaths)
        {
            var discovered = await TryDiscoverPackAsync(
                sourcePath,
                sourceOrder,
                sourceName,
                sourceIdentity,
                manifestPath,
                effectiveResourceLimits
            );
            if (discovered.ErrorKind == ManifestOperationErrorKind.ResourceLimitExceeded)
            {
                return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                    discovered.Error ?? "Local pack manifest exceeds its configured byte limit.",
                    discovered.ErrorKind
                );
            }

            if (!discovered.IsSuccess)
            {
                WarnIgnoredManifest(
                    sourcePath,
                    manifestPath,
                    "Manifest or pack files could not be read."
                );
                continue;
            }

            if (discovered.Value is { } pack)
            {
                var observed = manifestBudget.Observe(pack);
                if (!observed.IsSuccess)
                {
                    return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                        observed.Error!,
                        observed.ErrorKind
                    );
                }

                packs.Add(pack);
            }
        }

        return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(packs);
    }

    public async Task<
        ManifestOperationResult<IReadOnlyList<LocalPackValidationResult>>
    > ValidateAsync(string sourcePath, ResourceLimits? resourceLimits = null)
    {
        var effectiveResourceLimits = resourceLimits ?? ResourceLimits.Default;
        var manifestPaths = EnumerateManifestPaths(
            sourcePath,
            effectiveResourceLimits.FilesPerGraph
        );
        if (manifestPaths.Value is not { } paths)
        {
            return ManifestOperationResult<IReadOnlyList<LocalPackValidationResult>>.Failure(
                manifestPaths.Error ?? "Unable to enumerate pack source."
            );
        }

        var results = new List<LocalPackValidationResult>(paths.Count);
        var manifestBudget = new CatalogManifestBudget(effectiveResourceLimits);
        foreach (var manifestPath in paths)
        {
            var validation = await ValidateManifestAsync(manifestPath, effectiveResourceLimits);
            if (validation.Value is not { } result)
            {
                return ManifestOperationResult<IReadOnlyList<LocalPackValidationResult>>.Failure(
                    validation.Error ?? "Unable to validate local pack manifest.",
                    validation.ErrorKind
                );
            }

            var observed = manifestBudget.Observe(result.ManifestByteCount);
            if (!observed.IsSuccess)
            {
                return ManifestOperationResult<IReadOnlyList<LocalPackValidationResult>>.Failure(
                    observed.Error!,
                    observed.ErrorKind
                );
            }

            results.Add(result);
        }

        return ManifestOperationResult<IReadOnlyList<LocalPackValidationResult>>.Success(results);
    }

    public async Task<ManifestOperationResult<IReadOnlyList<CatalogPack>>> BrowsePinnedAsync(
        string projectDirectory,
        ProjectConfiguration.LocalSource source,
        int sourceOrder,
        ProjectLockFile.ResolvedPack lockedPack,
        ResourceLimits resourceLimits
    )
    {
        if (lockedPack.LocalManifestSha256 is not { } digest)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                "The local release lock has no manifest evidence."
            );
        }

        var sourcePath = _fileSystem.Path.GetFullPath(source.Path, projectDirectory);
        var normalized = ProjectPath.NormalizeProjectRelativePath(
            _fileSystem,
            sourcePath,
            lockedPack.PackPath
        );
        if (normalized.Value is not { } packPath)
        {
            return ManifestOperationResult<IReadOnlyList<CatalogPack>>.Failure(
                "The locked local pack path is unsafe."
            );
        }

        var manifestPath = _fileSystem.Path.GetFullPath(
            _fileSystem.Path.Combine(packPath, PackManifestStore.FileName),
            sourcePath
        );
        var discovered = await TryDiscoverPackAsync(
            sourcePath,
            sourceOrder,
            source.Name,
            ConfiguredSourceIdentity.Create(source),
            manifestPath,
            resourceLimits,
            digest
        );
        return discovered.IsSuccess
            ? ManifestOperationResult<IReadOnlyList<CatalogPack>>.Success(
                discovered.Value is { } pack ? [pack] : []
            )
            : ManifestOperationResult<IReadOnlyList<CatalogPack>>.FailureFrom(
                discovered,
                "Unable to verify the locked local manifest.",
                discovered.ErrorKind
            );
    }

    private async Task<ManifestOperationResult<CatalogPack?>> TryDiscoverPackAsync(
        string sourcePath,
        int sourceOrder,
        string sourceName,
        ConfiguredSourceIdentity sourceIdentity,
        string manifestPath,
        ResourceLimits resourceLimits,
        string? expectedSha256 = null
    )
    {
        var validationResult = await ValidateManifestAsync(
            manifestPath,
            resourceLimits,
            expectedSha256
        );
        if (validationResult.Value is not { } validation)
        {
            return ManifestOperationResult<CatalogPack?>.Failure(
                validationResult.Error ?? "Unable to validate local pack manifest.",
                validationResult.ErrorKind
            );
        }

        if (
            !validation.IsValid
            || validation.Manifest is not { } pack
            || !NuGetVersion.TryParse(pack.Version, out var version)
        )
        {
            var reason = validation.DiscoveryReason ?? GetValidationReason(validation.Issues);
            WarnIgnoredManifest(sourcePath, manifestPath, reason);
            return ManifestOperationResult<CatalogPack?>.Success(null);
        }

        var packDirectory = _fileSystem.Path.GetDirectoryName(manifestPath);
        return ManifestOperationResult<CatalogPack?>.Success(
            packDirectory is null
                ? null
                : new CatalogPack(
                    sourcePath,
                    packDirectory,
                    sourceOrder,
                    pack,
                    version,
                    sourceName,
                    sourceIdentity,
                    ManifestByteCount: validation.ManifestByteCount
                )
                {
                    LocalManifestSha256 = validation.ManifestSha256,
                }
        );
    }

    private void WarnIgnoredManifest(string sourcePath, string manifestPath, string reason)
    {
        var relativePath = _fileSystem.Path.GetRelativePath(sourcePath, manifestPath);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(relativePath));
        var opaqueIdentifier = Convert.ToHexString(digest)[..12];
        var parts = relativePath.Split([
            _fileSystem.Path.DirectorySeparatorChar,
            _fileSystem.Path.AltDirectorySeparatorChar,
        ]);
        var directories = parts[..^1];
        var identifier =
            directories.Length is > 0 and <= 3 && directories.All(IsSafeDirectoryName)
                ? $"pack directory {string.Join("/", directories)}"
                : $"identifier {opaqueIdentifier}";
        _console.Warning(
            $"Ignoring invalid pack manifest ({identifier}): {reason} Run 'luna pack validate' in the pack directory."
        );
    }

    private static bool IsSafeDirectoryName(string name)
    {
        if (
            name.Length <= 16
            && name.Count(c => c == '.') == 2
            && name.Split('.')
                .All(part => part.Length is > 0 and <= 3 && part.All(char.IsAsciiDigit))
        )
        {
            return true;
        }

        if (name.Length is < 1 or > 32 || !char.IsAsciiLetterLower(name[0]))
        {
            return false;
        }

        if (name.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-'))
        {
            return false;
        }

        string[] sensitive =
        [
            "secret",
            "token",
            "password",
            "passwd",
            "credential",
            "apikey",
            "api-key",
            "private",
            "auth",
            "bearer",
            "key",
        ];
        return !sensitive.Any(word => name.Contains(word, StringComparison.Ordinal))
            && !name.Any(char.IsAsciiDigit);
    }

    private static string GetValidationReason(IReadOnlyList<string> issues)
    {
        var categories = new List<string>();
        if (
            issues.Any(issue =>
                issue
                    is "Pack id is required."
                        or "Pack version is required."
                        or "Pack author is required."
                        or "Pack license is required."
                        or "Managed file target is required."
                        or "Managed file is required."
            )
        )
        {
            categories.Add("Required fields are missing.");
        }

        if (
            issues.Contains(
                "Managed file strategy has an invalid type and method combination.",
                StringComparer.Ordinal
            )
        )
        {
            categories.Add("A managed file strategy is unsupported.");
        }

        if (
            issues.Any(issue =>
                issue.StartsWith("Pack '", StringComparison.Ordinal)
                && (
                    issue.EndsWith("' is unavailable.", StringComparison.Ordinal)
                    || issue.EndsWith("' contains no files.", StringComparison.Ordinal)
                    || issue.EndsWith("' matches no files.", StringComparison.Ordinal)
                )
            )
        )
        {
            categories.Add("Referenced pack files are missing.");
        }

        return categories.Count > 0
            ? string.Join(" ", categories)
            : "Manifest validation failed; check its fields and referenced files.";
    }

    private ManifestOperationResult<List<string>> EnumerateManifestPaths(
        string sourcePath,
        long manifestLimit
    )
    {
        try
        {
            var manifestPaths = new List<string>();
            foreach (
                var manifestPath in _fileSystem.Directory.EnumerateFiles(
                    sourcePath,
                    "pack.yml",
                    SearchOption.AllDirectories
                )
            )
            {
                var observedPaths = manifestPaths.Count + 1;
                if (observedPaths > manifestLimit)
                {
                    return ManifestOperationResult<List<string>>.Failure(
                        $"Pack source '{sourcePath}' manifest enumeration exceeds its {manifestLimit} record limit (at least {observedPaths} pack manifests observed).",
                        ManifestOperationErrorKind.ResourceLimitExceeded
                    );
                }

                manifestPaths.Add(manifestPath);
            }

            manifestPaths.Sort(StringComparer.Ordinal);
            return ManifestOperationResult<List<string>>.Success(manifestPaths);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ManifestOperationResult<List<string>>.Failure(
                $"Unable to enumerate pack source '{sourcePath}': {exception.Message}"
            );
        }
    }

    private async Task<ManifestOperationResult<LocalPackValidationResult>> ValidateManifestAsync(
        string manifestPath,
        ResourceLimits resourceLimits,
        string? expectedSha256 = null
    )
    {
        try
        {
            var read = await ReadManifestAsync(
                manifestPath,
                resourceLimits,
                pinned: expectedSha256 is not null
            );
            if (read.Value is not { } contents)
            {
                return ManifestOperationResult<LocalPackValidationResult>.Failure(
                    read.Error ?? "Unable to read pack.yml.",
                    read.ErrorKind
                );
            }

            if (
                expectedSha256 is not null
                && !string.Equals(
                    expectedSha256,
                    contents.Sha256,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return ManifestOperationResult<LocalPackValidationResult>.Failure(
                    "The local pack manifest differs from the locked manifest digest.",
                    ManifestOperationErrorKind.SourceIntegrityMismatch
                );
            }

            var manifest = _deserializer.Deserialize<PackManifest>(contents.Text);
            if (manifest is null)
            {
                return ManifestOperationResult<LocalPackValidationResult>.Success(
                    new LocalPackValidationResult(manifestPath, null, ["Pack manifest is empty."])
                    {
                        DiscoveryReason = "Manifest is empty.",
                    }
                );
            }

            manifest = PackManifestPathNormalizer.Normalize(manifest);
            if (expectedSha256 is not null)
            {
                // This was validated at install time. Do not enumerate unrelated pack files.
                return ManifestOperationResult<LocalPackValidationResult>.Success(
                    new LocalPackValidationResult(manifestPath, manifest, [], contents.ByteCount)
                    {
                        ManifestSha256 = contents.Sha256,
                    }
                );
            }

            return await ValidatePackFilesAsync(manifestPath, manifest, contents, resourceLimits);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or YamlDotNet.Core.YamlException
            )
        {
            return InvalidManifest(manifestPath, exception);
        }
    }

    private async Task<ManifestOperationResult<LocalPackValidationResult>> ValidatePackFilesAsync(
        string manifestPath,
        PackManifest manifest,
        BoundedFileReader.Contents contents,
        ResourceLimits resourceLimits
    )
    {
        var packDirectory = _fileSystem.Path.GetDirectoryName(manifestPath);
        if (packDirectory is null)
        {
            return ManifestOperationResult<LocalPackValidationResult>.Success(
                new LocalPackValidationResult(
                    manifestPath,
                    manifest,
                    ["Pack manifest directory is unavailable."]
                )
            );
        }

        var enumeratedFiles = PackSnapshotFileEnumerator.Enumerate(
            _fileSystem,
            packDirectory,
            manifest.Id,
            resourceLimits
        );
        if (enumeratedFiles.Value is not { } sourceFiles)
        {
            return ManifestOperationResult<LocalPackValidationResult>.Failure(
                enumeratedFiles.Error ?? "Unable to enumerate pack snapshot.",
                enumeratedFiles.ErrorKind
            );
        }

        return ManifestOperationResult<LocalPackValidationResult>.Success(
            new LocalPackValidationResult(
                manifestPath,
                manifest,
                PackManifestYamlValidator.Validate(contents.Text) is { } shapeError
                    ? [shapeError]
                    : await PackManifestValidator.ValidateAsync(manifest, sourceFiles),
                contents.ByteCount
            )
            {
                ManifestSha256 = contents.Sha256,
            }
        );
    }

    private async Task<ManifestOperationResult<BoundedFileReader.Contents>> ReadManifestAsync(
        string manifestPath,
        ResourceLimits limits,
        bool pinned
    )
    {
        if (!pinned)
        {
            return await BoundedFileReader.ReadTextAsync(
                _fileSystem,
                manifestPath,
                limits.PackManifestBytes,
                "pack.yml",
                includeSha256: true
            );
        }

        var root = _fileSystem.Path.GetPathRoot(manifestPath)
            ?? throw new IOException("Unable to identify the local manifest path root.");
        await using var stream = ProjectFileReader.OpenRead(
            _fileSystem,
            root,
            _fileSystem.Path.GetRelativePath(root, manifestPath),
            requireRegularFile: true
        );
        return await BoundedFileReader.ReadTextAsync(
            stream,
            limits.PackManifestBytes,
            "pack.yml",
            includeSha256: true
        );
    }

    private static ManifestOperationResult<LocalPackValidationResult> InvalidManifest(
        string manifestPath,
        Exception exception
    ) =>
        ManifestOperationResult<LocalPackValidationResult>.Success(
            new LocalPackValidationResult(manifestPath, null, [exception.Message])
            {
                DiscoveryReason =
                    exception is YamlDotNet.Core.YamlException
                        ? "YAML is malformed or contains an invalid field type."
                        : "Manifest could not be read.",
            }
        );
}
