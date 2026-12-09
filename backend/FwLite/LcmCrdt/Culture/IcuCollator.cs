using System.Collections;
using System.Globalization;
using SIL.WritingSystems;

namespace LcmCrdt.Culture;

/// <summary>
/// Adapts an icu.net collator (locale or custom rules) to <see cref="ICollator"/>.
/// </summary>
internal sealed class IcuCollator : ICollator
{
    private readonly Icu.Collation.Collator _collator;

    private IcuCollator(Icu.Collation.Collator collator) => _collator = collator;

    public static IcuCollator FromLocale(string locale)
    {
        IcuInit.EnsureInitialized();
        return new(Icu.Collation.Collator.Create(locale, Icu.Collation.Collator.Fallback.FallbackAllowed));
    }

    public static IcuCollator Root() => FromLocale("root");

    public static IcuCollator FromRules(string rules)
    {
        IcuInit.EnsureInitialized();
        // Decode \uXXXX escapes the same way libpalaso's IcuRulesCollator does, so ICU sees the same rules FLEx gives it.
        return new(new Icu.Collation.RuleBasedCollator(LdmlCollationParser.ReplaceUnicodeEscapesForIcu(rules)));
    }

    public int Compare(string? x, string? y) =>
        _collator.Compare(x ?? string.Empty, y ?? string.Empty);

    /// <summary>
    /// Compares UTF-8 text without decoding it, e.g. the bytes SQLite hands a collation callback.
    /// </summary>
    public int CompareUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y) => _collator.CompareUtf8(x, y);

    public SortKey GetSortKey(string source) =>
        throw new NotSupportedException("ICU sort keys are not used by FwLite collation.");

    int IComparer.Compare(object? x, object? y) => Compare(x as string, y as string);
}
