using System.IO.Abstractions;
using System.Security.Cryptography;

namespace Lunapack.Cli.Application.Paths;

internal static class FileSha256
{
    public static string Compute(IFileSystem fileSystem, string path)
    {
        using var stream = fileSystem.File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
