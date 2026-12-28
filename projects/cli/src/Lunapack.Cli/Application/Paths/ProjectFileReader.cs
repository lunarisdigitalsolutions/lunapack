using System.IO.Abstractions;

namespace Lunapack.Cli.Application.Paths;

internal static class ProjectFileReader
{
    public static Stream OpenRead(
        IFileSystem fileSystem,
        string projectDirectory,
        string projectRelativePath,
        bool requireRegularFile = false
    )
    {
        var normalized = ProjectPath.NormalizeProjectRelativePath(
            fileSystem,
            projectDirectory,
            projectRelativePath
        );
        if (normalized.Value is not { } targetPath)
        {
            throw new IOException(
                $"Managed target '{projectRelativePath}' is not a safe project-relative path: {normalized.Error}"
            );
        }

        var projectPath = fileSystem.Path.GetFullPath(projectDirectory);
        var fullTargetPath = fileSystem.Path.GetFullPath(targetPath, projectPath);
        ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, projectPath, fullTargetPath);
        Stream stream =
            requireRegularFile && UsesUnixFileTypes(fileSystem)
                ? UnixRegularFile.OpenRead(fullTargetPath)
                : OpenFileSystemStream(fileSystem, fullTargetPath, requireRegularFile);
        var validated = false;
        try
        {
            ProjectMutationPathSecurity.EnsureNoAliases(fileSystem, projectPath, fullTargetPath);
            validated = true;
            return stream;
        }
        finally
        {
            if (!validated)
            {
                stream.Dispose();
            }
        }
    }

    public static void EnsureRegularFile(IFileSystem fileSystem, string fullTargetPath)
    {
        if (UsesUnixFileTypes(fileSystem))
        {
            UnixRegularFile.CheckPath(fullTargetPath);
            return;
        }

        const FileAttributes nonRegular =
            FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device;
        if ((fileSystem.File.GetAttributes(fullTargetPath) & nonRegular) != (FileAttributes)0)
        {
            throw new IOException("The path does not refer to a regular file.");
        }
    }

    private static bool UsesUnixFileTypes(IFileSystem fileSystem) =>
        fileSystem is FileSystem && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS());

    private static FileSystemStream OpenFileSystemStream(
        IFileSystem fileSystem,
        string fullTargetPath,
        bool requireRegularFile
    )
    {
        if (requireRegularFile)
        {
            EnsureRegularFile(fileSystem, fullTargetPath);
        }

        return fileSystem.File.Open(
            fullTargetPath,
            new FileStreamOptions
            {
                Access = FileAccess.Read,
                Mode = FileMode.Open,
                Options = FileOptions.SequentialScan,
                Share = FileShare.Read,
            }
        );
    }
}
