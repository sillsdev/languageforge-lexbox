using System.Diagnostics.CodeAnalysis;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Db;
using SystemTextJsonPatch;

namespace LcmCrdt.Tests;

/// <summary>
/// Harmony writes one batch of projected rows as deletes first, then upserts. A sense that moves to another entry
/// in the same batch that deletes its old entry still points at the old entry when that row goes, so
/// ON DELETE CASCADE removes the sense's row and the rows of its example sentences. The upserts bring back the
/// sense, which is in the batch, but not the example sentence, which no commit touched.
/// </summary>
public class ProjectedRowsUnderDeletedParentTests : IAsyncLifetime
{
    private const string SkipReason =
        "Fails until SIL.Harmony has sillsdev/harmony#184: the example sentence's projected row is lost. Remove this Skip with the version bump.";

    private readonly MiniLcmApiFixture _fixture = MiniLcmApiFixture.Create();
    private readonly Guid _oldEntryId = Guid.NewGuid();
    private readonly Guid _newEntryId = Guid.NewGuid();
    private readonly Guid _senseId = Guid.NewGuid();
    private readonly Guid _exampleId = Guid.NewGuid();
    private DateTimeOffset _created;

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.Api.CreateEntry(new Entry
        {
            Id = _oldEntryId,
            LexemeForm = { { "en", "old entry" } },
            Senses =
            [
                new Sense
                {
                    Id = _senseId,
                    Gloss = { { "en", "sense" } },
                    ExampleSentences = [new ExampleSentence { Id = _exampleId, Sentence = { { "en", new RichString("example") } } }]
                }
            ]
        });
        await _fixture.Api.CreateEntry(new Entry { Id = _newEntryId, LexemeForm = { { "en", "new entry" } } });
        _created = await ((ICrdtDbContext)_fixture.DbContext).Commits.MaxAsync(c => c.HybridDateTime.DateTime);

        (await _fixture.DbContext.Senses.SingleAsync(s => s.Id == _senseId)).EntryId.Should().Be(_oldEntryId);
        (await _fixture.DbContext.ExampleSentences.SingleAsync(e => e.Id == _exampleId)).SenseId.Should().Be(_senseId);
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
    }

    [Fact(Skip = SkipReason)]
    public async Task SenseMovedOffAnEntryDeletedInTheSameSync_KeepsItsExampleSentence()
    {
        await Sync(
            CommitAt(_created.AddHours(1), new MoveSenseToEntryChange(_senseId, _newEntryId, 1)),
            CommitAt(_created.AddHours(2), new DeleteChange<Entry>(_oldEntryId)));

        await AssertSenseMovedWithItsExampleSentence();
    }

    /// <summary>
    /// The same two commits arrive late: they sort before a commit that is already applied, so Harmony rolls the
    /// snapshots back and replays. The replay ends in the same batch of projected writes.
    /// </summary>
    [Fact(Skip = SkipReason)]
    public async Task SenseMovedOffAnEntryDeletedByLateCommits_KeepsItsExampleSentence()
    {
        await Sync(CommitAt(_created.AddHours(3), new JsonPatchChange<Sense>(_senseId,
            new JsonPatchDocument<Sense>().Replace(s => s.Gloss, new MultiString { { "en", "edited later" } }))));

        await Sync(
            CommitAt(_created.AddHours(1), new MoveSenseToEntryChange(_senseId, _newEntryId, 1)),
            CommitAt(_created.AddHours(2), new DeleteChange<Entry>(_oldEntryId)));

        var sense = await AssertSenseMovedWithItsExampleSentence();
        sense.Gloss["en"].Should().Be("edited later", "the replay applies the later edit on top of the move");
    }

    private async Task<Sense> AssertSenseMovedWithItsExampleSentence()
    {
        var db = _fixture.DbContext;
        (await db.Entries.SingleOrDefaultAsync(e => e.Id == _oldEntryId)).Should().BeNull();
        var sense = await db.Senses.SingleOrDefaultAsync(s => s.Id == _senseId);
        sense.Should().NotBeNull();
        sense.EntryId.Should().Be(_newEntryId);

        var exampleSnapshot = await _fixture.DataModel.GetLatest<ExampleSentence>(_exampleId);
        exampleSnapshot.Should().NotBeNull();
        exampleSnapshot.DeletedAt.Should().BeNull("its sense left the entry before the entry was deleted");
        (await db.ExampleSentences.SingleOrDefaultAsync(e => e.Id == _exampleId))
            .Should().NotBeNull("the example sentence is not deleted, and no commit in the sync touched it");

        var projected = await _fixture.Api.TakeProjectSnapshot();
        await _fixture.DataModel.RegenerateSnapshots();
        var regenerated = await _fixture.Api.TakeProjectSnapshot();
        projected.Should().BeEquivalentTo(regenerated, "regenerating the snapshots rebuilds the projected tables");
        return sense;
    }

    private Task Sync(params Commit[] commits) => ((ISyncable)_fixture.DataModel).AddRangeFromSync(commits);

    private static Commit CommitAt(DateTimeOffset dateTime, params IChange[] changes)
    {
        var commit = new SyncedCommit(Guid.NewGuid(), new HybridDateTime(dateTime, 0)) { ClientId = Guid.NewGuid() };
        commit.ChangeEntities.AddRange(changes.Select((change, index) => new ChangeEntity<IChange>
        {
            Change = change,
            Index = index,
            CommitId = commit.Id,
            EntityId = change.EntityId
        }));
        return commit;
    }

    private class SyncedCommit : Commit
    {
        [SetsRequiredMembers]
        public SyncedCommit(Guid id, HybridDateTime hybridDateTime) : base(id, "", NullParentHash, hybridDateTime)
        {
            HybridDateTime = hybridDateTime;
            SetParentHash(NullParentHash);
        }
    }
}
