using System.Globalization;
using Gridify;
using MiniLcm.Culture;
using MiniLcm.Models;

namespace MiniLcm.Filtering;

public enum TextComparison
{
    Contains,
    StartsWith,
    EndsWith,
    Equals,
}

/// <summary>
/// Gridify operators for text fields: <c>#</c>, then <c>i</c> to ignore case, <c>d</c> to ignore diacritics or
/// <c>di</c> for both, then <c>*</c> contains, <c>^</c> starts with, <c>$</c> ends with or <c>=</c> equals.
/// </summary>
/// <remarks>
/// They compare text the way search does, on every backend. Gridify's own operators can't: SQLite
/// runs its partial matches as LIKE, which ignores ASCII case, and its /i as lower(), which folds only ASCII.
/// </remarks>
public static class TextFilter
{
    private static readonly (string Flags, CompareOptions Options)[] Sensitivities =
    [
        ("", CompareOptions.None),
        ("i", StringExtensions.DiacriticMatchOptions(matchDiacritics: true)),
        ("d", CompareOptions.IgnoreNonSpace),
        ("di", StringExtensions.DiacriticMatchOptions(matchDiacritics: false)),
    ];

    private static readonly (string Symbol, TextComparison Comparison)[] Comparisons =
    [
        ("*", TextComparison.Contains),
        ("^", TextComparison.StartsWith),
        ("$", TextComparison.EndsWith),
        ("=", TextComparison.Equals),
    ];

    /// <summary>
    /// No operator may be the start of another: Gridify takes the first registered one the filter text starts with.
    /// </summary>
    public static IEnumerable<string> Operators =>
        from sensitivity in Sensitivities
        from comparison in Comparisons
        select $"#{sensitivity.Flags}{comparison.Symbol}";

    public static void RegisterOperators()
    {
        foreach (var (flags, options) in Sensitivities)
        {
            foreach (var (symbol, comparison) in Comparisons)
            {
                GridifyGlobalConfiguration.CustomOperators.Register($"#{flags}{symbol}",
                    (field, value) => Matches((string)field, (string)value, comparison, options));
            }
        }
    }

    public static bool Matches(string? text, string value, TextComparison comparison, CompareOptions options)
    {
        return text is not null && Matches(text.AsSpan(), value, comparison, options);
    }

    public static bool Matches(ReadOnlySpan<char> text, ReadOnlySpan<char> value, TextComparison comparison, CompareOptions options)
    {
        // ICU gives the separator no weight, so a match on the joined text could span two translations
        foreach (var part in text.Split(EntryFilterMapProvider<Entry>.TranslationSeparator[0]))
        {
            if (MatchesOne(text[part], value, comparison, options)) return true;
        }
        return false;
    }

    private static bool MatchesOne(ReadOnlySpan<char> text, ReadOnlySpan<char> value, TextComparison comparison, CompareOptions options)
    {
        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        return comparison switch
        {
            TextComparison.Contains => compareInfo.IndexOf(text, value, options) >= 0,
            TextComparison.StartsWith => compareInfo.IsPrefix(text, value, options),
            TextComparison.EndsWith => compareInfo.IsSuffix(text, value, options),
            TextComparison.Equals => compareInfo.Compare(text, value, options) == 0,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null),
        };
    }
}
