using System.Text.Json;
using Lunapack.Cli.Application.Serialization;
using Scriban;
using Scriban.Functions;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Lunapack.Cli.Packs;

/// <summary>
/// Makes Scriban's built-in functions and values work the same in the native and managed builds.
/// </summary>
/// <remarks>
/// Scriban finds some built-in functions, and the members of every .NET value, by reflection and
/// suppresses the trimming warnings. The native build does not contain that metadata, so
/// <c>date.now.year</c> rendered as empty and <c>date.parse</c> did not exist. This class names
/// them explicitly instead. After a Scriban update, the template tests show what is missing.
/// </remarks>
internal sealed class PackTemplateContext(bool jsonTemplates = false)
    : TemplateContext(CreateBuiltins(jsonTemplates), StringComparer.Ordinal)
{
    // Members keep Scriban's default names, which are the .NET names in snake case, and the .NET
    // declaration order, which object.keys and object.values show.
    private static readonly MemberAccessor<DateTime> _dateTimeAccessor = new([
        new("date", value => value.Date),
        new("day", value => value.Day),
        new("day_of_week", value => value.DayOfWeek),
        new("day_of_year", value => value.DayOfYear),
        new("hour", value => value.Hour),
        new("kind", value => value.Kind),
        new("millisecond", value => value.Millisecond),
        new("microsecond", value => value.Microsecond),
        new("nanosecond", value => value.Nanosecond),
        new("minute", value => value.Minute),
        new("month", value => value.Month),
        new("second", value => value.Second),
        new("ticks", value => value.Ticks),
        new("time_of_day", value => value.TimeOfDay),
        new("year", value => value.Year),
    ]);

    private static readonly MemberAccessor<TimeSpan> _timeSpanAccessor = new([
        new("ticks", value => value.Ticks),
        new("days", value => value.Days),
        new("hours", value => value.Hours),
        new("milliseconds", value => value.Milliseconds),
        new("microseconds", value => value.Microseconds),
        new("nanoseconds", value => value.Nanoseconds),
        new("minutes", value => value.Minutes),
        new("seconds", value => value.Seconds),
        new("total_days", value => value.TotalDays),
        new("total_hours", value => value.TotalHours),
        new("total_milliseconds", value => value.TotalMilliseconds),
        new("total_microseconds", value => value.TotalMicroseconds),
        new("total_nanoseconds", value => value.TotalNanoseconds),
        new("total_minutes", value => value.TotalMinutes),
        new("total_seconds", value => value.TotalSeconds),
    ]);

    // A loop over an object yields these pairs.
    private static readonly MemberAccessor<KeyValuePair<string, object?>> _pairAccessor = new([
        new("key", value => value.Key),
        new("value", value => value.Value),
    ]);

    public override string? ObjectToString(object? value, bool nested = false) =>
        value is KeyValuePair<string, object?> pair
            ? base.ObjectToString(
                new ScriptObject(StringComparer.Ordinal)
                {
                    ["key"] = pair.Key,
                    ["value"] = pair.Value,
                },
                nested: true
            )
            : base.ObjectToString(value, nested);

    protected override IObjectAccessor? GetMemberAccessorImpl(object target) =>
        target switch
        {
            DateTime => _dateTimeAccessor,
            TimeSpan => _timeSpanAccessor,
            KeyValuePair<string, object?> => _pairAccessor,
            _ => base.GetMemberAccessorImpl(target),
        };

    private static ScriptObject CreateBuiltins(bool jsonTemplates)
    {
        var builtins = GetDefaultBuiltinObject();
        var date = (ScriptObject)builtins["date"]!;
        date.SetValue(
            "parse",
            DelegateCustomFunction.CreateFunc<
                TemplateContext,
                string?,
                string?,
                string?,
                DateTime?
            >(DateTimeFunctions.Parse),
            readOnly: true
        );
        var objects = (ScriptObject)builtins["object"]!;
        objects.SetValue(
            "has_key",
            DelegateCustomFunction.CreateFunc<IDictionary<string, object?>?, string?, bool>(
                ObjectFunctions.HasKey
            ),
            readOnly: true
        );
        objects.SetValue(
            "has_value",
            DelegateCustomFunction.CreateFunc<IDictionary<string, object?>?, string?, bool>(
                ObjectFunctions.HasValue
            ),
            readOnly: true
        );
        var strings = (ScriptObject)builtins["string"]!;
        strings.SetValue(
            "index_of",
            DelegateCustomFunction.CreateFunc<string, string, int?, int?, string?, int>(
                StringFunctions.IndexOf
            ),
            readOnly: true
        );
        strings.SetValue(
            "slice",
            DelegateCustomFunction.CreateFunc<string?, int, int?, string>(StringFunctions.Slice),
            readOnly: true
        );
        var timeSpan = (ScriptObject)builtins["timespan"]!;
        timeSpan.SetValue("zero", TimeSpanFunctions.Zero, readOnly: false);

        if (jsonTemplates)
        {
            var json = new ScriptObject(StringComparer.Ordinal);
            json.SetValue(
                "string",
                DelegateCustomFunction.CreateFunc<TemplateContext, SourceSpan, object?, string>(
                    EncodeJsonString
                ),
                readOnly: true
            );
            builtins.SetValue("json", json, readOnly: true);
        }

        return builtins;
    }

    private static string EncodeJsonString(
        TemplateContext context,
        SourceSpan span,
        object? value
    ) =>
        value is string text
            ? JsonSerializer.Serialize(text, LunapackJsonContext.Default.String)
            : throw new JsonStringArgumentException(span);

    internal sealed class JsonStringArgumentException(SourceSpan span)
        : ScriptRuntimeException(span, "json.string requires a non-null string.");

    private sealed record Member<T>(string Name, Func<T, object?> Read);

    private sealed class MemberAccessor<T>(IReadOnlyList<Member<T>> members) : IObjectAccessor
        where T : struct
    {
        private readonly Dictionary<string, Func<T, object?>> _members = members.ToDictionary(
            member => member.Name,
            member => member.Read,
            StringComparer.Ordinal
        );

        public bool HasIndexer => false;

        public Type? IndexType => null;

        public int GetMemberCount(TemplateContext context, SourceSpan span, object target) =>
            members.Count;

        public IEnumerable<string> GetMembers(
            TemplateContext context,
            SourceSpan span,
            object target
        ) => members.Select(member => member.Name);

        public bool HasMember(
            TemplateContext context,
            SourceSpan span,
            object target,
            string member
        ) => _members.ContainsKey(member);

        public bool TryGetValue(
            TemplateContext context,
            SourceSpan span,
            object target,
            string member,
            out object? value
        )
        {
            var isKnown = _members.TryGetValue(member, out var read);
            value = read?.Invoke((T)target);
            return isKnown;
        }

        public bool TrySetValue(
            TemplateContext context,
            SourceSpan span,
            object target,
            string member,
            object? value
        ) => false;

        public bool TryGetItem(
            TemplateContext context,
            SourceSpan span,
            object target,
            object index,
            out object? value
        )
        {
            value = null;
            return false;
        }

        public bool TrySetItem(
            TemplateContext context,
            SourceSpan span,
            object target,
            object index,
            object? value
        ) => false;
    }
}
