using Spectre.Console;
using Spectre.Console.Rendering;

namespace Lunapack.Cli.Application.Diagnostics;

internal sealed class CliRedirectedConsole : IAnsiConsole
{
    private readonly IAnsiConsole _outputConsole;

    public CliRedirectedConsole(IAnsiConsole inputConsole, IAnsiConsole outputConsole)
    {
        _outputConsole = outputConsole;
        _outputConsole.Profile.Capabilities.Interactive = inputConsole
            .Profile
            .Capabilities
            .Interactive;
        Input = inputConsole.Input;
    }

    public Profile Profile => _outputConsole.Profile;

    public IAnsiConsoleCursor Cursor => _outputConsole.Cursor;

    public IAnsiConsoleInput Input { get; }

    public IExclusivityMode ExclusivityMode => _outputConsole.ExclusivityMode;

    public RenderPipeline Pipeline => _outputConsole.Pipeline;

    public void Clear(bool home) => _outputConsole.Clear(home);

    public void Write(IRenderable renderable)
    {
        if (renderable is not (Markup or Text or Paragraph))
        {
            _outputConsole.Write(renderable);
            return;
        }

        // Measure actual text rather than setting an enormous fixed width: some
        // renderables allocate padding proportional to the available width.
        var options = RenderOptions.Create(_outputConsole, Profile.Capabilities);
        var width = renderable.Measure(options, int.MaxValue).Max;
        var originalWidth = Profile.Width;
        try
        {
            Profile.Width = Math.Max(1, width);
            _outputConsole.Write(renderable);
        }
        finally
        {
            Profile.Width = originalWidth;
        }
    }

    public void WriteAnsi(Action<AnsiWriter> write) => _outputConsole.WriteAnsi(write);
}
