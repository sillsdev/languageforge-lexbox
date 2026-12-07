using MiniLcm;
using MiniLcm.Culture;
using SIL.LCModel;

namespace FwDataMiniLcmBridge.Api;

internal static class Sorting
{
    public static IEnumerable<ILexEntry> ApplyHeadwordOrder(this IEnumerable<ILexEntry> entries, SortOptions order, int sortWsHandle, IComparer<string?> headwordComparer, int stemSecondaryOrder)
    {
        if (order.Ascending)
        {
            return entries
                .OrderBy(e => e.LexEntryHeadword(sortWsHandle, applyMorphTokens: false), headwordComparer)
                .ThenBy(e => e.PrimaryMorphType?.SecondaryOrder ?? stemSecondaryOrder)
                .ThenBy(e => e.HomographNumber)
                .ThenBy(e => e.Id.Guid);
        }
        else
        {
            return entries
                .OrderByDescending(e => e.LexEntryHeadword(sortWsHandle, applyMorphTokens: false), headwordComparer)
                .ThenByDescending(e => e.PrimaryMorphType?.SecondaryOrder ?? stemSecondaryOrder)
                .ThenByDescending(e => e.HomographNumber)
                .ThenByDescending(e => e.Id.Guid);
        }
    }

    /// <summary>
    /// Rough emulation of FTS search relevance. Headword matches come first, preferring
    /// prefix matches (e.g. when searching "tan" then "tanan" is before "matan"), then exact diacritic matches,
    /// then shorter, then alphabetical.
    /// See also: EntrySearchService.FilterAndRank for the FTS-based equivalent in LcmCrdt.
    /// </summary>
    public static IEnumerable<ILexEntry> ApplyRoughBestMatchOrder(this IEnumerable<ILexEntry> entries, SortOptions order, int sortWsHandle, IComparer<string?> headwordComparer, int stemSecondaryOrder, string? query, bool matchDiacritics, Func<ILexEntry, int>? extraFieldTier = null)
    {
        // PROTOTYPE: extraFieldTier is 0 for a core match, 1 for a definition-only match, 2 for an example-only match.
        // Added to "no headword match", so those entries rank below every core match.
        var projected = entries.Select(e =>
        {
            var rank = e.LexEntryHeadword(sortWsHandle, applyMorphTokens: true) is { } headwordWithTokens && !string.IsNullOrEmpty(query)
                ? StringExtensions.HeadwordMatchRank(headwordWithTokens, query, matchDiacritics)
                : StringExtensions.NoHeadwordMatch;
            if (rank == StringExtensions.NoHeadwordMatch && extraFieldTier is not null) rank += extraFieldTier(e);
            return (
                Entry: e,
                Headword: e.LexEntryHeadword(sortWsHandle, applyMorphTokens: false),
                Rank: rank);
        });
        if (order.Ascending)
        {
            return projected
                .OrderBy(x => x.Rank)
                .ThenBy(x => x.Headword?.Length ?? 0)
                .ThenBy(x => x.Headword, headwordComparer)
                .ThenBy(x => x.Entry.PrimaryMorphType?.SecondaryOrder ?? stemSecondaryOrder)
                .ThenBy(x => x.Entry.HomographNumber)
                .ThenBy(x => x.Entry.Id.Guid)
                .Select(x => x.Entry);
        }
        else
        {
            return projected
                .OrderByDescending(x => x.Rank)
                .ThenByDescending(x => x.Headword?.Length ?? 0)
                .ThenByDescending(x => x.Headword, headwordComparer)
                .ThenByDescending(x => x.Entry.PrimaryMorphType?.SecondaryOrder ?? stemSecondaryOrder)
                .ThenByDescending(x => x.Entry.HomographNumber)
                .ThenByDescending(x => x.Entry.Id.Guid)
                .Select(x => x.Entry);
        }
    }
}
