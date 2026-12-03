using System.IO.Abstractions;
using System.Text;

namespace Lunapack.Cli.Trust;

internal sealed class UserSidecarFile
{
    private readonly string _description;
    private readonly IFileSystem _fileSystem;

    public UserSidecarFile(
        IFileSystem fileSystem,
        string settingsDirectory,
        string fileName,
        string description
    )
    {
        _fileSystem = fileSystem;
        _description = description;
        SettingsDirectory = fileSystem.Path.GetFullPath(settingsDirectory);
        SettingsPath = fileSystem.Path.Combine(SettingsDirectory, fileName);
    }

    public string SettingsDirectory { get; }

    public string SettingsPath { get; }

    public bool Exists() => _fileSystem.File.Exists(SettingsPath);

    public string? ValidateExistingPaths() => ValidateExistingPaths(hardenDirectory: false);

    public string? PrepareForWrite() => ValidateExistingPaths(hardenDirectory: true);

    private string? ValidateExistingPaths(bool hardenDirectory)
    {
        if (_fileSystem.File.Exists(SettingsDirectory))
        {
            return $"{_description} path '{SettingsDirectory}' must be a directory.";
        }

        if (_fileSystem.Directory.Exists(SettingsDirectory))
        {
            var directoryError = hardenDirectory
                ? UserSettingsPathSecurity.HardenExisting(
                    _fileSystem,
                    SettingsDirectory,
                    directory: true
                )
                : UserSettingsPathSecurity.ValidateExisting(
                    _fileSystem,
                    SettingsDirectory,
                    directory: true
                );
            if (directoryError is not null)
            {
                return directoryError;
            }
        }

        if (_fileSystem.Directory.Exists(SettingsPath))
        {
            return $"{_description} path '{SettingsPath}' must be a regular file.";
        }

        if (!_fileSystem.File.Exists(SettingsPath))
        {
            return null;
        }

        return UserSettingsPathSecurity.ValidateExisting(
            _fileSystem,
            SettingsPath,
            directory: false
        );
    }

    public string ReadAllText() => _fileSystem.File.ReadAllText(SettingsPath);

    public void WriteAllText(string content)
    {
        var temporaryPath = _fileSystem.Path.Combine(
            SettingsDirectory,
            $".{_fileSystem.Path.GetFileName(SettingsPath)}.{Guid.NewGuid():N}.tmp"
        );
        try
        {
            EnsureSettingsDirectory();
            using (
                var stream = UserSettingsPathSecurity.CreatePrivateFile(_fileSystem, temporaryPath)
            )
            using (
                var writer = new StreamWriter(
                    stream,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    bufferSize: 1024,
                    leaveOpen: false
                )
            )
            {
                writer.Write(content);
            }

            _fileSystem.File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        finally
        {
            if (_fileSystem.File.Exists(temporaryPath))
            {
                _fileSystem.File.Delete(temporaryPath);
            }
        }
    }

    private void EnsureSettingsDirectory()
    {
        var error = UserSettingsPathSecurity.EnsurePrivateDirectory(_fileSystem, SettingsDirectory);
        if (error is not null)
        {
            throw new IOException(error);
        }
    }
}
