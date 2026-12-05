using System.IO.Abstractions;
using System.Security.Cryptography;

namespace Lunapack.Cli.Links;

internal static class LinkTargetDigest
{
    public static string Compute(IFileSystem fileSystem, string path)
    {
        using var stream = fileSystem.File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
