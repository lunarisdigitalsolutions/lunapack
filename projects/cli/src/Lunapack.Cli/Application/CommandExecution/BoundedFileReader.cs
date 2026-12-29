using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;

namespace Lunapack.Cli.Application.CommandExecution;

internal static class BoundedFileReader
{
    public static ManifestOperationResult<byte[]> ReadBytes(
        IFileSystem fileSystem,
        string path,
        long byteLimit,
        string inputName
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteLimit);

        using var input = fileSystem.File.OpenRead(path);
        return ReadBytes(input, byteLimit, inputName);
    }

    public static ManifestOperationResult<byte[]> ReadBytes(
        Stream input,
        long byteLimit,
        string inputName
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteLimit);
        using var buffer = new MemoryStream();
        var readBuffer = new byte[81_920];
        long bytesRead = 0;
        while (true)
        {
            var read = input.Read(readBuffer, 0, readBuffer.Length);
            if (read == 0)
            {
                break;
            }

            var observedBytes = checked(bytesRead + read);
            if (observedBytes > byteLimit)
            {
                return ManifestOperationResult<byte[]>.Failure(
                    $"{inputName} exceeds its {byteLimit} byte limit (at least {observedBytes} bytes read).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            buffer.Write(readBuffer, 0, read);
            bytesRead = observedBytes;
        }

        return ManifestOperationResult<byte[]>.Success(buffer.ToArray());
    }

    public static async Task<ManifestOperationResult<Contents>> ReadTextAsync(
        IFileSystem fileSystem,
        string path,
        long byteLimit,
        string inputName,
        bool includeSha256 = false
    )
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteLimit);

        await using var input = fileSystem.File.OpenRead(path);
        return await ReadTextAsync(input, byteLimit, inputName, includeSha256);
    }

    public static async Task<ManifestOperationResult<byte[]>> ReadBytesAsync(
        IFileSystem fileSystem,
        string path,
        long byteLimit,
        string inputName
    )
    {
        await using var input = fileSystem.File.OpenRead(path);
        using var buffer = new MemoryStream();
        var read = await ReadIntoBufferAsync(input, buffer, byteLimit, inputName);
        return read.IsSuccess
            ? ManifestOperationResult<byte[]>.Success(buffer.ToArray())
            : ManifestOperationResult<byte[]>.Failure(read.Error!, read.ErrorKind);
    }

    public static async Task<ManifestOperationResult<Contents>> ReadTextAsync(
        Stream input,
        long byteLimit,
        string inputName,
        bool includeSha256
    )
    {
        await using var buffer = new MemoryStream();
        var read = await ReadIntoBufferAsync(input, buffer, byteLimit, inputName);
        if (!read.IsSuccess)
        {
            return ManifestOperationResult<Contents>.Failure(read.Error!, read.ErrorKind);
        }

        buffer.Position = 0;
        using var reader = new StreamReader(
            buffer,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 1024,
            leaveOpen: true
        );
        var text = await reader.ReadToEndAsync();
        var sha256 = includeSha256
            ? Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))
            : null;
        return ManifestOperationResult<Contents>.Success(new Contents(text, buffer.Length, sha256));
    }

    private static async Task<ManifestOperationResult<bool>> ReadIntoBufferAsync(
        Stream input,
        MemoryStream buffer,
        long byteLimit,
        string inputName
    )
    {
        var readBuffer = new byte[81_920];
        while (true)
        {
            var read = await input.ReadAsync(readBuffer.AsMemory());
            if (read == 0)
            {
                return ManifestOperationResult<bool>.Success(true);
            }

            var observedBytes = checked(buffer.Length + read);
            if (observedBytes > byteLimit)
            {
                return ManifestOperationResult<bool>.Failure(
                    $"{inputName} exceeds its {byteLimit} byte limit (at least {observedBytes} bytes read).",
                    ManifestOperationErrorKind.ResourceLimitExceeded
                );
            }

            await buffer.WriteAsync(readBuffer.AsMemory(0, read));
        }
    }

    internal sealed record Contents(string Text, long ByteCount, string? Sha256);
}
