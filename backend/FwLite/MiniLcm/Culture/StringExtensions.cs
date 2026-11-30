using System.Globalization;
using System.Text;

namespace MiniLcm.Culture;

public static class StringExtensions
{
    /// <summary>
    /// Checks if <paramref name="str"/> contains <paramref name="search"/>, ignoring case.
    /// Diacritics are also ignored unless <paramref name="matchDiacritics"/> is set.
    /// </summary>
    public static bool ContainsDiacriticMatch(this string str, string search, bool matchDiacritics)
    {
        var options = DiacriticMatchOptions(matchDiacritics);
        return CultureInfo.InvariantCulture.CompareInfo.Contains(str, search, options);
    }

    /// <summary>
    /// Checks if <paramref name="str"/> starts with <paramref name="search"/>, ignoring case.
    /// Diacritics are also ignored unless <paramref name="matchDiacritics"/> is set.
    /// </summary>
    public static bool StartsWithDiacriticMatch(this string str, string search, bool matchDiacritics)
    {
        var options = DiacriticMatchOptions(matchDiacritics);
        return CultureInfo.InvariantCulture.CompareInfo.IsPrefix(str, search, options);
    }

    private static bool Contains(this CompareInfo compareInfo, string source, string value, CompareOptions options)
    {
        return compareInfo.IndexOf(source, value, options) >= 0;
    }

    public const int NoHeadwordMatch = 5;

    /// <summary>
    /// Search relevance of a headword, lower is better: prefix matches before other matches, and
    /// within each, exact diacritic matches first. One value so sorts need a single key.
    /// </summary>
    public static int HeadwordMatchRank(ReadOnlySpan<char> headword, ReadOnlySpan<char> search, bool matchDiacritics)
    {
        var compareInfo = CultureInfo.InvariantCulture.CompareInfo;
        var options = DiacriticMatchOptions(matchDiacritics);
        var exact = DiacriticMatchOptions(true);
        if (compareInfo.IsPrefix(headword, search, options))
        {
            if (matchDiacritics || compareInfo.IsPrefix(headword, search, exact)) return 0;
            return compareInfo.IndexOf(headword, search, exact) >= 0 ? 1 : 2;
        }
        if (compareInfo.IndexOf(headword, search, options) >= 0)
            return matchDiacritics || compareInfo.IndexOf(headword, search, exact) >= 0 ? 3 : 4;
        return NoHeadwordMatch;
    }

    public static CompareOptions DiacriticMatchOptions(bool matchDiacritics)
    {
        return matchDiacritics
            ? CompareOptions.IgnoreCase
            : CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    }

    public static bool Equals(this string str,
        string value,
        CultureInfo cultureInfo,
        CompareOptions comparison = CompareOptions.None)
    {
        return cultureInfo.CompareInfo.Compare(str, value, comparison) == 0;
    }
}
