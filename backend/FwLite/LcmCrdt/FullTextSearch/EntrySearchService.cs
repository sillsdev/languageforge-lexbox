using System.Globalization;
using System.Text;
using LcmCrdt.Data;
using LinqToDB;
using LinqToDB.Async;
using LinqToDB.Data;
using LinqToDB.DataProvider.SQLite;
using LinqToDB.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LcmCrdt.FullTextSearch;

public class EntrySearchServiceFactory(
    Microsoft.EntityFrameworkCore.IDbContextFactory<LcmCrdtDbContext> dbContextFactory,
    IServiceProvider serviceProvider)
{
    public EntrySearchService CreateSearchService(LcmCrdtDbContext? dbContext = null)
    {
        return ActivatorUtilities.CreateInstance<EntrySearchService>(serviceProvider,
            dbContext ?? dbContextFactory.CreateDbContext(),
            dbContext is null);
    }
}

public class EntrySearchService(LcmCrdtDbContext dbContext, ILogger<EntrySearchService> logger, bool disposeOfDbContext)
    : IAsyncDisposable, IDisposable
{
    internal IQueryable<EntrySearchRecord> EntrySearchRecords => dbContext.Set<EntrySearchRecord>();

    //linq2db table
    private ITable<EntrySearchRecord> EntrySearchRecordsTable => dbContext.GetTable<EntrySearchRecord>();

    public IQueryable<Entry> Filter(IQueryable<Entry> queryable, string query, WritingSystemId wsId, MorphType[] morphTypes, bool matchDiacritics, ExtraSearchFields extraFields = ExtraSearchFields.None)
    {
        return FilterInternal(queryable, query, wsId, morphTypes, matchDiacritics, extraFields).Select(t => t.Entry);
    }

    /// <summary>
    /// Filters and ranks entries using FTS. Headword matches come first, preferring prefix matches
    /// (e.g. when searching "tan" then "tanan" is before "matan"), then exact diacritic matches, then shorter headwords, then alphabetical.
    /// Non-headword matches (gloss, definition) fall back to FTS rank.
    /// See also: <see cref="Sorting.ApplyRoughBestMatchOrder"/> for the non-FTS equivalent.
    /// </summary>
    public IQueryable<Entry> FilterAndRank(IQueryable<Entry> queryable,
        string query,
        WritingSystemId wsId,
        MorphType[] morphTypes,
        bool matchDiacritics,
        ExtraSearchFields extraFields = ExtraSearchFields.None)
    {
        var morphTypeTable = dbContext.GetTable<MorphType>();
        var filtered = FilterInternal(queryable, query, wsId, morphTypes, matchDiacritics, extraFields);
        // PROTOTYPE: 4 tiers. 1: headword matches, 2: other core matches (by FTS rank, as before),
        // 3: entries that only match a definition, 4: entries that only match an example or its translation.
        // Tiers 3 and 4 get no FTS rank: they fall through to headword length, then headword, like the fwdata order.
        var tiered = extraFields == ExtraSearchFields.None
            ? filtered.OrderBy(t => t.HeadwordMatches ? double.MinValue : Sql.Ext.SQLite().Rank(t.SearchRecord))
            : filtered.OrderBy(t => t.HeadwordMatches ? double.MinValue
                : t.CoreMatches ? Sql.Ext.SQLite().Rank(t.SearchRecord)
                : t.DefinitionMatches ? DefinitionTier : ExampleTier);
        var ordered = tiered
            .ThenByDescending(t => t.HeadwordPrefixMatches)
            .ThenByDescending(t => t.HeadwordExactPrefixMatches)
            .ThenByDescending(t => t.HeadwordExactMatches)
            .ThenBy(t => t.Headword.Length)
            .ThenBy(t => t.Headword.CollateUnicode(wsId))
            .ThenBy(t => t.HeadwordMatches
                ? morphTypeTable.Where(mt => mt.Kind == t.Entry.MorphType || mt.Kind == MorphTypeKind.Stem)
                    .OrderBy(mt => mt.Kind == MorphTypeKind.Stem ? 1 : 0) // stem is the fallback, so it should come last
                    .Select(mt => mt.SecondaryOrder).FirstOrDefault()
                : int.MaxValue)
            .ThenBy(t => t.Entry.HomographNumber)
            .ThenBy(t => t.Entry.Id);

        return ordered.Select(t => t.Entry);
    }

    private sealed record FilterProjection(Entry Entry, EntrySearchRecord SearchRecord, string Headword, bool HeadwordMatches, bool HeadwordPrefixMatches, bool HeadwordExactMatches, bool HeadwordExactPrefixMatches, bool CoreMatches = true, bool DefinitionMatches = false);

    // above any bm25 rank (those are negative)
    private const double DefinitionTier = 1;
    private const double ExampleTier = 2;

    // The columns the core search post-filters on. Restricting the MATCH to them keeps trigram hits
    // in Definition/Example/Translation from producing candidate rows the post-filter then throws away.
    internal const string CoreColumnFilter = "{Headword LexemeForm CitationForm Gloss} : ";
    // PROTOTYPE switch for measuring: off = the MATCH of the released code (all columns)
    internal static bool UseCoreColumnFilter = true;
    // PROTOTYPE switch for measuring: off = the index content of the released code
    internal static bool IndexExamples = true;

    private IQueryable<FilterProjection> FilterInternal(IQueryable<Entry> queryable, string query, WritingSystemId wsId, MorphType[] morphTypes, bool matchDiacritics, ExtraSearchFields extraFields = ExtraSearchFields.None)
    {
        var queryWithoutMorphTokens = StripMorphTokens(query, morphTypes);
        if (extraFields != ExtraSearchFields.None)
            return FilterInternalExtra(queryable, query, queryWithoutMorphTokens, wsId, matchDiacritics, extraFields);
        var ftsString = (UseCoreColumnFilter ? CoreColumnFilter : "") + ToFts5LiteralString(query);

        return
            from searchRecord in EntrySearchRecordsTable
            from entry in queryable.InnerJoin(r => r.Id == searchRecord.Id)
            where Sql.Ext.SQLite().Match(searchRecord, ftsString) &&
                (entry.LexemeForm.SearchValue(queryWithoutMorphTokens, matchDiacritics)
                || entry.CitationForm.SearchValue(query, matchDiacritics)
                || entry.Senses.Any(s => s.Gloss.SearchValue(query, matchDiacritics))
                || SqlHelpers.ContainsIgnoreCaseAccents(entry.Headword(wsId), query, matchDiacritics))
            // this does not include morph tokens, which is actually what we want. Morph-tokens should not affect sorting.
            // If the user uses a citation form with morph tokens, then oh well. Not even FLEx strips the morph-tokens before sorting in that case.
            let headword = entry.Headword(wsId)
            let headwordQuery = string.IsNullOrEmpty((Json.Value(entry.CitationForm, ms => ms[wsId]) ?? "").Trim())
                ? queryWithoutMorphTokens : query
            let headwordMatches = SqlHelpers.ContainsIgnoreCaseAccents(headword, headwordQuery, matchDiacritics)
            let headwordPrefixMatches = SqlHelpers.StartsWithIgnoreCaseAccents(headword, headwordQuery, matchDiacritics)
            let headwordExactMatches = SqlHelpers.ContainsIgnoreCaseAccents(headword, headwordQuery, true)
            let headwordExactPrefixMatches = SqlHelpers.StartsWithIgnoreCaseAccents(headword, headwordQuery, true)
            select new FilterProjection(entry, searchRecord, headword, headwordMatches, headwordPrefixMatches, headwordExactMatches, headwordExactPrefixMatches);
    }

    private IQueryable<FilterProjection> FilterInternalExtra(IQueryable<Entry> queryable, string query, string queryWithoutMorphTokens, WritingSystemId wsId, bool matchDiacritics, ExtraSearchFields extraFields)
    {
        var definition = extraFields.HasFlag(ExtraSearchFields.Definition);
        var examples = extraFields.HasFlag(ExtraSearchFields.Examples);
        var extraOnly = extraFields.HasFlag(ExtraSearchFields.ExcludeCoreMatches);
        var columns = (extraOnly ? "" : "Headword LexemeForm CitationForm Gloss") + (definition ? " Definition" : "") + (examples ? " Example Translation" : "");
        var ftsString = $"{{{columns}}} : {ToFts5LiteralString(query)}";
        // An entry can only match a core field if the index has the query in a core column (that is how the core search
        // works too), so the JSON checks of the core fields only need to run for those entries. Without this, a query
        // that is common in examples would run them for every one of its thousands of example-only matches.
        var coreFtsString = CoreColumnFilter + ToFts5LiteralString(query);
        var coreCandidates = EntrySearchRecordsTable.Where(r => Sql.Ext.SQLite().Match(r, coreFtsString)).Select(r => r.Id);

        if (extraOnly)
        {
            // Only the entries the extra fields add: the MATCH never looks at the core columns,
            // and the core checks run only to throw out the (few) entries the core search already returns.
            return
                from searchRecord in EntrySearchRecordsTable
                from entry in queryable.InnerJoin(r => r.Id == searchRecord.Id)
                where Sql.Ext.SQLite().Match(searchRecord, ftsString) &&
                    ((definition && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Definition, query, matchDiacritics))
                    || (examples && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Example, query, matchDiacritics))
                    || (examples && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Translation, query, matchDiacritics)))
                    && !(coreCandidates.Contains(searchRecord.Id) &&
                        (entry.LexemeForm.SearchValue(queryWithoutMorphTokens, matchDiacritics)
                        || entry.CitationForm.SearchValue(query, matchDiacritics)
                        || entry.Senses.Any(s => s.Gloss.SearchValue(query, matchDiacritics))
                        || SqlHelpers.ContainsIgnoreCaseAccents(entry.Headword(wsId), query, matchDiacritics)))
                let definitionMatches = definition && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Definition, query, matchDiacritics)
                let headword = entry.Headword(wsId)
                select new FilterProjection(entry, searchRecord, headword, false, false, false, false, false, definitionMatches);
        }

        return
            from searchRecord in EntrySearchRecordsTable
            from entry in queryable.InnerJoin(r => r.Id == searchRecord.Id)
            where Sql.Ext.SQLite().Match(searchRecord, ftsString) &&
                ((coreCandidates.Contains(searchRecord.Id) &&
                    (entry.LexemeForm.SearchValue(queryWithoutMorphTokens, matchDiacritics)
                    || entry.CitationForm.SearchValue(query, matchDiacritics)
                    || entry.Senses.Any(s => s.Gloss.SearchValue(query, matchDiacritics))
                    || SqlHelpers.ContainsIgnoreCaseAccents(entry.Headword(wsId), query, matchDiacritics)))
                // the extra fields are post-filtered on the search record itself: no joins to Sense/ExampleSentence, no JSON parsing
                || (definition && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Definition, query, matchDiacritics))
                || (examples && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Example, query, matchDiacritics))
                || (examples && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Translation, query, matchDiacritics)))
            // (a let before the MATCH would push it into a subquery, which linq2db can't build)
            let coreMatches = coreCandidates.Contains(searchRecord.Id) &&
                (entry.LexemeForm.SearchValue(queryWithoutMorphTokens, matchDiacritics)
                || entry.CitationForm.SearchValue(query, matchDiacritics)
                || entry.Senses.Any(s => s.Gloss.SearchValue(query, matchDiacritics))
                || SqlHelpers.ContainsIgnoreCaseAccents(entry.Headword(wsId), query, matchDiacritics))
            let definitionMatches = definition && SqlHelpers.ContainsIgnoreCaseAccents(searchRecord.Definition, query, matchDiacritics)
            let headword = entry.Headword(wsId)
            let headwordQuery = string.IsNullOrEmpty((Json.Value(entry.CitationForm, ms => ms[wsId]) ?? "").Trim())
                ? queryWithoutMorphTokens : query
            let headwordMatches = SqlHelpers.ContainsIgnoreCaseAccents(headword, headwordQuery, matchDiacritics)
            let headwordPrefixMatches = SqlHelpers.StartsWithIgnoreCaseAccents(headword, headwordQuery, matchDiacritics)
            let headwordExactMatches = SqlHelpers.ContainsIgnoreCaseAccents(headword, headwordQuery, true)
            let headwordExactPrefixMatches = SqlHelpers.StartsWithIgnoreCaseAccents(headword, headwordQuery, true)
            select new FilterProjection(entry, searchRecord, headword, headwordMatches, headwordPrefixMatches, headwordExactMatches, headwordExactPrefixMatches, coreMatches, definitionMatches);
    }

    private static string StripMorphTokens(string input, MorphType[] morphTypes)
    {
        if (string.IsNullOrEmpty(input)) return input;

        var bestMatchScore = 0;
        MorphType? bestMorphTypeMatch = null;

        foreach (var morphType in morphTypes)
        {
            var currMatchScore = 0;
            var matchesPrefix = !string.IsNullOrWhiteSpace(morphType.Prefix) && input.StartsWith(morphType.Prefix);
            var matchesPostfix = !string.IsNullOrWhiteSpace(morphType.Postfix) && input.EndsWith(morphType.Postfix)
                && (!matchesPrefix || input.Length >= morphType.Prefix!.Length + morphType.Postfix.Length);

            if (matchesPrefix)
                currMatchScore += 2; // prefer leading tokens
            if (matchesPostfix)
                currMatchScore += 1;

            if (currMatchScore > bestMatchScore)
            {
                bestMorphTypeMatch = morphType;
                bestMatchScore = currMatchScore;
            }
        }

        if (bestMorphTypeMatch is not null)
        {
            var result = input;
            if (!string.IsNullOrWhiteSpace(bestMorphTypeMatch.Prefix) && result.StartsWith(bestMorphTypeMatch.Prefix))
                result = result[bestMorphTypeMatch.Prefix.Length..];
            if (!string.IsNullOrWhiteSpace(bestMorphTypeMatch.Postfix) && result.EndsWith(bestMorphTypeMatch.Postfix))
                result = result[..^bestMorphTypeMatch.Postfix.Length];
            return result;
        }

        return input;
    }

    private static string ToFts5LiteralString(string query)
    {
        // https://sqlite.org/fts5.html#fts5_strings
        // - escape double quotes by doubling them
        // - wrap the entire query in quotes
        return $"\"{query.Replace("\"", "\"\"")}\"";
    }

    // the fts tokenizer drops combining diacritics, so they don't count toward its 3 char trigram minimum
    public bool ValidSearchTerm(string query) => SearchQuery.SupportsExtraFields(query);

    public static string? Best(MultiString ms, WritingSystem[] wss, WritingSystemType type)
    {
        return wss.Where(ws => ws.Type == type)
            .Select(ws => ms.Values.TryGetValue(ws.WsId, out var value) ? value : null)
            .FirstOrDefault(v => v is not null);
    }

    public static string? Best(RichMultiString ms, WritingSystem[] wss, WritingSystemType type)
    {
        return wss.Where(ws => ws.Type == type)
            .Select(ws => ms.TryGetValue(ws.WsId, out var value) ? value : null)
            .FirstOrDefault(v => v is not null)?.GetPlainText();
    }

    public static string LexemeForm(WritingSystem[] wss, Entry entry)
    {
        return string.Join(" ",
            wss.Where(ws => ws.Type == WritingSystemType.Vernacular && !ws.IsAudio)
                .Select(ws => entry.LexemeForm[ws.WsId])
                .Where(h => !string.IsNullOrEmpty(h)));
    }

    public static string CitationForm(WritingSystem[] wss, Entry entry)
    {
        return string.Join(" ",
            wss.Where(ws => ws.Type == WritingSystemType.Vernacular && !ws.IsAudio)
                .Select(ws => entry.CitationForm[ws.WsId])
                .Where(h => !string.IsNullOrEmpty(h)));
    }

    public static string Gloss(WritingSystem[] wss, Entry entry)
    {
        return string.Join(" ",
            entry.Senses.SelectMany(s => JoinAll(s.Gloss, wss, WritingSystemType.Analysis))
                .Where(d => !string.IsNullOrEmpty(d)));
    }

    /// <summary>
    /// PROTOTYPE: separates the values in the columns that are post-filtered on the search record (Definition, Example, Translation),
    /// so a query can't match across two values. A search box can't produce a newline, and unlike most
    /// control characters it is not ignorable in the ICU comparison "contains" uses.
    /// </summary>
    public const string ValueSeparator = "\n";

    public static string Example(Entry entry)
    {
        return string.Join(ValueSeparator,
            entry.Senses.SelectMany(s => s.ExampleSentences)
                .SelectMany(e => e.Sentence.Where(kv => !kv.Key.IsAudio).Select(kv => kv.Value.GetPlainText()))
                .Where(text => !string.IsNullOrEmpty(text)));
    }

    public static string Translation(Entry entry)
    {
        return string.Join(ValueSeparator,
            entry.Senses.SelectMany(s => s.ExampleSentences).SelectMany(e => e.Translations)
                .SelectMany(t => t.Text.Where(kv => !kv.Key.IsAudio).Select(kv => kv.Value.GetPlainText()))
                .Where(text => !string.IsNullOrEmpty(text)));
    }

    public static string Definition(WritingSystem[] wss, Entry entry)
    {
        return string.Join(ValueSeparator,
            entry.Senses.SelectMany(s => JoinAll(s.Definition, wss, WritingSystemType.Analysis))
                .Where(rt => !rt.IsEmpty)
                .Select(rt => rt.GetPlainText()));
    }

    private static IEnumerable<string> JoinAll(MultiString ms, WritingSystem[] wss, WritingSystemType type)
    {
        return wss.Where(ws => ws.Type == type && !ws.IsAudio)
            .Select(ws => ms.Values.TryGetValue(ws.WsId, out var value) ? value : null)
            .OfType<string>()
            .Where(v => v.Length > 0);
    }

    private static IEnumerable<RichString> JoinAll(RichMultiString ms, WritingSystem[] wss, WritingSystemType type)
    {
        return wss.Where(ws => ws.Type == type && !ws.IsAudio)
            .Select(ws => ms.TryGetValue(ws.WsId, out var value) ? value : null)
            .OfType<RichString>();
    }

    public async Task UpdateEntrySearchTable(Guid entryId)
    {
        var entry = await dbContext.GetTable<Entry>()
            .LoadWith(e => e.Senses).ThenLoad(s => s.ExampleSentences)
            .AsQueryable()
            .FirstOrDefaultAsync(e => e.Id == entryId);
        if (entry is not null)
        {
            await UpdateEntrySearchTable(entry);
        }
        else
        {
            logger.LogWarning("Entry {EntryId} not found in database.", entryId);
        }
    }

    public async Task UpdateEntrySearchTable(Entry entry)
    {
        var writingSystems = await dbContext.WritingSystemsOrdered.ToArrayAsync();
        var morphTypeLookup = await dbContext.MorphTypes.ToDictionaryAsync(m => m.Kind);
        var record = ToEntrySearchRecord(entry, writingSystems, morphTypeLookup);
        await InsertOrUpdateEntrySearchRecord(record, EntrySearchRecordsTable);
    }

    private static async Task InsertOrUpdateEntrySearchRecord(EntrySearchRecord record, ITable<EntrySearchRecord> table)
    {
        // EntrySearchRecord is an FTS5 virtual table; SQLite rejects UPSERT (ON CONFLICT) on
        // virtual tables, so linq2db v6's InsertOrUpdateAsync — which emits ON CONFLICT — fails.
        // v5 fell back to a two-statement UPDATE+INSERT because the provider opted out of upsert
        // (https://github.com/linq2db/linq2db/blob/v5.4.1/Source/LinqToDB/Linq/QueryRunner.InsertOrReplace.cs#L251-L298);
        // for FTS5 a clean DELETE+INSERT is simpler than emulating the UPDATE-first behavior.
        await table.DeleteAsync(e => e.Id == record.Id);
        await table.InsertAsync(() => new EntrySearchRecord()
        {
            Id = record.Id,
            Headword = record.Headword,
            LexemeForm = record.LexemeForm,
            CitationForm = record.CitationForm,
            Definition = record.Definition,
            Gloss = record.Gloss,
            Example = record.Example,
            Translation = record.Translation,
        });
    }

    public async Task UpdateEntrySearchTable(IEnumerable<Entry> entries)
    {
        await UpdateEntrySearchTable(entries, [], [], dbContext);
    }

    public static async Task UpdateEntrySearchTable(IEnumerable<Entry> entries,
        IEnumerable<Guid> removed,
        IEnumerable<WritingSystem> newWritingSystems,
        LcmCrdtDbContext dbContext)
    {
        WritingSystem[] writingSystems =
        [
            ..dbContext.WritingSystems,
            ..newWritingSystems
        ];
        Array.Sort(writingSystems, (ws1, ws2) =>
        {
            var orderComparison = ws1.Order.CompareTo(ws2.Order);
            if (orderComparison != 0) return orderComparison;
            return ws1.Id.CompareTo(ws2.Id);
        });
        var entrySearchRecordsTable = dbContext.GetTable<EntrySearchRecord>();
        var morphTypeLookup = await dbContext.MorphTypes.ToDictionaryAsync(m => m.Kind);
        var searchRecords = entries.Select(entry => ToEntrySearchRecord(entry, writingSystems, morphTypeLookup));
        foreach (var entrySearchRecord in searchRecords)
        {
            //can't use bulk copy here because that creates duplicate rows
            await InsertOrUpdateEntrySearchRecord(entrySearchRecord, entrySearchRecordsTable);
        }

        await entrySearchRecordsTable
            .Where(e => removed.Contains(e.Id))
            .DeleteAsync();
    }

    public Task RegenerateEntrySearchTable()
    {
        return RegenerateEntrySearchTable(dbContext);
    }

    public static async Task RegenerateEntrySearchTable(LcmCrdtDbContext dbContext)
    {
        // SQLite doesn't allow nested transactions, so check if we're already in one before opening a new transaction
        await using var transaction = dbContext.Database.CurrentTransaction is null ? await dbContext.Database.BeginTransactionAsync() : null;
        var entrySearchRecordsTable = dbContext.GetTable<EntrySearchRecord>();
        await entrySearchRecordsTable.TruncateAsync();

        var writingSystems = await dbContext.WritingSystemsOrdered.ToArrayAsync();
        var morphTypeLookup = await dbContext.MorphTypes.ToDictionaryAsync(m => m.Kind);
        await entrySearchRecordsTable
            .BulkCopyAsync(dbContext.Set<Entry>()
                .LoadWith(e => e.Senses).ThenLoad(s => s.ExampleSentences)
                .AsQueryable()
                .Select(entry => ToEntrySearchRecord(entry, writingSystems, morphTypeLookup))
                .AsAsyncEnumerable());
        if (transaction is not null) await transaction.CommitAsync();
    }

    public async Task RegenerateIfMissing()
    {
        if (await HasMissingEntries())
        {
            logger.LogWarning("Regenerating entry search table because it is missing entries. This may take a while.");
            await RegenerateEntrySearchTable();
        }
    }

    private async Task<bool> HasMissingEntries()
    {
        //not using a query to check Ids because the Id on the search table isn't indexed so it will be slow
        return await EntrySearchRecordsTable.CountAsync() != await dbContext.Set<Entry>().CountAsync();
    }

    private static EntrySearchRecord ToEntrySearchRecord(Entry entry, WritingSystem[] writingSystems,
        IReadOnlyDictionary<MorphTypeKind, MorphType> morphTypeLookup)
    {
        // Include headwords (with morph tokens) for ALL vernacular writing systems (space-separated).
        // This ensures FTS matches across all WS, including morph-token-decorated forms.
        var headwords = EntryQueryHelpers.ComputeHeadwords(entry, morphTypeLookup);
        var headword = string.Join(" ",
            writingSystems.Where(ws => ws.Type == WritingSystemType.Vernacular && !ws.IsAudio)
                .Select(ws => headwords[ws.WsId])
                .Where(h => !string.IsNullOrEmpty(h)));

        return new EntrySearchRecord()
        {
            Id = entry.Id,
            Headword = headword,
            LexemeForm = LexemeForm(writingSystems, entry),
            CitationForm = CitationForm(writingSystems, entry),
            Definition = Definition(writingSystems, entry),
            Gloss = Gloss(writingSystems, entry),
            Example = IndexExamples ? Example(entry) : "",
            Translation = IndexExamples ? Translation(entry) : ""
        };
    }

    public IAsyncEnumerable<EntrySearchRecord> Search(string query)
    {
        // (Currently only used by tests)
        // This method is for advanced queries with FTS5 syntax (wildcards, operators, etc.).
        // So, we don't use ToFts5LiteralString.
        return EntrySearchRecords
            .ToLinqToDB()
            .Where(e => Sql.Ext.SQLite().Match(e, query))
            .OrderBy(e => Sql.Ext.SQLite().Rank(e))
            .AsAsyncEnumerable();
    }

    public async Task RemoveSearchRecord(Guid entryId)
    {
        await EntrySearchRecordsTable.DeleteAsync(e => e.Id == entryId);
    }

    public async ValueTask DisposeAsync()
    {
        if (disposeOfDbContext)
            await dbContext.DisposeAsync();
    }

    public void Dispose()
    {
        if (disposeOfDbContext)
            dbContext.Dispose();
    }
}
