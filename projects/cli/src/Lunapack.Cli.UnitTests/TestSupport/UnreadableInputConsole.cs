using Spectre.Console;
using Spectre.Console.Rendering;

namespace Lunapack.Cli.UnitTests;

/// <summary>
/// Writes to another console and returns no key, as a console without readable input does.
/// </summary>
internal sealed class UnreadableInputConsole(IAnsiConsole output) : IAnsiConsole, IAnsiConsoleInput
{
    public Profile Profile => output.Profile;

    public IAnsiConsoleCursor Cursor => output.Cursor;

    public IAnsiConsoleInput Input => this;

    public IExclusivityMode ExclusivityMode => output.ExclusivityMode;

    public RenderPipeline Pipeline => output.Pipeline;

    public void Clear(bool home) => output.Clear(home);

    public void Write(IRenderable renderable) => output.Write(renderable);

    public void WriteAnsi(Action<AnsiWriter> write) => output.WriteAnsi(write);

    public bool IsKeyAvailable() => false;

    public ConsoleKeyInfo? ReadKey(bool intercept) => null;

    public Task<ConsoleKeyInfo?> ReadKeyAsync(
        bool intercept,
        CancellationToken cancellationToken
    ) => Task.FromResult<ConsoleKeyInfo?>(null);
}
