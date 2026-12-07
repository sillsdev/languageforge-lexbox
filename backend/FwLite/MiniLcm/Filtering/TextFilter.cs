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
/// They give the same result on every backend, and with <c>i</c> they compare like search. Gridify's own
/// operators can't: SQLite runs its partial matches as LIKE, which ignores ASCII case, and its /i as lower(),
/// which folds only ASCII.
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

    private static readonly (string Name, TextComparison Comparison, CompareOptions Options)[] All =
    [
        .. from sensitivity in Sensitivities
        from comparison in Comparisons
        select ($"#{sensitivity.Flags}{comparison.Symbol}", comparison.Comparison, sensitivity.Options)
    ];

    /// <summary>
    /// No operator may be the start of another: Gridify tries them in no set order and takes the first that fits.
    /// </summary>
    public static IEnumerable<string> Operators => All.Select(o => o.Name);

    public static void RegisterOperators()
    {
        foreach (var (name, comparison, options) in All)
        {
            GridifyGlobalConfiguration.CustomOperators.Register(name,
                (field, value) => Matches((string)field, (string)value, comparison, options));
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
            // missing text is null on one backend and empty on the other, so neither may match, even an empty value
            if (text[part].IsEmpty) continue;
            if (MatchesOne(text[part], value, comparison, options)) return true;
        }
        return false;
    }

    private static bool MatchesOne(ReadOnlySpan<char> text, ReadOnlySpan<char> value, TextComparison comparison, CompareOptions options)
    {
        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        return comparison switch
        {
            TextComparison.Contains => compareInfo.IndexOf(text, value, options) >= 0 || ContainsCodeUnits(text, value, options),
            TextComparison.StartsWith => compareInfo.IsPrefix(text, value, options) || StartsWithCodeUnits(text, value, options),
            TextComparison.EndsWith => compareInfo.IsSuffix(text, value, options),
            TextComparison.Equals => compareInfo.Compare(text, value, options) == 0,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null),
        };
    }

    // ICU finds no match that starts or ends inside a combining sequence. That is right for an accent (cafe is not
    // in café), but it also hides a consonant that carries a vowel sign (Devanagari, Thai). So a match on the code
    // units counts too, unless an accent follows it.

    private static bool StartsWithCodeUnits(ReadOnlySpan<char> text, ReadOnlySpan<char> value, CompareOptions options)
    {
        return !value.IsEmpty && text.StartsWith(value, Ordinal(options)) && !IsAccent(text, value.Length);
    }

    private static bool ContainsCodeUnits(ReadOnlySpan<char> text, ReadOnlySpan<char> value, CompareOptions options)
    {
        if (value.IsEmpty) return false;
        var start = 0;
        while (start < text.Length)
        {
            var index = text[start..].IndexOf(value, Ordinal(options));
            if (index < 0) return false;
            if (!IsAccent(text, start + index + value.Length)) return true;
            start += index + 1;
        }
        return false;
    }

    private static StringComparison Ordinal(CompareOptions options)
    {
        return options.HasFlag(CompareOptions.IgnoreCase) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>
    /// A combining mark that only modifies its base letter. ICU gives it no weight of its own, unlike a vowel sign.
    /// </summary>
    private static bool IsAccent(ReadOnlySpan<char> text, int index)
    {
        if (index >= text.Length) return false;
        var category = char.GetUnicodeCategory(text[index]);
        if (category is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)) return false;
        return CultureInfo.InvariantCulture.CompareInfo.Compare(text.Slice(index, 1), default, CompareOptions.IgnoreNonSpace) == 0;
    }
}
