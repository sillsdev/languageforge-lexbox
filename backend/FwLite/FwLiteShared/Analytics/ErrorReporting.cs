using System.Text.RegularExpressions;
using FwLiteShared.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace FwLiteShared.Analytics;

/// <summary>
/// Builds the Mixpanel <see cref="ErrorEvent"/> from a logged error. Every free-text value goes through
/// <see cref="ErrorScrubber"/>; see it for what is redacted.
/// </summary>
public static partial class ErrorReporting
{
    public const string ErrorEvent = "error";
    public const string DotnetSource = "dotnet";
    public const string JsSource = "js";
    private const int MaxInnerExceptions = 5;

    // "TypeError: x" or "System.InvalidOperationException: x" at the start of a viewer error message
    [GeneratedRegex(@"^([\w.]{0,120}?(?:Error|Exception)):")]
    private static partial Regex JsErrorTypeRegex();

    // "https://svelte.dev/e/state_unsafe_mutation": the last segment is Svelte's name for the error
    [GeneratedRegex(@"\bhttps://svelte\.dev/e/([a-z0-9_]{1,80})\b")]
    private static partial Regex SvelteErrorRegex();

    // A relayed .NET type name: namespaced, PascalCase segments
    [GeneratedRegex(@"^(?:[A-Z]\w*\.)+[A-Z]\w*$")]
    private static partial Regex DotnetTypeNameRegex();

    // The viewer's message text is untrusted, so only these (or .NET type names) are reported as the type.
    private static readonly HashSet<string> JsErrorTypes =
    [
        "Error", "AggregateError", "EvalError", "RangeError", "ReferenceError", "SyntaxError", "TypeError",
        "URIError", "DOMException",
    ];

    public static Dictionary<string, object?> BuildProperties(
        string category,
        LogLevel level,
        string? messageTemplate,
        Exception? exception)
    {
        var properties = new Dictionary<string, object?>
        {
            ["error_source"] = exception is JsErrorException ? JsSource : DotnetSource,
            ["log_category"] = category,
            ["log_level"] = level.ToString(),
        };
        if (ErrorScrubber.ScrubMessage(messageTemplate) is { } template)
            properties["message_template"] = template;
        if (exception is null)
            return properties;

        var reported = ReportedException(exception);
        properties["exception_type"] = ExceptionType(reported);
        if (ExceptionMessage(reported) is { } message)
            properties["exception_message"] = message;
        var stack = ErrorScrubber.ScrubStack(reported.StackTrace);
        if (stack.Count > 0)
            properties["exception_stack"] = stack;

        var all = WithInnerExceptions(exception).ToList();
        var others = all
            .Where(e => !ReferenceEquals(e, reported))
            .Take(MaxInnerExceptions)
            .Select(e => ErrorScrubber.Truncate($"{ExceptionType(e)}: {ExceptionMessage(e)}",
                ErrorScrubber.MaxStringBytes))
            .ToList();
        if (others.Count > 0)
            properties["inner_exceptions"] = others;

        if (all.OfType<SqliteException>().FirstOrDefault() is { } sqlite)
        {
            properties["sqlite_error_code"] = sqlite.SqliteErrorCode;
            properties["sqlite_extended_error_code"] = sqlite.SqliteExtendedErrorCode;
        }
        return properties;
    }

    /// <summary>
    /// The exception whose type, message and stack lead the report. A wrapper that was never thrown (the
    /// <see cref="AggregateException"/> of an unobserved task) has no stack and a generic message, so the
    /// innermost exception is reported instead and the wrappers go in <c>inner_exceptions</c>.
    /// </summary>
    private static Exception ReportedException(Exception exception)
    {
        if (exception is not AggregateException && !string.IsNullOrEmpty(exception.StackTrace))
            return exception;
        var innermost = exception;
        while (innermost.InnerException is { } inner)
            innermost = inner;
        return innermost;
    }

    private static string? ExceptionMessage(Exception exception) => exception is SqliteException
        ? ErrorScrubber.ScrubSqliteMessage(exception.Message)
        : ErrorScrubber.ScrubMessage(exception.Message);

    /// <summary>
    /// The exception and every nested one, outermost first. An <see cref="AggregateException"/> (e.g. several failed tasks)
    /// contributes all of its inner exceptions, not just the first one that <see cref="Exception.InnerException"/> returns.
    /// </summary>
    private static IEnumerable<Exception> WithInnerExceptions(Exception exception)
    {
        var pending = new Queue<Exception>([exception]);
        while (pending.TryDequeue(out var next))
        {
            yield return next;
            foreach (var child in Children(next))
                pending.Enqueue(child);
        }

        static IEnumerable<Exception> Children(Exception e) => e switch
        {
            AggregateException aggregate => aggregate.InnerExceptions,
            { InnerException: { } innerException } => [innerException],
            _ => [],
        };
    }

    private static string ExceptionType(Exception exception)
    {
        if (exception is JsErrorException)
        {
            // Svelte's production errors are just a link, which the scrubber turns into "<url>".
            if (SvelteErrorRegex().Match(exception.Message) is { Success: true } svelte)
                return svelte.Groups[1].Value;
            var match = JsErrorTypeRegex().Match(exception.Message);
            var type = match.Groups[1].Value;
            return match.Success && (JsErrorTypes.Contains(type) || DotnetTypeNameRegex().IsMatch(type)) ? type : "Error";
        }
        return exception.GetType().FullName ?? exception.GetType().Name;
    }
}
