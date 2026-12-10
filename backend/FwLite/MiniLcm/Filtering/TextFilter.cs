using System.Globalization;
using System.Text;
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
            TextComparison.Contains => compareInfo.IndexOf(text, value, options) >= 0 || MatchesBeforeVowelSign(text, value, comparison, options),
            TextComparison.StartsWith => compareInfo.IsPrefix(text, value, options) || MatchesBeforeVowelSign(text, value, comparison, options),
            TextComparison.EndsWith => compareInfo.IsSuffix(text, value, options),
            TextComparison.Equals => compareInfo.Compare(text, value, options) == 0,
            _ => throw new ArgumentOutOfRangeException(nameof(comparison), comparison, null),
        };
    }

    /// <summary>
    /// ICU finds no match that ends inside a combining sequence. That is right for an accent (cafe is not in café),
    /// but it also hides a consonant that carries a vowel sign (Devanagari, Thai). So the text is also tried cut
    /// off before each vowel sign.
    /// </summary>
    private static bool MatchesBeforeVowelSign(ReadOnlySpan<char> text, ReadOnlySpan<char> value, TextComparison comparison, CompareOptions options)
    {
        if (value.IsEmpty) return false;
        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        // by rune: some scripts' vowel signs are outside the BMP
        var end = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (end > 0 && IsVowelSign(rune))
            {
                var head = text[..end];
                var matches = comparison is TextComparison.StartsWith
                    ? compareInfo.Compare(head, value, options) == 0
                    : compareInfo.IsSuffix(head, value, options);
                if (matches) return true;
            }
            end += rune.Utf16SequenceLength;
        }
        return false;
    }

    /// <summary>
    /// A combining mark that ICU weighs as a letter of its own, unlike an accent, which only modifies its base.
    /// </summary>
    private static bool IsVowelSign(Rune rune)
    {
        // Thai and Lao AM attach to their consonant like a combining mark, but are letters by category
        if (rune.Value is 0x0E33 or 0x0EB3) return true;
        if (Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)) return false;
        Span<char> chars = stackalloc char[2];
        return CultureInfo.InvariantCulture.CompareInfo.Compare(chars[..rune.EncodeToUtf16(chars)], default, CompareOptions.IgnoreNonSpace) != 0;
    }
}
