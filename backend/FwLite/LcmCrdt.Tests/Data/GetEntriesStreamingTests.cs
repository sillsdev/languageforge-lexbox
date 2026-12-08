using System.Collections.Concurrent;
using LcmCrdt.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MiniLcm.SyncHelpers;

namespace LcmCrdt.Tests.Data;

public class GetEntriesStreamingTests : IAsyncLifetime
{
    private readonly SqlLog _sqlLog = new();
    private readonly MiniLcmApiFixture _fixture;

    public GetEntriesStreamingTests()
    {
        _fixture = MiniLcmApiFixture.Create(fileBacked: true,
            configureServices: services => services.AddLogging(builder => builder.AddProvider(_sqlLog)));
    }

    public Task InitializeAsync() => _fixture.InitializeAsync();
    public Task DisposeAsync() => _fixture.DisposeAsync();

    private async Task<MiniLcmRepository> CreateRepo(int chunkSize)
    {
        var repo = await _fixture.GetService<MiniLcmRepositoryFactory>().CreateRepoAsync();
        repo.EntryChunkSize = chunkSize;
        return repo;
    }

    private async Task<Entry> CreateEntry(string headword, params Sense[] senses)
    {
        return await _fixture.Api.CreateEntry(new Entry
        {
            Id = Guid.NewGuid(),
            LexemeForm = { ["en"] = headword },
            Senses = [..senses],
        });
    }

    private static Sense NewSense(string gloss) => new() { Id = Guid.NewGuid(), Gloss = { ["en"] = gloss } };

    private long[] Checkpoint()
    {
        using var connection = new SqliteConnection($"Data Source={_fixture.DbPath};Pooling=false");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
        using var reader = command.ExecuteReader();
        reader.Read();
        //busy, wal frames, checkpointed frames
        return [reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)];
    }

    [Fact]
    public async Task YieldsTheFirstEntryBeforeTheLastChunkIsRead()
    {
        foreach (var headword in new[] { "a", "b", "c", "d", "e" }) await CreateEntry(headword, NewSense(headword));
        await using var repo = await CreateRepo(chunkSize: 2);

        int? senseQueriesAtFirstEntry = null;
        var count = 0;
        _sqlLog.Clear();
        await foreach (var _ in repo.GetEntries())
        {
            senseQueriesAtFirstEntry ??= _sqlLog.SenseQueries;
            count++;
        }

        count.Should().Be(5);
        senseQueriesAtFirstEntry.Should().BePositive();
        _sqlLog.SenseQueries.Should().Be(senseQueriesAtFirstEntry * 3, "each of the 3 chunks loads its own senses");
    }

    [Fact]
    public async Task ASenseMovedMidStream_AppearsUnderExactlyOneEntry()
    {
        var first = await CreateEntry("a");
        await CreateEntry("b");
        var sense = NewSense("moving");
        var last = await CreateEntry("c", sense);
        await using var repo = await CreateRepo(chunkSize: 1);

        var streamed = new List<Entry>();
        await foreach (var entry in repo.GetEntries())
        {
            if (streamed.Count == 0)
            {
                entry.Id.Should().Be(first.Id);
                await _fixture.Api.MoveSense(first.Id, sense.Id, new BetweenPosition(null, null), MoveKind.Reparent);
            }
            streamed.Add(entry);
        }

        streamed.SelectMany(e => e.Senses).Should().ContainSingle(s => s.Id == sense.Id)
            .Which.EntryId.Should().Be(last.Id, "the stream reads the snapshot from before the move");
        var afterMove = await _fixture.Api.GetEntry(first.Id);
        afterMove!.Senses.Should().ContainSingle(s => s.Id == sense.Id);
    }

    [Fact]
    public async Task StoppingEarly_ReleasesTheReadSnapshot()
    {
        await CreateEntry("a");
        await CreateEntry("b");
        await using var repo = await CreateRepo(chunkSize: 1);

        await foreach (var _ in repo.GetEntries())
        {
            await CreateEntry("written mid-stream");
            Checkpoint()[0].Should().Be(1, "the stream's snapshot keeps the checkpoint from finishing");
            break;
        }

        Checkpoint()[0].Should().Be(0);
    }

    [Fact]
    public async Task SmallChunks_ReturnTheSameAsOneChunk()
    {
        var component = await CreateEntry("base", NewSense("base sense"));
        var complexForm = await CreateEntry("base word", NewSense("compound"));
        await _fixture.Api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(complexForm, component));
        foreach (var headword in new[] { "c", "d", "e", "f" }) await CreateEntry(headword, NewSense(headword), NewSense(headword + "2"));
        var options = new QueryOptions(Count: 5, Offset: 1);

        await using var oneChunk = await CreateRepo(chunkSize: 1000);
        var expected = await oneChunk.GetEntries(options: options).ToArrayAsync();
        await using var smallChunks = await CreateRepo(chunkSize: 2);
        var actual = await smallChunks.GetEntries(options: options).ToArrayAsync();

        expected.Should().HaveCount(5);
        actual.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
    }

    private class SqlLog : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _messages = new();
        public int SenseQueries => _messages.Count(m => m.StartsWith("BeforeExecute") && m.Contains("[Sense]"));
        public void Clear() => _messages.Clear();

        public ILogger CreateLogger(string categoryName) => categoryName.StartsWith("LinqToDB") ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _messages.Enqueue(formatter(state, exception));
        }
    }
}
