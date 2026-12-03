using System.IO.Abstractions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Lunapack.Cli.Application.Paths;

namespace Lunapack.Cli.Trust;

internal static class UserSettingsPathSecurity
{
    private const UnixFileMode DirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode NonUserMode =
        UnixFileMode.GroupRead
        | UnixFileMode.GroupWrite
        | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead
        | UnixFileMode.OtherWrite
        | UnixFileMode.OtherExecute;

    public static string? ValidateExisting(IFileSystem fileSystem, string path, bool directory)
    {
        if (fileSystem.File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            return $"User settings path '{path}' cannot be a link or reparse point.";
        }

        return OperatingSystem.IsWindows()
            ? ValidateWindows(path, directory)
            : ValidateUnix(path, directory);
    }

    public static string? ValidateFileForUse(IFileSystem fileSystem, string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = fileSystem.File.GetAttributes(path);
        }
        catch (Exception exception)
            when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return $"File path '{path}' does not exist.";
        }

        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return $"File path '{path}' cannot be a link or reparse point.";
        }

        if (attributes.HasFlag(FileAttributes.Directory))
        {
            return $"File path '{path}' must be a regular file.";
        }

        return null;
    }

    public static string? ValidatePrivateFileForUse(IFileSystem fileSystem, string path)
    {
        var pathError = ValidateFileForUse(fileSystem, path);
        if (pathError is not null)
        {
            return pathError;
        }

        if (fileSystem is not FileSystem || !OperatingSystem.IsWindows())
        {
            return null;
        }

        var validationError = ValidateExisting(fileSystem, path, directory: false);
        return validationError is null
            ? null
            : ValidateWindowsHardenCandidate(path, directory: false);
    }

    public static string? EnsurePrivateDirectory(IFileSystem fileSystem, string path)
    {
        if (fileSystem.Directory.Exists(path))
        {
            return HardenExisting(fileSystem, path, directory: true);
        }

        if (fileSystem is not FileSystem)
        {
            fileSystem.Directory.CreateDirectory(path);
            return null;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                CreatePrivateWindowsDirectory(path);
            }
            else
            {
                Directory.CreateDirectory(path, DirectoryMode);
            }
        }
        catch (IOException) when (fileSystem.Directory.Exists(path))
        {
            return HardenExisting(fileSystem, path, directory: true);
        }

        var error = ValidateExisting(fileSystem, path, directory: true);
        return error is null ? null : HardenExisting(fileSystem, path, directory: true);
    }

    public static string? EnsurePrivateDirectoryTree(
        IFileSystem fileSystem,
        string securityRoot,
        string target
    )
    {
        var fullSecurityRoot = fileSystem.Path.GetFullPath(securityRoot);
        var fullTarget = fileSystem.Path.GetFullPath(target);
        var relative = ProjectPath.Normalize(
            fileSystem.Path.GetRelativePath(fullSecurityRoot, fullTarget)
        );
        if (
            fileSystem.Path.IsPathRooted(relative)
            || string.Equals(relative, "..", StringComparison.Ordinal)
            || relative.StartsWith("../", StringComparison.Ordinal)
        )
        {
            return $"User settings path '{target}' escapes its private root.";
        }

        var current = fullSecurityRoot;
        var error = EnsurePrivateDirectory(fileSystem, current);
        if (error is not null || string.Equals(relative, ".", StringComparison.Ordinal))
        {
            return error;
        }

        foreach (var segment in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = fileSystem.Path.Combine(current, segment);
            error = EnsurePrivateDirectory(fileSystem, current);
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    public static Stream CreatePrivateFile(
        IFileSystem fileSystem,
        string path,
        FileShare share = FileShare.None
    )
    {
        if (fileSystem is not FileSystem)
        {
            return fileSystem.File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite, share);
        }

        var stream = OperatingSystem.IsWindows()
            ? CreatePrivateWindowsFile(path, share)
            : new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = share,
                    UnixCreateMode = PrivateFileMode,
                }
            );
        try
        {
            var error = ValidateExisting(fileSystem, path, directory: false);
            if (error is not null)
            {
                throw new IOException(error);
            }

            return stream;
        }
        catch
        {
            stream.Dispose();
            try
            {
                fileSystem.File.Delete(path);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                // Preserve the original file-security failure.
            }

            throw;
        }
    }

    public static string? HardenExisting(IFileSystem fileSystem, string path, bool directory)
    {
        if (fileSystem.File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            return $"User settings path '{path}' cannot be a link or reparse point.";
        }

        if (fileSystem is not FileSystem)
        {
            return null;
        }

        var validationError = ValidateExisting(fileSystem, path, directory);
        if (validationError is null)
        {
            return null;
        }

        if (!OperatingSystem.IsWindows())
        {
            return validationError;
        }

        var candidateError = ValidateWindowsHardenCandidate(path, directory);
        if (candidateError is not null)
        {
            return candidateError;
        }

        Apply(path, directory);
        return ValidateExisting(fileSystem, path, directory);
    }

    public static void Apply(string path, bool directory)
    {
        if (OperatingSystem.IsWindows())
        {
            ApplyWindows(path, directory);
            return;
        }

        File.SetUnixFileMode(path, directory ? DirectoryMode : PrivateFileMode);
    }

    [UnsupportedOSPlatform("windows")]
    private static string? ValidateUnix(string path, bool directory)
    {
        var mode = File.GetUnixFileMode(path);
        var requiredMode = directory ? DirectoryMode : PrivateFileMode;
        return (mode & NonUserMode) == UnixFileMode.None && (mode & requiredMode) == requiredMode
            ? null
            : $"User settings path '{path}' must be accessible only by its owner.";
    }

    [SupportedOSPlatform("windows")]
    private static string? ValidateWindows(string path, bool directory)
    {
        var (identity, _) = GetWindowsIdentity();
        FileSystemSecurity security = directory
            ? new DirectoryInfo(path).GetAccessControl()
            : new FileInfo(path).GetAccessControl();
        return ValidateWindows(path, identity, security);
    }

    [SupportedOSPlatform("windows")]
    private static string? ValidateWindows(
        string path,
        SecurityIdentifier identity,
        FileSystemSecurity security
    )
    {
        if (security.GetOwner(typeof(SecurityIdentifier)) != identity)
        {
            return $"User settings path '{path}' must be owned only by the current user.";
        }

        if (!security.AreAccessRulesProtected)
        {
            return $"User settings path '{path}' must not inherit access control rules.";
        }

        return ValidateWindowsRules(path, identity, security);
    }

    [SupportedOSPlatform("windows")]
    private static string? ValidateWindowsHardenCandidate(string path, bool directory)
    {
        var (identity, defaultOwner) = GetWindowsIdentity();
        FileSystemSecurity security = directory
            ? new DirectoryInfo(path).GetAccessControl()
            : new FileInfo(path).GetAccessControl();
        if (security.AreAccessRulesProtected)
        {
            return ValidateWindows(path, identity, security);
        }

        var owner = security.GetOwner(typeof(SecurityIdentifier));
        if (
            owner is null
            || (!owner.Equals(identity) && (defaultOwner is null || !owner.Equals(defaultOwner)))
        )
        {
            return $"User settings path '{path}' must be owned only by the current user.";
        }

        return ValidateWindowsRules(path, identity, security);
    }

    [SupportedOSPlatform("windows")]
    private static string? ValidateWindowsRules(
        string path,
        SecurityIdentifier identity,
        FileSystemSecurity security
    )
    {
        var rules = security
            .GetAccessRules(
                includeExplicit: true,
                includeInherited: true,
                typeof(SecurityIdentifier)
            )
            .OfType<FileSystemAccessRule>()
            .ToList();
        if (rules.Any(rule => !rule.IdentityReference.Equals(identity)))
        {
            return $"User settings path '{path}' grants access to another identity.";
        }

        if (rules.Any(rule => rule.AccessControlType == AccessControlType.Deny))
        {
            return $"User settings path '{path}' must not deny access to the current user.";
        }

        return rules.Any(rule => rule.AccessControlType == AccessControlType.Allow)
            ? null
            : $"User settings path '{path}' must grant access to the current user.";
    }

    [SupportedOSPlatform("windows")]
    private static void CreatePrivateWindowsDirectory(string path)
    {
        var (identity, _) = GetWindowsIdentity();
        var security = new DirectorySecurity();
        security.SetOwner(identity);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(
            new FileSystemAccessRule(
                identity,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        new DirectoryInfo(path).Create(security);
    }

    [SupportedOSPlatform("windows")]
    private static FileStream CreatePrivateWindowsFile(string path, FileShare share)
    {
        var (identity, _) = GetWindowsIdentity();
        var security = new FileSecurity();
        security.SetOwner(identity);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(
            new FileSystemAccessRule(
                identity,
                FileSystemRights.FullControl,
                InheritanceFlags.None,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        return new FileInfo(path).Create(
            FileMode.CreateNew,
            FileSystemRights.FullControl,
            share,
            bufferSize: 4096,
            FileOptions.None,
            security
        );
    }

    [SupportedOSPlatform("windows")]
    private static void ApplyWindows(string path, bool directory)
    {
        var (identity, _) = GetWindowsIdentity();
        FileSystemSecurity security = directory
            ? new DirectoryInfo(path).GetAccessControl()
            : new FileInfo(path).GetAccessControl();

        try
        {
            if (security.GetOwner(typeof(SecurityIdentifier)) != identity)
            {
                security.SetOwner(identity);
            }

            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (
                var rule in security
                    .GetAccessRules(
                        includeExplicit: true,
                        includeInherited: false,
                        typeof(SecurityIdentifier)
                    )
                    .OfType<FileSystemAccessRule>()
                    .ToList()
            )
            {
                security.RemoveAccessRuleAll(rule);
            }

            var inheritanceFlags = directory
                ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit
                : InheritanceFlags.None;
            security.AddAccessRule(
                new FileSystemAccessRule(
                    identity,
                    FileSystemRights.FullControl,
                    inheritanceFlags,
                    PropagationFlags.None,
                    AccessControlType.Allow
                )
            );

            if (directory)
            {
                new DirectoryInfo(path).SetAccessControl((DirectorySecurity)security);
            }
            else
            {
                new FileInfo(path).SetAccessControl((FileSecurity)security);
            }
        }
        catch (PrivilegeNotHeldException exception)
        {
            throw new UnauthorizedAccessException(
                $"Unable to secure user settings path '{path}' for the current user.",
                exception
            );
        }

        var validationError = ValidateWindows(path, directory);
        if (validationError is not null)
        {
            throw new UnauthorizedAccessException(validationError);
        }
    }

    [SupportedOSPlatform("windows")]
    private static (
        SecurityIdentifier Identity,
        SecurityIdentifier? DefaultOwner
    ) GetWindowsIdentity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user =
            identity.User
            ?? throw new UnauthorizedAccessException(
                "Current Windows user has no security identifier."
            );
        return (user, identity.Owner);
    }
}
