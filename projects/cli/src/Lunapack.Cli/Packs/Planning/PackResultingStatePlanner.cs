using System.IO.Abstractions;
using System.Security.Cryptography;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Catalog;
using Lunapack.Cli.Packs.ExternalSources;
using Lunapack.Cli.Packs.ManagedFiles;
using Lunapack.Cli.Packs.Manifest;
using Lunapack.Cli.Project;

namespace Lunapack.Cli.Packs.Planning;

internal sealed class PackResultingStatePlanner(IFileSystem fileSystem)
{
    public ManifestOperationResult<ProjectState> Plan(
        string projectDirectory,
        ProjectState state,
        ProjectConfiguration nextConfiguration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        PackUpdatePlan updatePlan,
        bool preserveExistingLock
    )
    {
        var resultingContents = CreateResultingContents(projectDirectory, updatePlan);
        var updatedLockFile = CreateLockFile(
            nextConfiguration,
            graph,
            installationPlan,
            state.LockFile,
            resultingContents
        );
        var mergedLockFile = preserveExistingLock
            ? MergeLockFiles(state.LockFile, updatedLockFile)
            : ManifestOperationResult<ProjectLockFile>.Success(updatedLockFile);
        if (mergedLockFile.Value is not { } nextLockFile)
        {
            return ManifestOperationResult<ProjectState>.Failure(
                mergedLockFile.Error ?? "Unable to create the resulting lock file.",
                mergedLockFile.ErrorKind
            );
        }

        foreach (var (targetPath, contents) in resultingContents)
        {
            UpdateManagedFileHash(fileSystem, nextLockFile, targetPath, contents);
        }

        return ManifestOperationResult<ProjectState>.Success(
            state with
            {
                Configuration = nextConfiguration,
                LockFile = nextLockFile,
            }
        );
    }

    private Dictionary<string, byte[]> CreateResultingContents(
        string projectDirectory,
        PackUpdatePlan updatePlan
    )
    {
        var resultingContents = new Dictionary<string, byte[]>(
            ProjectPath.ProjectRelativePathComparer(fileSystem)
        );
        foreach (var action in updatePlan.Actions)
        {
            if (action.ResultingContents is { } contents)
            {
                var normalized = ProjectPath.NormalizeProjectRelativePath(
                    fileSystem,
                    projectDirectory,
                    action.TargetPathRelativeToProject
                );
                if (normalized.Value is not { } targetPath)
                {
                    throw new InvalidOperationException(
                        normalized.Error
                            ?? $"Invalid planned managed target '{action.TargetPathRelativeToProject}'."
                    );
                }

                resultingContents[targetPath] = contents;
            }
        }

        return resultingContents;
    }

    private static ManifestOperationResult<ProjectLockFile> MergeLockFiles(
        ProjectLockFile previousLockFile,
        ProjectLockFile updatedLockFile
    )
    {
        var updatedIds = updatedLockFile
            .Packs.Select(pack => pack.Id)
            .ToHashSet(StringComparer.Ordinal);
        return ManifestOperationResult<ProjectLockFile>.Success(
            new ProjectLockFile
            {
                SchemaVersion = 1,
                Links = CloneLinks(updatedLockFile),
                Packs =
                [
                    .. previousLockFile.Packs.Where(pack => !updatedIds.Contains(pack.Id)),
                    .. updatedLockFile.Packs,
                ],
            }
        );
    }

    private ProjectLockFile CreateLockFile(
        ProjectConfiguration configuration,
        ResolvedPackGraph graph,
        PackInstallationPlan installationPlan,
        ProjectLockFile previousLockFile,
        IReadOnlyDictionary<string, byte[]>? resultingContents = null
    )
    {
        var resolvedPacks = new List<ProjectLockFile.ResolvedPack>(graph.Packs.Count);
        foreach (var pack in graph.Packs)
        {
            var gitSource = pack.GitSource;
            var ociSource = pack.OciSource;
            var managedFiles = CreateLockManagedFiles(
                pack,
                installationPlan,
                previousLockFile,
                resultingContents
            );
            var externalSources = CreateLockExternalSources(pack, installationPlan);
            resolvedPacks.Add(
                new ProjectLockFile.ResolvedPack
                {
                    Destination = configuration
                        .Packs.Find(request =>
                            string.Equals(request.Id, pack.Manifest.Id, StringComparison.Ordinal)
                        )
                        ?.Destination,
                    GitSource = gitSource,
                    LocalManifestSha256 = pack.LocalManifestSha256,
                    OciSource = ociSource,
                    Id = pack.Manifest.Id,
                    Version = pack.Manifest.Version,
                    SourceName = pack.SourceName,
                    SourceIdentity = pack.SourceIdentity,
                    SourcePath =
                        gitSource is null && ociSource is null ? pack.SourceIdentity.Path : null,
                    ExternalSources = externalSources,
                    PackPath =
                        gitSource is not null
                            ? pack.RepositoryPath
                                ?? throw new InvalidOperationException(
                                    "Git-sourced packs require a repository-relative pack path."
                                )
                        : ociSource is not null ? "."
                        : ProjectPath.Normalize(
                            fileSystem.Path.GetRelativePath(pack.SourcePath, pack.PackDirectory)
                        ),
                    Packs =
                    [
                        .. pack
                            .Manifest.Packs.Where(reference =>
                                graph.ActiveReferences is null
                                || graph.ActiveReferences.Contains(reference)
                            )
                            .Select(reference => new ProjectLockFile.PackReference
                            {
                                Id = reference.Id,
                                Version = reference.Version,
                            }),
                    ],
                    ManagedFiles = managedFiles,
                }
            );
        }

        return new ProjectLockFile
        {
            SchemaVersion = 1,
            Links = CloneLinks(previousLockFile),
            Packs = resolvedPacks,
        };
    }

    private static Dictionary<string, ProjectLockFile.ExternalSourceLock> CreateLockExternalSources(
        DiscoveredPack pack,
        PackInstallationPlan installationPlan
    ) =>
        installationPlan
            .ManagedFiles.Where(managedFile => IsSamePack(managedFile.Pack, pack))
            .Select(managedFile => managedFile.ExternalSource)
            .OfType<PlannedExternalSource>()
            .GroupBy(source => source.Alias, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var source = group.First();
                    return new ProjectLockFile.ExternalSourceLock
                    {
                        Fingerprint = source.Fingerprint,
                        Ref = source.Ref,
                        ResolvedCommit = source.ResolvedCommit,
                        SourceName = source.SourceName,
                    };
                },
                StringComparer.Ordinal
            );

    private static Dictionary<string, ProjectLockFile.ResolvedLink> CloneLinks(
        ProjectLockFile lockFile
    ) => new(lockFile.Links, StringComparer.Ordinal);

    private List<ProjectLockFile.ManagedFile> CreateLockManagedFiles(
        DiscoveredPack pack,
        PackInstallationPlan installationPlan,
        ProjectLockFile previousLockFile,
        IReadOnlyDictionary<string, byte[]>? resultingContents
    ) =>
        [
            .. installationPlan
                .ManagedFiles.Where(managedFile => IsSamePack(managedFile.Pack, pack))
                .Select(managedFile =>
                    CreateLockManagedFile(
                        pack,
                        managedFile,
                        installationPlan,
                        previousLockFile,
                        resultingContents
                    )
                ),
        ];

    private ProjectLockFile.ManagedFile CreateLockManagedFile(
        DiscoveredPack pack,
        PlannedManagedFile managedFile,
        PackInstallationPlan installationPlan,
        ProjectLockFile previousLockFile,
        IReadOnlyDictionary<string, byte[]>? resultingContents
    )
    {
        var previousManagedFile = previousLockFile
            .Packs.Find(lockPack => IsSamePackId(lockPack, pack))
            ?.ManagedFiles.Find(file =>
                string.Equals(
                    file.DeclaredTargetPath ?? file.TargetPath,
                    managedFile.DeclaredTargetPath,
                    StringComparison.Ordinal
                )
            );
        var commandRemapping = installationPlan.Remappings.Any(remapping =>
            remapping.Origin == ManagedFileRemappingOrigin.Command
            && string.Equals(
                remapping.PackId,
                managedFile.Pack.Manifest.Id,
                StringComparison.Ordinal
            )
            && string.Equals(
                ProjectPath.Normalize(remapping.DeclaredTarget),
                ProjectPath.Normalize(managedFile.DeclaredTargetPath),
                StringComparison.Ordinal
            )
        );
        var effectiveTargetPath =
            !commandRemapping && previousManagedFile is not null
                ? previousManagedFile.TargetPath
                : managedFile.TargetPathRelativeToProject;

        return new ProjectLockFile.ManagedFile
        {
            Content = IsSectionMerge(managedFile.Strategy)
                ? Convert.ToBase64String(managedFile.Contents)
                : null,
            DeclaredTargetPath = managedFile.DeclaredTargetPath,
            LocalCopySourcePath = GetLocalCopySourcePath(pack, managedFile),
            TargetPath = effectiveTargetPath,
            Sha256 = ComputeSha256(
                resultingContents?.GetValueOrDefault(effectiveTargetPath) ?? managedFile.Contents
            ),
            SourceAlias = managedFile.ExternalSource?.Alias,
            SourceFingerprint = managedFile.ExternalSource?.Fingerprint,
            SourceName = managedFile.ExternalSource?.SourceName,
            SourcePath = managedFile.ExternalSource?.SourcePath,
            Strategy = new ProjectLockFile.ManagedFileStrategy
            {
                Method = managedFile.Strategy.Method,
                Type = managedFile.Strategy.Type,
            },
        };
    }

    private string? GetLocalCopySourcePath(DiscoveredPack pack, PlannedManagedFile file)
    {
        if (
            pack.LocalManifestSha256 is null
            || file.IsTemplate
            || file.ExternalSource is not null
            || file.Strategy.Type is not "copy"
        )
        {
            return null;
        }

        var path = fileSystem.Path.GetRelativePath(pack.PackDirectory, file.SourcePath);
        return fileSystem.Path.DirectorySeparatorChar == '/' && path.Contains('\\')
            ? null
            : ProjectPath.NormalizeProjectRelativePath(fileSystem, pack.PackDirectory, path).Value;
    }

    private static bool IsSectionMerge(PackManifest.PackManagedFileStrategy strategy) =>
        ManagedFileStrategies.Default.TryGet(strategy.Type, strategy.Method, out var registered)
        && registered.StoresSectionEvidence;

    public static void UpdateManagedFileHash(
        IFileSystem fileSystem,
        ProjectLockFile lockFile,
        string targetPath,
        byte[] contents
    )
    {
        var normalizedTargetPath = ProjectPath.Normalize(targetPath);
        var pathComparer = ProjectPath.ProjectRelativePathComparer(fileSystem);
        foreach (var managedFile in lockFile.Packs.SelectMany(pack => pack.ManagedFiles))
        {
            var isMatchingTarget = pathComparer.Equals(
                ProjectPath.Normalize(managedFile.TargetPath),
                normalizedTargetPath
            );
            if (isMatchingTarget)
            {
                managedFile.Sha256 = ComputeSha256(contents);
            }
        }
    }

    private static string ComputeSha256(byte[] contents) =>
        Convert.ToHexString(SHA256.HashData(contents));

    private static bool IsSamePackId(ProjectLockFile.ResolvedPack lockPack, DiscoveredPack pack) =>
        string.Equals(lockPack.Id, pack.Manifest.Id, StringComparison.Ordinal);

    private static bool IsSamePack(DiscoveredPack first, DiscoveredPack second) =>
        string.Equals(first.Manifest.Id, second.Manifest.Id, StringComparison.Ordinal)
        && string.Equals(first.Manifest.Version, second.Manifest.Version, StringComparison.Ordinal);
}
