using System.IO.Abstractions;
using System.Text;
using Lunapack.Cli.Application.Diagnostics;
using Spectre.Console;

namespace Lunapack.Cli;

internal static class Program
{
    static async Task<int> Main(string[] args)
    {
        if (Packs.Lifecycle.LifecycleHookSupervisor.IsInvocation(args))
        {
            return await Packs.Lifecycle.LifecycleHookSupervisor.RunAsync(args, new FileSystem());
        }

        // A redirected patch is a byte format, independent of the console's code page.
        using var patchOutput =
            Console.IsOutputRedirected
            && CliOutputFormatOption.TryGetCommand(args, out var command)
            && command is "export-patch"
                ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
                : null;
        return await new CliApplication(new FileSystem(), AnsiConsole.Console).RunAsync(
            args,
            Environment.CurrentDirectory,
            patchOutput
        );
    }
}
