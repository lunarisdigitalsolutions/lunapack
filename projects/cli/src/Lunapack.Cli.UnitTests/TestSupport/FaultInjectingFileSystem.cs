using System.IO.Abstractions;
using System.Reflection;

namespace Lunapack.Cli.UnitTests.TestSupport;

internal sealed class FaultInjectingFileSystem : IFileSystem
{
    private readonly IFileSystem _inner;

    public FaultInjectingFileSystem(IFileSystem inner)
    {
        _inner = inner;
        File = DispatchProxy.Create<IFile, FaultInjectingFileProxy>();
        var proxy = (FaultInjectingFileProxy)(object)File;
        proxy.Target = inner.File;
        proxy.BeforeInvocation = HandleInvocation;
    }

    public Action<string>? BeforeDelete { get; set; }

    public Action<string, string, bool>? BeforeMove { get; set; }

    public Action<string>? BeforeOpen { get; set; }

    public Action<string>? BeforeGetAttributes { get; set; }

    public IDirectory Directory => _inner.Directory;

    public IDirectoryInfoFactory DirectoryInfo => _inner.DirectoryInfo;

    public IDriveInfoFactory DriveInfo => _inner.DriveInfo;

    public IFile File { get; }

    public IFileInfoFactory FileInfo => _inner.FileInfo;

    public IFileStreamFactory FileStream => _inner.FileStream;

    public IFileSystemWatcherFactory FileSystemWatcher => _inner.FileSystemWatcher;

    public IFileVersionInfoFactory FileVersionInfo => _inner.FileVersionInfo;

    public IPath Path => _inner.Path;

    public IRandomAccess RandomAccess => _inner.RandomAccess;

    private void HandleInvocation(MethodInfo method, object?[] arguments)
    {
        switch (method.Name)
        {
            case nameof(IFile.GetAttributes) when arguments is [string path]:
                BeforeGetAttributes?.Invoke(path);
                return;
            case nameof(IFile.Open) when arguments is [string path, ..]:
                BeforeOpen?.Invoke(path);
                return;
            case nameof(IFile.Delete) when arguments is [string path]:
                BeforeDelete?.Invoke(path);
                return;
            case nameof(IFile.Move) when arguments is [string source, string destination]:
                BeforeMove?.Invoke(source, destination, false);
                return;
            case nameof(IFile.Move)
                when arguments is [string source, string destination, bool overwrite]:
                BeforeMove?.Invoke(source, destination, overwrite);
                return;
        }
    }
}
