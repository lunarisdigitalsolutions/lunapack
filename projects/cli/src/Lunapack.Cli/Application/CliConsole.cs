using Lunapack.Cli.Application.Diagnostics;
using Lunapack.Cli.Packs;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Lunapack.Cli.Application;

internal sealed class CliConsole(
    IAnsiConsole ansiConsole,
    CliLogLevel minimumLevel,
    bool sanitizeOutput = false,
    SourceProgressReporter? sourceProgress = null
)
{
    public bool IsInteractive => ansiConsole.Profile.Capabilities.Interactive;

    public bool CanPrompt =>
        IsInteractive
        && (!ReferenceEquals(ansiConsole, AnsiConsole.Console) || !Console.IsInputRedirected);

    public SourceProgressReporter SourceProgress { get; } =
        sourceProgress ?? SourceProgressReporter.Disabled;

    public int Fail(string? message)
    {
        Error(message ?? "Command failed.");
        return 1;
    }

    public int FailLines(string? message)
    {
        ErrorLines(message ?? "Command failed.");
        return 1;
    }

    public void Verbose(string message) => Write(CliLogLevel.Verbose, message);

    public void Debug(string message) => Write(CliLogLevel.Debug, message);

    public void Info(string message) => Write(CliLogLevel.Info, message);

    public void InfoLines(string message) => WriteLines(CliLogLevel.Info, message);

    public void MarkupInfo(string markup)
    {
        if (IsEnabled(CliLogLevel.Info))
        {
            ansiConsole.MarkupLine(Sanitize(markup));
        }
    }

    public void Success(string message) => WriteStyledInfo("green", message);

    public void Accent(string message) => WriteStyledInfo("cyan", message);

    public void Warning(string message) => Write(CliLogLevel.Warning, message);

    public void WarningLines(string message) => WriteLines(CliLogLevel.Warning, message);

    public void Error(string message) => Write(CliLogLevel.Error, message);

    public void ErrorLines(string message) => WriteLines(CliLogLevel.Error, message);

    public void Render(IRenderable renderable) => ansiConsole.Write(renderable);

    /// <summary>
    /// Asks for a confirmation. Enter selects the default. An unreadable answer declines.
    /// </summary>
    public bool Confirm(string prompt, bool defaultValue) =>
        ReadAnswer(prompt, defaultValue, unreadableValue: false);

    private bool ReadAnswer(string prompt, bool defaultValue, bool unreadableValue)
    {
        using var pause = SourceProgress.Suspend();
        var defaultChoice = defaultValue ? "Y" : "N";
        ansiConsole.Markup(
            $"{Markup.Escape(Sanitize(prompt))} [[{(defaultValue ? "Y/n" : "y/N")}]] ({defaultChoice}) "
        );
        var response = ansiConsole.Input.ReadKey(intercept: false);
        ansiConsole.WriteLine();

        return response switch
        {
            null => unreadableValue,
            { Key: ConsoleKey.Enter } => defaultValue,
            { KeyChar: 'y' or 'Y' } => true,
            _ => false,
        };
    }

    public bool ConfirmWithDetails(string prompt, IEnumerable<string> details, bool defaultValue)
    {
        WriteDetails(details);
        return Confirm(prompt, defaultValue);
    }

    public void WriteDetails(IEnumerable<string> details)
    {
        foreach (var detail in details)
        {
            ansiConsole.WriteLine(Sanitize(detail));
        }
    }

    public bool WaitForContinue()
    {
        using var pause = SourceProgress.Suspend();
        Info("Press Enter to continue...");
        try
        {
            ConsoleKeyInfo? key;
            do
            {
                key = ansiConsole.Input.ReadKey(intercept: true);
            } while (key is not null && key.Value.Key != ConsoleKey.Enter);

            return key is not null;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public string Prompt(PackParameterPrompt parameter)
    {
        using var pause = SourceProgress.Suspend();
        var prompt = FormatParameterPrompt(parameter);
        return parameter.Definition.Type switch
        {
            PackParameterType.String => ansiConsole.Prompt(
                CreateTextPrompt(prompt, parameter.Definition.Default as string)
            ),
            PackParameterType.Bool => PromptBoolean(
                prompt,
                parameter.Definition.Default as bool? ?? true
            ),
            PackParameterType.Enum => ansiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title(prompt)
                    .AddChoices(OrderChoices(parameter.Definition))
            ),
            _ => throw new InvalidOperationException(
                $"Unsupported parameter type '{parameter.Definition.Type}'."
            ),
        };
    }

    public IReadOnlyList<string> PromptValues(PackParameterPrompt parameter)
    {
        using var pause = SourceProgress.Suspend();
        if (!parameter.Definition.Multiple)
        {
            return [Prompt(parameter)];
        }

        var prompt = new MultiSelectionPrompt<string>()
            .Title(FormatParameterPrompt(parameter))
            .NotRequired()
            .AddChoices(parameter.Definition.Values);
        if (parameter.Definition.Default is IEnumerable<object> defaultValues)
        {
            foreach (var defaultValue in defaultValues.OfType<string>())
            {
                prompt.Select(defaultValue);
            }
        }

        return ansiConsole.Prompt(prompt);
    }

    public string PromptText(string prompt, string? defaultValue = null, bool allowEmpty = false)
    {
        using var pause = SourceProgress.Suspend();
        var textPrompt = new TextPrompt<string>(Markup.Escape(Sanitize(prompt)));
        if (defaultValue is not null)
        {
            textPrompt.DefaultValue(defaultValue);
        }

        if (allowEmpty)
        {
            textPrompt.AllowEmpty();
        }

        return ansiConsole.Prompt(textPrompt);
    }

    public string PromptSecret(string prompt)
    {
        using var pause = SourceProgress.Suspend();
        return ansiConsole.Prompt(new TextPrompt<string>(Markup.Escape(Sanitize(prompt))).Secret());
    }

    public Task<T> RunWithStatusAsync<T>(string description, Func<Task<T>> action) =>
        IsEnabled(CliLogLevel.Info) && IsInteractive && ansiConsole.Profile.Capabilities.Ansi
            ? ansiConsole
                .Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync(Sanitize(description), _ => action())
            : action();

    // A parameter value is not a consent decision, so an unreadable answer keeps the default.
    private string PromptBoolean(string prompt, bool defaultValue) =>
        ReadAnswer(prompt, defaultValue, unreadableValue: defaultValue) ? "true" : "false";

    private bool IsEnabled(CliLogLevel level) => level >= minimumLevel;

    private static TextPrompt<string> CreateTextPrompt(string prompt, string? defaultValue)
    {
        var textPrompt = new TextPrompt<string>(prompt);
        return defaultValue is null ? textPrompt : textPrompt.DefaultValue(defaultValue);
    }

    private static IEnumerable<string> OrderChoices(PackParameterDefinition definition) =>
        definition.Default is not string defaultValue
            ? definition.Values
            :
            [
                defaultValue,
                .. definition.Values.Where(value =>
                    !string.Equals(value, defaultValue, StringComparison.Ordinal)
                ),
            ];

    private void WriteStyledInfo(string style, string message)
    {
        if (IsEnabled(CliLogLevel.Info))
        {
            ansiConsole.MarkupLine($"[{style}]{Markup.Escape(Sanitize(message))}[/]");
        }
    }

    private string FormatParameterPrompt(PackParameterPrompt parameter)
    {
        var displayName = parameter.Definition.DisplayName ?? parameter.Id;
        var description = parameter.Definition.Description;
        var details = description is null ? string.Empty : $"[grey]{Markup.Escape(description)}[/]";
        return Sanitize($"[bold]{Markup.Escape(displayName)}[/] ({details})\n");
    }

    private void Write(CliLogLevel level, string message)
    {
        if (!IsEnabled(level))
        {
            return;
        }

        if (level == CliLogLevel.Info)
        {
            ansiConsole.WriteLine(Sanitize(message));
            return;
        }

        var style = level switch
        {
            CliLogLevel.Verbose => "grey",
            CliLogLevel.Debug => "blue",
            CliLogLevel.Warning => "yellow",
            CliLogLevel.Error => "red",
            _ => throw new InvalidOperationException($"Unsupported log level '{level}'."),
        };
        ansiConsole.MarkupLine(
            $"[{style}]{level.ToString().ToLowerInvariant()}:[/] {Markup.Escape(Sanitize(message))}"
        );
    }

    private string Sanitize(string value) =>
        TerminalText.EncodeControls(sanitizeOutput ? CliTerminalSanitizer.Sanitize(value) : value);

    private void WriteLines(CliLogLevel level, string message)
    {
        using var reader = new StringReader(message);
        while (reader.ReadLine() is { } line)
        {
            Write(level, line);
        }
    }
}
