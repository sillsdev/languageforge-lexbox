using System.Diagnostics;
using System.Globalization;
using System.Text;
using FwDataMiniLcmBridge.Tests.Fixtures;
using MiniLcm.Models;
using MiniLcm.Tests.SearchBench;
using Xunit.Abstractions;

namespace FwDataMiniLcmBridge.Tests;

/// <summary>
/// PROTOTYPE measurement harness for docs/dev/search-more-fields-proposal.md (FwData side). Not a test:
/// it only runs when SEARCH_BENCH_ENTRIES is set. Same synthetic data as the LcmCrdt benchmark.
/// </summary>
[Collection(ProjectLoaderFixture.Name)]
public class SearchFieldsBenchmark(ProjectLoaderFixture fixture, ITestOutputHelper output)
{
    private static readonly int EntryCount = int.TryParse(Environment.GetEnvironmentVariable("SEARCH_BENCH_ENTRIES"), out var n) ? n : 0;
    private static readonly string? OutFile = Environment.GetEnvironmentVariable("SEARCH_BENCH_OUT");
    private const int Iterations = 9;

    [Fact]
    public async Task Measure()
    {
        if (EntryCount == 0) return;
        var csv = new StringBuilder();
        IMiniLcmApi api = fixture.NewProjectApi("search-bench", SearchBenchData.En, SearchBenchData.Vern);
        foreach (var (wsId, type) in new[] { (SearchBenchData.VernIpa, WritingSystemType.Vernacular), (SearchBenchData.Pt, WritingSystemType.Analysis) })
        {
            await api.CreateWritingSystem(new WritingSystem { Id = Guid.NewGuid(), WsId = wsId, Name = wsId, Abbreviation = wsId, Font = "Arial", Type = type });
        }

        var data = new SearchBenchData(EntryCount);
        var senses = data.Senses.ToLookup(s => s.EntryId);
        var examples = data.Examples.ToLookup(e => e.SenseId);
        foreach (var entry in data.Entries)
        {
            entry.Senses = [.. senses[entry.Id]];
            foreach (var sense in entry.Senses) sense.ExampleSentences = [.. examples[sense.Id]];
        }
        var create = Stopwatch.GetTimestamp();
        await api.BulkCreateEntries(data.Entries.ToAsyncEnumerable());
        output.WriteLine($"created {EntryCount} entries in {Stopwatch.GetElapsedTime(create)}");

        var common = data.VernByFrequency.Take(20).First(w => w.Length >= 5);
        var mid = data.VernByFrequency.Skip(300).First(w => w.Length >= 6);
        (string Name, string Text)[] queries =
        [
            ("1 char (a)", "a"), ("2 chars vernacular (ka)", "ka"),
            ("headword, used in many examples", common), ("headword, medium use", mid), ("headword prefix (3 chars)", mid[..3]),
            ("gloss word, common", data.EnWords[60]), ("function word (the)", "the"), ("no match (zzqxj)", "zzqxj"),
        ];
        if (Environment.GetEnvironmentVariable("SEARCH_BENCH_ONLY") == "concurrency")
        {
            foreach (var gate in (Environment.GetEnvironmentVariable("SEARCH_BENCH_GATE") ?? "off,on").Split(','))
                await MeasureConcurrency(api, common, mid, csv, gate);
            if (OutFile is not null) await File.AppendAllTextAsync(OutFile, csv.ToString());
            return;
        }
        (string Name, ExtraSearchFields Fields)[] configs =
        [
            ("core search", ExtraSearchFields.None), ("+ definition", ExtraSearchFields.Definition),
            ("+ examples", ExtraSearchFields.Examples), ("+ definition + examples", ExtraSearchFields.All),
        ];
        foreach (var (configName, fields) in configs)
        {
            foreach (var (name, text) in queries)
            {
                foreach (var sort in new[] { SortField.SearchRelevance, SortField.Headword })
                {
                    var options = new QueryOptions(new SortOptions(sort, SearchBenchData.Vern), Count: 50) { SearchFields = fields };
                    var count = 0;
                    var ms = new List<double>();
                    for (var i = 0; i < Iterations + 1; i++)
                    {
                        var start = Stopwatch.GetTimestamp();
                        count = await api.CountEntries(text, options);
                        await api.SearchEntries(text, options).ToArrayAsync();
                        if (i > 0) ms.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    }
                    ms.Sort();
                    var line = string.Create(CultureInfo.InvariantCulture, $"fwdata,{EntryCount},\"{configName}\",count_and_page_ms,\"{name}\",{sort},{ms[ms.Count / 2]:F2},{ms[^1]:F2},{count}");
                    csv.AppendLine(line);
                    output.WriteLine(line);
                }
            }
        }
        if (OutFile is not null) await File.AppendAllTextAsync(OutFile, csv.ToString());
    }
    /// <summary>
    /// How long the core query (count + first page, issued together through Task.Run like MiniLcmJsInvokable does)
    /// takes when the second section's queries are already running, against the same query on an idle project.
    /// </summary>
    private async Task MeasureConcurrency(IMiniLcmApi api, string common, string mid, StringBuilder csv, string mode)
    {
        var runs = int.TryParse(Environment.GetEnvironmentVariable("SEARCH_BENCH_RUNS"), out var r) ? r : 12;
        MiniLcm.BackgroundQueryGate.Enabled = mode == "on";
        var relevance = new QueryOptions(new SortOptions(SortField.SearchRelevance, SearchBenchData.Vern), Count: 50);
        var otherFields = relevance with { SearchFields = ExtraSearchFields.AllOnly };
        Task Core(string q) => Task.WhenAll(
            Task.Run(() => api.CountEntries(q, relevance)),
            Task.Run(async () => await api.SearchEntries(q, relevance).ToArrayAsync()));
        Task[] Heavy(string q) =>
        [
            Task.Run(() => api.CountEntries(q, otherFields)),
            Task.Run(async () => await api.SearchEntries(q, otherFields).ToArrayAsync()),
        ];
        async Task Settle(IEnumerable<Task> tasks)
        {
            foreach (var task in tasks)
            {
                try { await task; }
                catch (OperationCanceledException) { }
            }
        }
        await Core(mid);
        await Settle(Heavy(common));
        (string Name, Func<Task[]>? Start)[] loads =
        [
            ("idle", null),
            ("idle, after the pause", () => []),
            ("section 2 count + page running (most-used word)", () => Heavy(common)),
            ("4 stale section 2 loads running", () => [.. Heavy(common), .. Heavy("the"), .. Heavy(common), .. Heavy("the")]),
        ];
        foreach (var (loadName, start) in loads)
        {
            foreach (var delay in start is null ? new[] { 0 } : [10, 50])
            {
                var ms = new List<double>(runs);
                var loadMs = new List<double>(runs);
                var canceled = 0;
                for (var i = 0; i < runs; i++)
                {
                    var heavy = start?.Invoke() ?? [];
                    if (delay > 0) await Task.Delay(delay);
                    var begin = Stopwatch.GetTimestamp();
                    var stopped = Task.Run(async () =>
                    {
                        await Settle(heavy);
                        return Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                    });
                    await Core(mid);
                    ms.Add(Stopwatch.GetElapsedTime(begin).TotalMilliseconds);
                    loadMs.Add(await stopped);
                    canceled += heavy.Count(t => t.IsCanceled || t.IsFaulted);
                }
                ms.Sort();
                loadMs.Sort();
                foreach (var line in new[]
                         {
                             string.Create(CultureInfo.InvariantCulture, $"fwdata,{EntryCount},\"gate={mode}; {loadName}\",core_ms_after_{delay}ms,\"headword, medium use\",,{ms[ms.Count / 2]:F2},{ms[^1]:F2},{canceled}"),
                             string.Create(CultureInfo.InvariantCulture, $"fwdata,{EntryCount},\"gate={mode}; {loadName}\",load_ended_ms_after_core_issued_{delay}ms,\"headword, medium use\",,{loadMs[loadMs.Count / 2]:F2},{loadMs[^1]:F2},{canceled}"),
                         })
                {
                    csv.AppendLine(line);
                    output.WriteLine(line);
                }
            }
        }
    }
}
