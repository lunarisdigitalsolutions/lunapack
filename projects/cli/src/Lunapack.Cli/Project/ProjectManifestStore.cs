using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Application.Paths;
using Lunapack.Cli.Application.Serialization;
using Lunapack.Cli.Packs.Manifest;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Lunapack.Cli.Project;

internal sealed class ProjectManifestStore(IFileSystem fileSystem)
{
    public const string FileName = "lunapack.yml";

    private static readonly IDeserializer _deserializer = new StaticDeserializerBuilder(
        new LunapackYamlContext()
    )
        .IgnoreUnmatchedProperties()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new ScalarValueDictionaryYamlTypeConverter())
        .Build();

    private readonly IFileSystem _fileSystem = fileSystem;

    private static readonly ISerializer _serializer = new StaticSerializerBuilder(
        new LunapackYamlContext()
    )
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .WithTypeConverter(new ScalarValueDictionaryYamlTypeConverter())
        .Build();

    public async Task<ManifestOperationResult<ProjectManifest>> LoadAsync(string projectDirectory)
    {
        var manifestPath = GetManifestPath(projectDirectory);
        if (!_fileSystem.File.Exists(manifestPath))
        {
            return ManifestOperationResult<ProjectManifest>.Failure(
                $"Missing {FileName} in '{projectDirectory}'."
            );
        }

        try
        {
            var manifest = _deserializer.Deserialize<ProjectManifest>(
                _fileSystem.File.ReadAllText(manifestPath)
            );
            if (manifest is null || !await IsValidAsync(manifest))
            {
                return ManifestOperationResult<ProjectManifest>.Failure(
                    $"Invalid {FileName} in '{projectDirectory}'."
                );
            }

            return ManifestOperationResult<ProjectManifest>.Success(manifest);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or YamlDotNet.Core.YamlException
            )
        {
            return ManifestOperationResult<ProjectManifest>.Failure(
                $"Unable to read {FileName} in '{projectDirectory}': {exception.Message}"
            );
        }
    }

    public async Task<ManifestOperationResult<bool>> SaveAsync(
        string projectDirectory,
        ProjectManifest manifest
    )
    {
        if (!await IsValidAsync(manifest))
        {
            return ManifestOperationResult<bool>.Failure(
                "Refusing to write a manifest that does not match the schema."
            );
        }

        var manifestPath = GetManifestPath(projectDirectory);
        var temporaryPath = $"{manifestPath}.{Guid.NewGuid():N}.tmp";
        string error;
        string cleanupError;

        try
        {
            _fileSystem.File.WriteAllText(temporaryPath, _serializer.Serialize(manifest));
            ProjectMutationPathSecurity.MoveStagedFile(
                _fileSystem,
                projectDirectory,
                temporaryPath,
                manifestPath,
                overwrite: true
            );

            return ManifestOperationResult<bool>.Success(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = $"Unable to write {FileName}: {exception.Message}";
        }
        finally
        {
            cleanupError = ProjectMutationPathSecurity.TryDeleteTemporaryFile(
                _fileSystem,
                projectDirectory,
                temporaryPath
            );
        }

        return ManifestOperationResult<bool>.Failure(error + cleanupError);
    }

    private string GetManifestPath(string projectDirectory) =>
        _fileSystem.Path.Combine(projectDirectory, FileName);

    private static async Task<bool> IsValidAsync(ProjectManifest manifest)
    {
        return await Task.FromResult(ManifestModelValidator.Validate(manifest).Count == 0);
    }
}
