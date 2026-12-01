using System.IO.Abstractions;
using Lunapack.Cli.Cache;

namespace Lunapack.Cli.UnitTests.Cache;

public sealed class UserProjectCacheRootTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "lunapack-user-cache-root-tests",
        Guid.NewGuid().ToString("N")
    );

    [Test]
    public async Task Resolve_WhenPosixPathContainsBackslash_DoesNotAliasPathSeparator()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip.Test("Literal backslashes are path separators on Windows.");
        }

        var literalBackslash = Path.Combine(_root, @"project\one");
        var nested = Path.Combine(_root, "project", "one");
        Directory.CreateDirectory(literalBackslash);
        Directory.CreateDirectory(nested);
        var resolver = new UserProjectCacheRoot(
            new FileSystem(),
            Path.Combine(_root, "profile", ".lunapack")
        );

        var first = resolver.Resolve(literalBackslash, "git-sources");
        var second = resolver.Resolve(nested, "git-sources");

        await Assert.That(first).IsNotEqualTo(second);
    }

    [Test]
    public async Task Resolve_WhenPlatformIsCaseInsensitive_NormalizesProjectCase()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS())
        {
            Skip.Test("The tested platforms use case-insensitive filesystem identities.");
        }

        var project = Path.Combine(_root, "Project");
        Directory.CreateDirectory(project);
        var resolver = new UserProjectCacheRoot(
            new FileSystem(),
            Path.Combine(_root, "profile", ".lunapack")
        );

        var first = resolver.Resolve(project, "git-sources");
        var second = resolver.Resolve(project.ToLowerInvariant(), "git-sources");

        await Assert.That(second).IsEqualTo(first);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
