using System.Diagnostics;
using System.Globalization;
using System.Text;
using LcmCrdt.Changes;
using LcmCrdt.FullTextSearch;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MiniLcm.Tests.SearchBench;
using Bogus;
using Xunit.Abstractions;

namespace LcmCrdt.Tests.SearchBench;

/// <summary>
/// PROTOTYPE measurement harness for docs/dev/search-more-fields-proposal.md. Not a test: it only runs when
/// SEARCH_BENCH_ENTRIES is set, and writes a CSV to SEARCH_BENCH_OUT.
/// Compiles with and without SEARCH_PROTO, so the same file measures the unmodified code as the baseline.
///
///   SEARCH_BENCH_ENTRIES=50000 SEARCH_BENCH_OUT=/tmp/out.csv SEARCH_BENCH_LABEL=proto \
///     dotnet test backend/FwLite/LcmCrdt.Tests/LcmCrdt.Tests.csproj -c Release --filter FullyQualifiedName~SearchFieldsBenchmark
/// </summary>
[Collection("Performance")]
public class SearchFieldsBenchmark(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly int EntryCount = int.TryParse(Environment.GetEnvironmentVariable("SEARCH_BENCH_ENTRIES"), out var n) ? n : 0;
    private static readonly string Label = Environment.GetEnvironmentVariable("SEARCH_BENCH_LABEL") ?? "run";
    private static readonly string? OutFile = Environment.GetEnvironmentVariable("SEARCH_BENCH_OUT");
    private const int Iterations = 11;
    private const int PageSize = 50; // the viewer's EntryLoaderService batch size

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"search-bench-{Guid.NewGuid():N}");
    private ServiceProvider _root = null!;
    private AsyncServiceScope _scope;
    private LcmCrdtDbContext _db = null!;
    private CrdtMiniLcmApi _api = null!;
    private SearchBenchData _data = null!;
    private readonly StringBuilder _csv = new();

    public async Task InitializeAsync()
    {
        if (EntryCount == 0) return;
        Directory.CreateDirectory(_dir);
        _root = new ServiceCollection()
            .AddTestLcmCrdtClient()
            .Configure<LcmCrdtConfig>(config => config.ProjectPath = _dir)
            .AddLogging(builder => builder.SetMinimumLevel(LogLevel.Error)
                .AddProvider(_sqlLog).AddFilter<SqlLog>("LinqToDB", LogLevel.Trace))
            .BuildServiceProvider();
        _scope = _root.CreateAsyncScope();
        var services = _scope.ServiceProvider;
        //a real file, like the app (the usual test fixture is an in-memory shared-cache db)
        var project = await services.GetRequiredService<CrdtProjectsService>()
            .CreateProject(new("Search Bench", "search-bench", DbPath: Path.Combine(_dir, "search-bench.sqlite")));
        await services.GetRequiredService<CurrentProjectService>().SetupProjectContext(project);
        _db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
        _api = (CrdtMiniLcmApi)services.GetRequiredService<IMiniLcmApi>();
        await services.GetRequiredService<DataModel>().AddChanges(project.Data!.ClientId,
            [.. CanonicalMorphTypes.All.Values.Select(mt => new CreateMorphTypeChange(mt))]);
        foreach (var (wsId, type) in new[]
                 {
                     (SearchBenchData.Vern, WritingSystemType.Vernacular), (SearchBenchData.VernIpa, WritingSystemType.Vernacular),
                     (SearchBenchData.En, WritingSystemType.Analysis), (SearchBenchData.Pt, WritingSystemType.Analysis)
                 })
        {
            await _api.CreateWritingSystem(new WritingSystem { Id = Guid.NewGuid(), WsId = wsId, Name = wsId, Abbreviation = wsId, Font = "Arial", Type = type });
        }
    }

    public async Task DisposeAsync()
    {
        if (EntryCount == 0) return;
        await _db.DisposeAsync();
        await _scope.DisposeAsync();
        await _root.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private EntrySearchService SearchService() =>
        _scope.ServiceProvider.GetRequiredService<EntrySearchServiceFactory>().CreateSearchService(_db);

    private bool _discard;

    private void Row(string config, string metric, string query, string sort, double value, double p95 = double.NaN, long results = -1)
    {
        if (_discard) return;
        var line = string.Create(CultureInfo.InvariantCulture, $"{Label},{EntryCount},\"{config}\",{metric},\"{query}\",{sort},{value:F2},{p95:F2},{results}");
        _csv.AppendLine(line);
        output.WriteLine(line);
    }

    private static (double median, double p95) Stats(List<double> ms)
    {
        ms.Sort();
        return (ms[ms.Count / 2], ms[(int)Math.Ceiling(ms.Count * 0.95) - 1]);
    }

    private static async Task<(double median, double p95)> Time(Func<Task> action, int iterations = Iterations)
    {
        await action(); // warmup: linq2db compiles each new query shape on first use
        await action();
        var ms = new List<double>(iterations);
        for (var i = 0; i < iterations; i++)
        {
            var start = Stopwatch.GetTimestamp();
            await action();
            ms.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        return Stats(ms);
    }

    //the FTS table is stored in shadow tables: _data holds the trigram index, _content the indexed text.
    //(dbstat isn't compiled into the bundled SQLite, so this sums the payload instead of counting pages)
    private async Task<long> Bytes(string sql)
    {
        await using var connection = new SqliteConnection(_db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? 0 : Convert.ToInt64(result);
    }

    private async Task Regenerate(string config)
    {
        var service = SearchService();
        if (!_regenerateWarm)
        {
            //the first run pays for JIT and query compilation
            await service.RegenerateEntrySearchTable();
            _regenerateWarm = true;
        }
        var start = Stopwatch.GetTimestamp();
        await service.RegenerateEntrySearchTable();
        Row(config, "regenerate_ms", "", "", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        //fts5 merges segments in the background of later writes; 'optimize' gives a stable size to compare
        await _db.Database.ExecuteSqlRawAsync("INSERT INTO EntrySearchRecord(EntrySearchRecord) VALUES('optimize')");
        Row(config, "fts_index_mb", "", "", await Bytes("select sum(length(block)) from EntrySearchRecord_data") / 1024d / 1024d);
        await _db.Database.ExecuteSqlRawAsync("VACUUM");
        Row(config, "db_file_mb", "", "", new FileInfo(Path.Combine(_dir, "search-bench.sqlite")).Length / 1024d / 1024d);
        //what the interceptor does for each changed entry: load it, delete its row, insert the new one
        var ids = new Randomizer(7).ListItems(_data.Entries, 200).Select(e => e.Id).ToArray();
        var updateMs = new List<double>();
        foreach (var id in ids)
        {
            var updateStart = Stopwatch.GetTimestamp();
            await service.UpdateEntrySearchTable(id);
            updateMs.Add(Stopwatch.GetElapsedTime(updateStart).TotalMilliseconds);
        }
        var (updateMedian, updateP95) = Stats(updateMs[20..]);
        Row(config, "fts_update_entry_ms", "", "", updateMedian, updateP95);
        Row(config, "fts_content_mb", "", "", await Bytes("select sum(length(c0)+length(c1)+length(c2)+length(c3)+length(c4)+length(c5)) from EntrySearchRecord_content") / 1024d / 1024d
#if SEARCH_PROTO
            + await Bytes("select sum(length(c6)+length(c7)) from EntrySearchRecord_content") / 1024d / 1024d
#endif
        );
    }

    private bool _regenerateWarm;
    private readonly SqlLog _sqlLog = new();

    //captures the SQL linq2db generates, when switched on
    private sealed class SqlLog : ILoggerProvider, ILogger
    {
        public bool Enabled;
        public readonly List<string> Messages = [];
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => Enabled;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (Enabled) Messages.Add(formatter(state, exception));
        }
    }

    /// <summary>
    /// Exploration aid: SEARCH_BENCH_EXPLORE names a file of SQL statements separated by lines of "---"
    /// (first line of each: a "-- name" comment); each runs against the generated data with @q = SEARCH_BENCH_QUERY.
    /// Also dumps the SQL of the API's own search for that query to SEARCH_BENCH_EXPLORE + ".generated.sql".
    /// </summary>
    [Fact]
    public async Task Explore()
    {
        var file = Environment.GetEnvironmentVariable("SEARCH_BENCH_EXPLORE");
        if (EntryCount == 0 || file is null) return;
        _data = new SearchBenchData(EntryCount);
        await using (var linq2db = _db.CreateLinqToDBContext())
        {
            await linq2db.GetTable<Entry>().BulkCopyAsync(_data.Entries);
            await linq2db.GetTable<Sense>().BulkCopyAsync(_data.Senses);
            await linq2db.GetTable<ExampleSentence>().BulkCopyAsync(_data.Examples);
        }
        await SearchService().RegenerateEntrySearchTable();
        var common = _data.VernByFrequency.Take(20).First(w => w.Length >= 5);
        var q = Environment.GetEnvironmentVariable("SEARCH_BENCH_QUERY") is { Length: > 0 } text ? text : common;
        output.WriteLine($"query: {q}");

#if SEARCH_PROTO
        var options = new QueryOptions(new SortOptions(SortField.SearchRelevance, SearchBenchData.Vern), Count: PageSize) { SearchFields = ExtraSearchFields.All };
        await _api.SearchEntries(q, options).ToArrayAsync();
        _sqlLog.Enabled = true;
        await _api.SearchEntries(q, options).ToArrayAsync();
        await _api.CountEntries(q, options);
        await _api.SearchEntries(q, options with { SearchFields = ExtraSearchFields.None }).ToArrayAsync();
        _sqlLog.Enabled = false;
        await File.WriteAllTextAsync(file + ".generated.sql", string.Join("\n\n=====\n\n", _sqlLog.Messages));
#endif

        await using var connection = (SqliteConnection)_db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync();
        foreach (var statement in (await File.ReadAllTextAsync(file)).Split("\n---\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = statement.Split('\n')[0];
            var rows = 0L;
            try
            {
                var (median, p95) = await Time(async () =>
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = statement;
                    command.Parameters.AddWithValue("@q", q);
                    command.Parameters.AddWithValue("@fts", $"\"{q.Replace("\"", "\"\"")}\"");
                    await using var reader = await command.ExecuteReaderAsync();
                    rows = 0;
                    while (await reader.ReadAsync()) rows++;
                }, 7);
                output.WriteLine($"{median,8:F2} ms (p95 {p95:F2}) rows={rows}  {name}");
            }
            catch (Exception e)
            {
                output.WriteLine($"FAILED {name}: {e.Message}");
            }
        }
    }

    private record Query(string Name, string Text, bool MatchDiacritics = false);

    private async Task MeasureQueries(string config, IEnumerable<Query> queries, Func<QueryOptions, QueryOptions>? configure = null, string? gridify = null)
    {
        foreach (var query in queries)
        {
            foreach (var sort in new[] { SortField.SearchRelevance, SortField.Headword })
            {
                var options = new QueryOptions(new SortOptions(sort, SearchBenchData.Vern), Count: PageSize, MatchDiacritics: query.MatchDiacritics,
                    Filter: gridify is null ? null : new() { GridifyFilter = gridify.Replace("{q}", query.Text) });
                if (configure is not null) options = configure(options);
                //with a field filter the search box is empty: the filter does the matching
                var text = gridify is null ? query.Text : null;
                var count = 0;
                var (countMs, countP95) = await Time(async () => count = await _api.CountEntries(text, options));
                if (sort == SortField.SearchRelevance) Row(config, "count_ms", query.Name, "", countMs, countP95, count);
                var (pageMs, pageP95) = await Time(async () => await _api.SearchEntries(text ?? "", options).ToArrayAsync());
                Row(config, "page_ms", query.Name, sort.ToString(), pageMs, pageP95, count);
            }
        }
    }

#if SEARCH_PROTO
    /// <summary>
    /// How long the core query (count + first page, issued together through Task.Run like MiniLcmJsInvokable does)
    /// takes when the second section's queries are already running, against the same query on an idle database.
    /// </summary>
    private async Task MeasureConcurrency(string common, string mid, string mode)
    {
        var runs = int.TryParse(Environment.GetEnvironmentVariable("SEARCH_BENCH_RUNS"), out var r) ? r : 40;
        MiniLcm.BackgroundQueryGate.Enabled = mode == "on";
        Row("concurrency", "journal_mode:" + await Scalar("PRAGMA journal_mode"), "", "", 0);
        Row("concurrency", "processors", "", "", Environment.ProcessorCount);
        var relevance = new QueryOptions(new SortOptions(SortField.SearchRelevance, SearchBenchData.Vern), Count: PageSize);
        var otherFields = relevance with { SearchFields = ExtraSearchFields.AllOnly };
        Task Core(string q) => Task.WhenAll(
            Task.Run(() => _api.CountEntries(q, relevance)),
            Task.Run(async () => await _api.SearchEntries(q, relevance).ToArrayAsync()));
        //what the second section's loader sends on a reset: its count and its first page
        Task[] Heavy(string q) =>
        [
            Task.Run(() => _api.CountEntries(q, otherFields)),
            Task.Run(async () => await _api.SearchEntries(q, otherFields).ToArrayAsync()),
        ];
        Task[] CappedCount(string q) => [Task.Run(() => _api.CountEntries(q, otherFields with { CountLimit = 101 }))];
        async Task Settle(IEnumerable<Task> tasks)
        {
            foreach (var task in tasks)
            {
                try { await task; }
                catch (OperationCanceledException) { }
            }
        }
        //warm up every query shape, and the pool's connections
        for (var i = 0; i < 3; i++)
        {
            await Core(mid);
            await Core(mid[..3]);
            await Settle([.. Heavy(common), .. Heavy(common), .. CappedCount(common), .. Heavy("the")]);
        }


        (string Name, Func<Task[]>? Start)[] loads =
        [
            ("idle", null),
            //the same pause as the rows below, with nothing started: the baseline they compare against
            ("idle, after the pause", () => []),
            ("capped count running", () => CappedCount(common)),
            ("section 2 count + page running (most-used word)", () => Heavy(common)),
            ("section 2 count + page running (the)", () => Heavy("the")),
            ("4 stale section 2 loads running", () => [.. Heavy(common), .. Heavy("the"), .. Heavy(common), .. Heavy("the")]),
            ("8 stale section 2 loads running", () => [.. Enumerable.Range(0, 8).SelectMany(i => Heavy(i % 2 == 0 ? common : "the"))]),
        ];
        (string Name, Func<Task> Run)[] coreQueries =
        [
            ("headword, medium use", () => Core(mid)),
            ("headword prefix (3 chars)", () => Core(mid[..3])),
            //the cheapest foreground read there is: how long the background queries take to stop, with nothing competing
            ("get one entry by id", () => Task.Run(() => _api.GetEntry(Guid.NewGuid()))),
        ];
        var few = Environment.GetEnvironmentVariable("SEARCH_BENCH_FEW") == "1";
        if (few) loads = [.. loads.Take(4), loads[5]];
        foreach (var (coreName, coreRun) in coreQueries)
        {
            foreach (var (loadName, start) in loads)
            {
                foreach (var delay in start is null ? new[] { 0 } : few ? [10, 50] : [10, 25, 50])
                {
                    var ms = new List<double>(runs);
                    var heavyMs = new List<double>(runs);
                    var canceled = 0;
                    for (var i = 0; i < runs; i++)
                    {
                        var heavy = start?.Invoke() ?? [];
                        if (delay > 0) await Task.Delay(delay);
                        var stillRunning = heavy.Count(t => !t.IsCompleted);
                        var begin = Stopwatch.GetTimestamp();
                        var stopped = Task.Run(async () =>
                        {
                            await Settle(heavy);
                            return Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                        });
                        await coreRun();
                        ms.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                        heavyMs.Add(await stopped);
                        canceled += heavy.Count(t => t.IsCanceled || t.IsFaulted);
                        if (start is not null && stillRunning == 0 && i == 0) output.WriteLine($"note: '{loadName}' had finished before the core query at {delay} ms");
                    }
                    ms.Sort();
                    heavyMs.Sort();
                    Row($"gate={mode}; {loadName}", $"core_ms_after_{delay}ms", coreName, "", ms[ms.Count / 2], ms[^1], canceled);
                    Row($"gate={mode}; {loadName}", $"core_p95_ms_after_{delay}ms", coreName, "", ms[(int)Math.Ceiling(ms.Count * 0.95) - 1], ms[^1], canceled);
                    Row($"gate={mode}; {loadName}", $"load_ended_ms_after_core_issued_{delay}ms", coreName, "", heavyMs[heavyMs.Count / 2], heavyMs[^1], canceled);
                }
            }
        }
    }

    private async Task<string> Scalar(string sql)
    {
        await using var connection = new SqliteConnection(_db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) ?? "";
    }
#endif

    [Fact]
    public async Task Measure()
    {
        if (EntryCount == 0) return;

        var generate = Stopwatch.GetTimestamp();
        _data = new SearchBenchData(EntryCount);
        await using (var linq2db = _db.CreateLinqToDBContext())
        {
            await linq2db.GetTable<Entry>().BulkCopyAsync(_data.Entries);
            await linq2db.GetTable<Sense>().BulkCopyAsync(_data.Senses);
            await linq2db.GetTable<ExampleSentence>().BulkCopyAsync(_data.Examples);
        }
        output.WriteLine($"generated and inserted in {Stopwatch.GetElapsedTime(generate)}");
        Row("data", "entries", "", "", _data.Entries.Count);
        Row("data", "senses", "", "", _data.Senses.Count);
        Row("data", "examples", "", "", _data.Examples.Count);
        Row("data", "examples_with_translation", "", "", _data.Examples.Count(e => e.Translations.Count > 0));

        //a word that many example sentences use, one that few use, and one in the middle
        if (Environment.GetEnvironmentVariable("SEARCH_BENCH_ONLY") == "writes")
        {
            await SearchService().RegenerateEntrySearchTable();
            //the first use of a query shape pays for linq2db building it: once per process and shape
            var word = _data.VernByFrequency.Skip(300).First(w => w.Length >= 6);
            var relevance = new QueryOptions(new SortOptions(SortField.SearchRelevance, SearchBenchData.Vern), Count: PageSize);
            async Task First(string name, Func<Task> action)
            {
                var start = Stopwatch.GetTimestamp();
                await action();
                Row("cold", name, "", "", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            await First("first_core_search_ms", async () => await _api.SearchEntries(word, relevance).ToArrayAsync());
            await First("second_core_search_ms", async () => await _api.SearchEntries(word, relevance).ToArrayAsync());
#if SEARCH_PROTO
            var extra = relevance with { SearchFields = ExtraSearchFields.All };
            await First("first_extra_search_ms", async () => await _api.SearchEntries(word, extra).ToArrayAsync());
            await First("second_extra_search_ms", async () => await _api.SearchEntries(word, extra).ToArrayAsync());
            await First("first_extra_count_ms", async () => await _api.CountEntries(word, extra));
#endif
            await MeasureWrites();
            if (OutFile is not null) await File.AppendAllTextAsync(OutFile, _csv.ToString());
            return;
        }

        var common = _data.VernByFrequency.Take(20).First(w => w.Length >= 5);
        var mid = _data.VernByFrequency.Skip(300).First(w => w.Length >= 6);
        var rare = _data.VernByFrequency.Reverse().First(w => w.Length >= 6);
        var withDiacritic = _data.VernWords.First(w => w.Length >= 6 && w.Any(c => c > 127));
        var stripped = new string([.. withDiacritic.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)]);
        Query[] shortQueries = [new("1 char (a)", "a"), new("2 chars vernacular (ka)", "ka"), new("2 chars analysis (th)", "th")];
        Query[] ftsQueries =
        [
            new("headword, used in many examples", common),
            new("headword, medium use", mid),
            new("headword, rarely used", rare),
            new("headword prefix (3 chars)", mid[..3]),
            new("headword without its diacritics", stripped),
            new("headword, match diacritics", withDiacritic, MatchDiacritics: true),
            new("gloss word, common", _data.EnWords[60]),
            new("gloss word, rare", _data.EnWords[4000]),
            new("function word (the)", "the"),
            new("function word (with)", "with"),
            new("phrase (of the)", "of the"),
            new("no match (zzqxj)", "zzqxj"),
            new("no match, trigrams exist (kandetheof)", "kandetheof"),
        ];
        foreach (var q in ftsQueries) output.WriteLine($"query '{q.Name}' = '{q.Text}'");

#if SEARCH_PROTO
        if (Environment.GetEnvironmentVariable("SEARCH_BENCH_ONLY") == "concurrency")
        {
            await Regenerate("examples indexed");
            foreach (var gate in (Environment.GetEnvironmentVariable("SEARCH_BENCH_GATE") ?? "off,on").Split(','))
                await MeasureConcurrency(common, mid, gate);
            if (OutFile is not null) await File.AppendAllTextAsync(OutFile, _csv.ToString());
            return;
        }
        if (Environment.GetEnvironmentVariable("SEARCH_BENCH_ONLY") == "sections")
        {
            //the two-section design: the core query, and a second query for what the extra fields add
            await Regenerate("examples indexed");
            _discard = true;
            await MeasureQueries("warm-up", [.. shortQueries, .. ftsQueries]);
            await MeasureQueries("warm-up", ftsQueries, o => o with { SearchFields = ExtraSearchFields.AllOnly });
            _discard = false;
            if (Environment.GetEnvironmentVariable("SEARCH_BENCH_CAPPED") == "1") { shortQueries = []; }
            await MeasureQueries("core section", [.. shortQueries, .. ftsQueries]);
            await MeasureQueries("extra section (extra-only query)", [.. shortQueries, .. ftsQueries], o => o with { SearchFields = ExtraSearchFields.AllOnly });
            await MeasureQueries("union query", ftsQueries, o => o with { SearchFields = ExtraSearchFields.All });
            foreach (var (name, limit) in new[] { ("capped count 101", 101), ("exists (limit 1)", 1) })
            {
                foreach (var query in ftsQueries)
                {
                    var options = new FilterQueryOptions(MatchDiacritics: query.MatchDiacritics) { SearchFields = ExtraSearchFields.AllOnly, CountLimit = limit };
                    var count = 0;
                    var (ms, p95) = await Time(async () => count = await _api.CountEntries(query.Text, options));
                    Row(name, "count_ms", query.Name, "", ms, p95, count);
                }
            }
            if (OutFile is not null) await File.AppendAllTextAsync(OutFile, _csv.ToString());
            return;
        }
#endif
#if SEARCH_PROTO
        //1. the released behaviour, emulated: examples not indexed, MATCH over all columns
        EntrySearchService.IndexExamples = false;
        EntrySearchService.UseCoreColumnFilter = false;
        await Regenerate("released (emulated)");
        //a throwaway pass first, so the first configuration isn't the one that pays for JIT tiering
        _discard = true;
        await MeasureQueries("warm-up", [.. shortQueries, .. ftsQueries]);
        _discard = false;
        await MeasureQueries("released (emulated)", [.. shortQueries, .. ftsQueries]);
        //2. the column filter alone, on the released index
        EntrySearchService.UseCoreColumnFilter = true;
        await MeasureQueries("released index + column filter", ftsQueries);

        //3. examples indexed
        EntrySearchService.IndexExamples = true;
        await Regenerate("examples indexed");
        EntrySearchService.UseCoreColumnFilter = false;
        await MeasureQueries("examples indexed, core search, no column filter", ftsQueries);
        EntrySearchService.UseCoreColumnFilter = true;
        await MeasureQueries("examples indexed, core search", [.. shortQueries, .. ftsQueries]);
        await MeasureQueries("examples indexed, + definition", ftsQueries, o => o with { SearchFields = ExtraSearchFields.Definition });
        await MeasureQueries("examples indexed, + examples", ftsQueries, o => o with { SearchFields = ExtraSearchFields.Examples });
        await MeasureQueries("examples indexed, + definition + examples", [.. shortQueries, .. ftsQueries], o => o with { SearchFields = ExtraSearchFields.All });
#else
        await Regenerate("released");
        _discard = true;
        await MeasureQueries("warm-up", [.. shortQueries, .. ftsQueries]);
        _discard = false;
        await MeasureQueries("released", [.. shortQueries, .. ftsQueries]);
#endif
        //the alternative that needs no index: the existing field filter, which scans the example table
        const string exampleFilter = $"(Senses.ExampleSentences.Sentence[{SearchBenchData.Vern}]=*{{q}}|Senses.ExampleSentences.Translations.Text[{SearchBenchData.En}]=*{{q}})";
        await MeasureQueries("field filter scan: example or translation",
            [shortQueries[1], ftsQueries[0], ftsQueries[1], ftsQueries[6], ftsQueries[8], ftsQueries[11]], gridify: exampleFilter);
        await MeasureQueries("field filter scan: definition",
            [shortQueries[2], ftsQueries[6], ftsQueries[8], ftsQueries[11]], gridify: $"Senses.Definition[{SearchBenchData.En}]=*{{q}}");

        await MeasureWrites();

        if (OutFile is not null) await File.AppendAllTextAsync(OutFile, _csv.ToString());
    }

    //through the real API: commit, snapshot, projection, then the interceptor that re-indexes the entry
    private async Task MeasureWrites()
    {
        var data = new SearchBenchData(300, seed: 42);
        var senses = data.Senses.ToLookup(s => s.EntryId);
        var examples = data.Examples.ToLookup(e => e.SenseId);
        foreach (var entry in data.Entries)
        {
            entry.LexemeForm[SearchBenchData.Vern] += "xo"; // not a headword the queries above use
            entry.Senses = [.. senses[entry.Id]];
            foreach (var sense in entry.Senses) sense.ExampleSentences = [.. examples[sense.Id]];
        }

        var createMs = new List<double>();
        foreach (var entry in data.Entries.Take(200))
        {
            var start = Stopwatch.GetTimestamp();
            await _api.CreateEntry(entry);
            createMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var (createMedian, createP95) = Stats(createMs[20..]);
        Row("write", "create_entry_ms", "", "", createMedian, createP95);

        var withExamples = data.Entries.Take(200).Where(e => e.Senses.Any(s => s.ExampleSentences.Count > 0)).ToArray();
        var updateMs = new List<double>();
        var i = 0;
        foreach (var entry in withExamples)
        {
            var sense = entry.Senses.First(s => s.ExampleSentences.Count > 0);
            var before = sense.ExampleSentences[0];
            var after = before.Copy();
            after.Sentence[SearchBenchData.Vern] = new RichString($"{before.Sentence[SearchBenchData.Vern].GetPlainText()} edited{i++}", SearchBenchData.Vern);
            var start = Stopwatch.GetTimestamp();
            await _api.UpdateExampleSentence(entry.Id, sense.Id, before, after);
            updateMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var (updateMedian, updateP95) = Stats(updateMs[10..]);
        Row("write", "update_example_ms", "", "", updateMedian, updateP95, updateMs.Count);

        var glossMs = new List<double>();
        foreach (var entry in data.Entries.Take(200))
        {
            var before = entry.Senses[0];
            var after = before.Copy();
            after.Gloss[SearchBenchData.En] = before.Gloss[SearchBenchData.En] + " edited";
            var start = Stopwatch.GetTimestamp();
            await _api.UpdateSense(entry.Id, before, after);
            glossMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var (glossMedian, glossP95) = Stats(glossMs[10..]);
        Row("write", "update_gloss_ms", "", "", glossMedian, glossP95);

        var bulk = data.Entries.Skip(200).ToArray();
        var bulkStart = Stopwatch.GetTimestamp();
        await _api.BulkCreateEntries(bulk.ToAsyncEnumerable());
        Row("write", "bulk_create_ms_per_entry", "", "", Stopwatch.GetElapsedTime(bulkStart).TotalMilliseconds / bulk.Length, results: bulk.Length);
    }
}
