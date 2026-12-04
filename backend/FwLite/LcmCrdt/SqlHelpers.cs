using System.Globalization;
using System.Linq.Expressions;
using LcmCrdt.Data;
using LinqToDB;
using LinqToDB.DataProvider.SQLite;
using MiniLcm.Culture;
using MiniLcm.Filtering;

namespace LcmCrdt;

public static class SqlHelpers
{
    [ExpressionMethod(nameof(HasValueExpression))]
    public static bool HasValue(this MultiString ms, string value)
    {
        return ms.Values.Values.Contains(value);
    }

    private static Expression<Func<MultiString, string, bool>> HasValueExpression()
    {
        return (ms, value) => Json.QueryValues(ms).Contains(value);
    }

    [ExpressionMethod(nameof(SearchValueExpression))]
    public static bool SearchValue(this MultiString ms, string search, bool matchDiacritics)
    {
        return ms.Values.Any(pair => !pair.Key.IsAudio && pair.Value.ContainsDiacriticMatch(search, matchDiacritics));
    }

    private static Expression<Func<MultiString, string, bool, bool>> SearchValueExpression()
    {
        return (ms, search, matchDiacritics) => Json.QueryEntries(ms).Any(kv => !IsAudioWs(kv.Key) && ContainsIgnoreCaseAccents(kv.Value, search, matchDiacritics));
    }

    /// <summary>
    /// An audio writing system's IETF tag uses the Zxxx ("unwritten") script with an "audio"
    /// private-use variant (see <see cref="WritingSystemId.IsAudio"/>). Its stored value is a
    /// media-file reference, so it must be excluded from text searches. The LIKE patterns match
    /// "audio" as a whole hyphen-delimited subtag (not a substring like "audiophile"), so this
    /// stays in step with the exact-segment match <see cref="WritingSystemId.IsAudio"/> performs.
    /// </summary>
    [Sql.Expression("({0} LIKE '%-zxxx-%' AND ({0} LIKE '%-audio' OR {0} LIKE '%-audio-%'))", ServerSideOnly = true, IsPredicate = true)]
    public static bool IsAudioWs(string wsCode) => new WritingSystemId(wsCode).IsAudio;

    [Sql.Expression(CustomSqliteFunctionInterceptor.ContainsFunction + "({0}, {1}, {2})")]
    public static bool ContainsIgnoreCaseAccents(string s, string search, bool matchDiacritics) => s.ContainsDiacriticMatch(search, matchDiacritics);

    [Sql.Expression(CustomSqliteFunctionInterceptor.StartsWithFunction + "({0}, {1}, {2})")]
    public static bool StartsWithIgnoreCaseAccents(string s, string search, bool matchDiacritics) => s.StartsWithDiacriticMatch(search, matchDiacritics);

    [Sql.Expression(CustomSqliteFunctionInterceptor.HeadwordMatchRankFunction + "({0}, {1}, {2})")]
    public static int HeadwordMatchRank(string? s, string? search, bool matchDiacritics) =>
        s is null || search is null ? StringExtensions.NoHeadwordMatch : StringExtensions.HeadwordMatchRank(s, search, matchDiacritics);

    [Sql.Expression(CustomSqliteFunctionInterceptor.ToLowerCurrentCultureFunction + "({0})")]
    public static string ToLowerCurrentCulture(string s) => s.ToLower(CultureInfo.CurrentCulture);

    // Targets for GridifyStringMatch.Rewrite.
    [Sql.Expression(CustomSqliteFunctionInterceptor.EqualsIgnoreCaseFunction + "({0}, {1})")]
    public static bool EqualsIgnoreCase(string s, string value) => GridifyStringMatch.EqualsIgnoreCase(s, value);

    [Sql.Expression(CustomSqliteFunctionInterceptor.ContainsIgnoreCaseFunction + "({0}, {1})")]
    public static bool ContainsIgnoreCase(string s, string value) => GridifyStringMatch.ContainsIgnoreCase(s, value);

    [Sql.Expression(CustomSqliteFunctionInterceptor.StartsWithIgnoreCaseFunction + "({0}, {1})")]
    public static bool StartsWithIgnoreCase(string s, string value) => GridifyStringMatch.StartsWithIgnoreCase(s, value);

    [Sql.Expression(CustomSqliteFunctionInterceptor.EndsWithIgnoreCaseFunction + "({0}, {1})")]
    public static bool EndsWithIgnoreCase(string s, string value) => GridifyStringMatch.EndsWithIgnoreCase(s, value);

    [Sql.Expression(CustomSqliteFunctionInterceptor.ContainsMatchCaseFunction + "({0}, {1})")]
    public static bool ContainsMatchCase(string s, string value) => GridifyStringMatch.ContainsMatchCase(s, value);

    [Sql.Expression(CustomSqliteFunctionInterceptor.StartsWithMatchCaseFunction + "({0}, {1})")]
    public static bool StartsWithMatchCase(string s, string value) => GridifyStringMatch.StartsWithMatchCase(s, value);

    [Sql.Expression(CustomSqliteFunctionInterceptor.EndsWithMatchCaseFunction + "({0}, {1})")]
    public static bool EndsWithMatchCase(string s, string value) => GridifyStringMatch.EndsWithMatchCase(s, value);

    [Sql.Expression("({0} || {1} || {2})", PreferServerSide = true)]
    public static string ConcatTokens(string leading, string value, string trailing) => leading + value + trailing;
}
