using System.IO.Abstractions;
using Lunapack.Cli.Application.CommandExecution;
using Lunapack.Cli.Cache;
using Lunapack.Cli.Packs.Planning;

namespace Lunapack.Cli.Sources.Oci;

internal sealed class OciTemporaryWorkspace : IDisposable
{
    private readonly LunapackTemporaryWorkspace _workspace;

    private OciTemporaryWorkspace(LunapackTemporaryWorkspace workspace)
    {
        _workspace = workspace;
        Path = workspace.Path;
    }

    public string Path { get; }

    public static ManifestOperationResult<OciTemporaryWorkspace> Create(
        IFileSystem fileSystem,
        IOperationSnapshotSecurity? security = null
    )
    {
        var path = LunapackTemporaryPaths.CreateOciWorkspace(fileSystem);
        var snapshotSecurity = security ?? new OperationSnapshotSecurity();
        LunapackTemporaryWorkspace? workspace = null;
        try
        {
            workspace = LunapackTemporaryWorkspace.Create(
                fileSystem,
                CacheLocationKind.Oci,
                path,
                cleanupPath => Delete(fileSystem, snapshotSecurity, cleanupPath)
            );
            fileSystem.Directory.CreateDirectory(path);
            snapshotSecurity.ApplyDirectory(path);
            return ManifestOperationResult<OciTemporaryWorkspace>.Success(
                new OciTemporaryWorkspace(workspace)
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            workspace?.Dispose();
            return ManifestOperationResult<OciTemporaryWorkspace>.Failure(
                $"Unable to create a private OCI temporary workspace: {exception.Message}"
            );
        }
    }

    public void Dispose() => _workspace.Dispose();

    private static void Delete(
        IFileSystem fileSystem,
        IOperationSnapshotSecurity security,
        string path
    )
    {
        if (!fileSystem.Directory.Exists(path))
        {
            return;
        }

        security.PrepareForDelete(fileSystem, path);
        foreach (
            var file in fileSystem.Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
        )
        {
            fileSystem.File.SetAttributes(file, FileAttributes.Normal);
        }

        try
        {
            fileSystem.Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException("Unable to clean up the OCI temporary workspace.", exception);
        }
    }
}
