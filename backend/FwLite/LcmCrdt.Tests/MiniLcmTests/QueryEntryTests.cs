using System.Diagnostics;
using Bogus;
using LcmCrdt.Data;
using LcmCrdt.FullTextSearch;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Culture;
using Xunit.Abstractions;

namespace LcmCrdt.Tests.MiniLcmTests;

public class QueryEntryTests(ITestOutputHelper outputHelper) : QueryEntryTestsBase
{
    private readonly MiniLcmApiFixture _fixture = new();

    protected override async Task<IMiniLcmApi> NewApi()
    {
        await _fixture.InitializeAsync();
        var api = _fixture.Api;
        return api;
    }

    private async Task DeleteAllEntries()
    {
        foreach (var entry in await _fixture.Api.GetEntries().ToArrayAsync())
        {
            await _fixture.Api.DeleteEntry(entry.Id);
        }
    }

    private async Task SimpleBulkAdd(Entry[] entries, EntrySearchService entrySearchService)
    {
        await using var linqToDbContext = _fixture.DbContext.CreateLinqToDBContext();
        await linqToDbContext.GetTable<Entry>().BulkCopyAsync(entries);
        await entrySearchService.RegenerateEntrySearchTable();
    }

    [Theory]
    [InlineData(50_000)]
    [InlineData(100_000)]
    public async Task QueryPerformanceTesting(int count)
    {
        await DeleteAllEntries();
        var faker = new Faker { Random = new Randomizer(8675309) };
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToHashSet();
        var entries = ids.Select(id => new Entry { Id = id, LexemeForm = { ["en"] = faker.Name.FirstName() } }).ToArray();
        var entrySearchService = _fixture.GetService<EntrySearchServiceFactory>().CreateSearchService(_fixture.DbContext);
        await SimpleBulkAdd(entries, entrySearchService);
        entrySearchService.EntrySearchRecords.Should().HaveCount(count);
        _fixture.DbContext.Entries.Should().HaveCount(count);
        //"tes" matches only ~0.1% of the generated names, so the timing below measures the cost of
        //scanning every entry rather than of materializing results
        var searchString = "tes";
        var expectedResultCount = entries.Count(e => e.LexemeForm["en"].ContainsDiacriticMatch(searchString, false));

        //warmup: the first SearchEntries call after a project opens pays a fixed ~500ms cost
        //for linq2db query-compilation, JIT, SQLite page-cache loading, etc.
        //(and is about 100x slower than subsequent calls 😅)
        var warmupResults = await Api.SearchEntries(searchString).ToArrayAsync();
        warmupResults.Should().HaveCount(expectedResultCount);

        var testIterations = 10;
        var startTimestamp = Stopwatch.GetTimestamp();
        for (int i = 0; i < testIterations; i++)
        {
            var results = await Api.SearchEntries(searchString).ToArrayAsync();
            results.Should().HaveCount(expectedResultCount);
        }

        var totalRuntime = Stopwatch.GetElapsedTime(startTimestamp);
        var queryTime = totalRuntime / testIterations;
        //divide in floating point: TimeSpan's operator/ rounds to whole 100ns ticks, so [0.45, 0.5) became exactly 0.5
        var timePerEntryMicroseconds = queryTime.TotalMicroseconds / count;
        outputHelper.WriteLine(
            $"Total query time: {queryTime.TotalMilliseconds}ms, time per entry: {timePerEntryMicroseconds}microseconds");
        //Kevin H:  1   -- on my machine I got 0.2, so this is a safe margin
        //Tim H:    1.3 -- bumped, because on CI we got 1 and then 1.1 (new gha Windows runner)
        //Tim H:    0.5 -- tightened after adding warmup. Warm-state local is 0.05-0.23 µs/entry
        timePerEntryMicroseconds.Should().BeLessThan(0.5);
    }

    [Fact]
    public async Task SearchEntries_DoesNotMatchAudioWritingSystemValues()
    {
        const string audioWs = "en-Zxxx-x-audio";
        new WritingSystemId(audioWs).IsAudio.Should().BeTrue("the whole test is vacuous unless this is an audio writing system");
        await Api.CreateWritingSystem(new WritingSystem
        {
            Id = Guid.NewGuid(),
            Type = WritingSystemType.Vernacular,
            WsId = audioWs,
            Name = "English Audio",
            Abbreviation = "en-a",
            Font = "Arial"
        });
        var id = Guid.NewGuid();
        await Api.CreateEntry(new Entry
        {
            Id = id,
            // the audio value is a media URI whose only text ("-", "lexbox", ...) is not real dictionary content
            LexemeForm = { ["en"] = "cool entry", [audioWs] = "sil-media://lexbox.org/2354c80a-ac85-46af-8873-66916a3417a0" },
        });

        // guard against a vacuous test: the entry is findable via its real (non-audio) content
        (await Api.SearchEntries("cool").ToArrayAsync()).Should().Contain(e => e.Id == id);

        // non-FTS path (< 3 chars): "-" only appears in the audio media URI
        (await Api.SearchEntries("-").ToArrayAsync()).Should().NotContain(e => e.Id == id);

        // FTS path (>= 3 chars): "lexbox" only appears in the audio media URI
        (await Api.SearchEntries("lexbox").ToArrayAsync()).Should().NotContain(e => e.Id == id);
    }

    private async Task SetCurrentUser(string userId, string? name = null)
    {
        var projectService = _fixture.GetService<CurrentProjectService>();
        await projectService.UpdateLastUser(name ?? userId, userId);
        await projectService.UpdateUserRole(UserProjectRole.Editor);
    }

    [Fact]
    public async Task CanFilterEntriesWithComments()
    {
        await SetCurrentUser("user1");
        await Api.CreateCommentThread(CommentTests.NewThread(subjectId:appleId), CommentTests.NewComment());

        var results = await Api.GetEntries(new(Filter: new() { GridifyFilter = "CommentThreads!=null" }))
            .ToArrayAsync();
        results.Select(e => e.LexemeForm["en"]).Should().BeEquivalentTo(Apple);
    }

    [Fact]
    public async Task CanFilterEntriesWithUnreadComments()
    {
        await SetCurrentUser("user1");
        var firstComment = CommentTests.NewComment();
        var commentThread = await Api.CreateCommentThread(CommentTests.NewThread(subjectId:appleId), firstComment);
        _fixture.DbContext.UnreadComments.Add(new() { CommentThreadId = commentThread.Id, CommentId = firstComment.Id });
        await _fixture.DbContext.SaveChangesAsync();

        await Api.CreateCommentThread(CommentTests.NewThread(subjectId:peachId), CommentTests.NewComment());
        //comments are created read, this one should not show up

        var results = await Api.GetEntries(new(Filter: new() { GridifyFilter = "UnreadComments!=null" }))
            .ToArrayAsync();
        results.Select(e => e.LexemeForm["en"]).Should().BeEquivalentTo(Apple);
    }

    [Fact]
    public async Task CanFilterEntriesWithOpenCommentThreads()
    {
        await SetCurrentUser("user1");
        await Api.CreateCommentThread(CommentTests.NewThread(subjectId: appleId), CommentTests.NewComment());
        var closedThread = await Api.CreateCommentThread(CommentTests.NewThread(subjectId: peachId), CommentTests.NewComment());
        await Api.SetCommentThreadStatus(closedThread.Id, ThreadStatus.Closed);

        var results = await Api.GetEntries(new(Filter: new() { GridifyFilter = "OpenCommentThreads!=null" }))
            .ToArrayAsync();
        results.Select(e => e.LexemeForm["en"]).Should().BeEquivalentTo(Apple);
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _fixture.DisposeAsync();
    }
}

public class NullAndEmptyQueryEntryTests : NullAndEmptyQueryEntryTestsBase
{
    private readonly MiniLcmApiFixture _fixture = new();

    protected override async Task<IMiniLcmApi> NewApi()
    {
        await _fixture.InitializeAsync();
        var api = _fixture.Api;
        return api;
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _fixture.DisposeAsync();
    }
}
