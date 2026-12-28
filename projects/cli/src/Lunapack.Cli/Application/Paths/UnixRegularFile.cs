using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Lunapack.Cli.Application.Paths;

internal static class UnixRegularFile
{
    private const int CurrentDirectory = -100;
    private const int EmptyPath = 0x1000;
    private const int DoNotFollowLink = 0x100;
    private const uint StatType = 1;
    private const ushort FileTypeMask = 0xF000;
    private const ushort RegularFileType = 0x8000;

    public static void CheckPath(string path)
    {
        if (OperatingSystem.IsLinux())
        {
            CheckType(
                InspectLinux(CurrentDirectory, EncodePath(path), DoNotFollowLink, out var linux),
                linux.Mode
            );
            return;
        }

        var encoded = EncodePath(path);
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? MacLStat64(encoded, out var mac)
                : MacLStat(encoded, out mac);
        CheckType(result, mac.Mode);
    }

    public static FileStream OpenRead(string path)
    {
        CheckPath(path);
        // Use O_NONBLOCK in case the regular file was replaced by a FIFO after the check.
        // Also refuse final-component symlinks and do not inherit the descriptor.
        const int macOpenFlags = 0x4 | 0x1000000 | 0x100; // O_NONBLOCK | O_CLOEXEC | O_NOFOLLOW
        const int linuxOpenFlags = 0x800 | 0x80000; // O_NONBLOCK | O_CLOEXEC
        var linuxNoFollow = RuntimeInformation.ProcessArchitecture
            is Architecture.Arm64
                or Architecture.Arm
            ? 0x8000
            : 0x20000;
        var flags = OperatingSystem.IsLinux() ? linuxOpenFlags | linuxNoFollow : macOpenFlags;
        var descriptor = Open(EncodePath(path), flags);
        if (descriptor < 0)
        {
            throw ReadError();
        }

        var handle = new SafeFileHandle(descriptor, ownsHandle: true);
        try
        {
            CheckHandle(descriptor);
            return new FileStream(handle, FileAccess.Read);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static void CheckHandle(int descriptor)
    {
        if (OperatingSystem.IsLinux())
        {
            CheckType(InspectLinux(descriptor, [0], EmptyPath, out var linux), linux.Mode);
            return;
        }

        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? MacFStat64(descriptor, out var mac)
                : MacFStat(descriptor, out mac);
        CheckType(result, mac.Mode);
    }

    private static void CheckType(int result, ushort mode)
    {
        if (result != 0)
        {
            throw ReadError();
        }

        if ((mode & FileTypeMask) != RegularFileType)
        {
            throw new IOException("The path does not refer to a regular file.");
        }
    }

    private static byte[] EncodePath(string path) => Encoding.UTF8.GetBytes(path + '\0');

    private static int InspectLinux(int descriptor, byte[] path, int flags, out LinuxStatus status)
    {
        try
        {
            return LinuxStat(descriptor, path, flags, StatType, out status);
        }
        catch (EntryPointNotFoundException exception)
        {
            throw new IOException(
                "Unable to verify regular files: libc does not provide statx.",
                exception
            );
        }
    }

    private static IOException ReadError() =>
        Marshal.GetLastPInvokeError() switch
        {
            2 => new FileNotFoundException(),
            20 => new DirectoryNotFoundException(),
            var error => new IOException($"Unable to inspect or open the file (errno {error})."),
        };

    // Linux statx and Darwin's 64-bit-inode stat have fixed layouts across supported architectures.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct LinuxStatus
    {
        [FieldOffset(28)]
        public ushort Mode;
    }

    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct MacStatus
    {
        [FieldOffset(4)]
        public ushort Mode;
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int LinuxStat(
        int descriptor,
        byte[] path,
        int flags,
        uint mask,
        out LinuxStatus status
    );

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
    private static extern int MacLStat64(byte[] path, out MacStatus status);

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int MacLStat(byte[] path, out MacStatus status);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    private static extern int MacFStat64(int descriptor, out MacStatus status);

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static extern int MacFStat(int descriptor, out MacStatus status);
}
