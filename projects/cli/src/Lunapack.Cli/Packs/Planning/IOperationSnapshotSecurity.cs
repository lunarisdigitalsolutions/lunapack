using System.IO.Abstractions;

namespace Lunapack.Cli.Packs.Planning;

internal interface IOperationSnapshotSecurity
{
    void ApplyDirectory(string path);

    Stream CreateFile(IFileSystem fileSystem, string path);

    void MakeReadOnly(IFileSystem fileSystem, string root);

    void PrepareForDelete(IFileSystem fileSystem, string root);
}
