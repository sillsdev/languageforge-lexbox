using FwDataMiniLcmBridge.Api;
using LcmCrdt;
using Microsoft.EntityFrameworkCore;
using MiniLcm;
using MiniLcm.Models;
using SIL.LCModel;

namespace LcmStore;

/// <summary>
/// Keeps the MiniLcm data in the CRDT project the same as liblcm's, in both directions. It uses the mapping and the sync
/// helpers that sync a .fwdata file with CRDT.
/// </summary>
internal sealed class MiniLcmBridge(FwDataMiniLcmApi lcm, IMiniLcmApi crdt, IDbContextFactory<LcmCrdtDbContext> dbContextFactory) : IMiniLcmWriter
{
    private LcmCache Cache => lcm.Cache;

    public Func<Task> Prepare(IEnumerable<Guid> changedObjects, IEnumerable<Guid> deletedEntries)
    {
        var parts = new MiniLcmParts();
        var objects = Cache.ServiceLocator.GetInstance<ICmObjectRepository>();
        foreach (var id in changedObjects)
        {
            if (objects.TryGetObject(id, out var obj)) AddPart(obj, parts);
        }
        parts.EntryIds.UnionWith(deletedEntries);
        return Prepare(parts);
    }

    private Func<Task> Prepare(MiniLcmParts parts)
    {
        if (parts.IsEmpty) return () => Task.CompletedTask;
        // liblcm is all in memory, so this is already done
        var after = parts.Read(lcm).GetAwaiter().GetResult();
        return async () =>
        {
            var before = await parts.Read(crdt);
            await before.SyncTo(after, crdt);
        };
    }

    /// <summary>Changes liblcm's objects to have what others changed in the CRDT project. It doesn't save them.</summary>
    /// <param name="sinceRow">The last commit liblcm has, or null for a comparison of the whole project.</param>
    /// <returns>How many changes it made, and what is left to write to the CRDT project.</returns>
    public async Task<(int Changes, Func<Task>? WriteMiniLcm)> ApplyToLcm(long? sinceRow)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var parts = sinceRow is { } row ? await FindChangedParts(db, row) : MiniLcmParts.Everything();
        if (parts.IsEmpty) return (0, null);

        var before = await parts.Read(lcm);
        var after = await parts.Read(crdt);
        // What is only in liblcm was deleted by someone, unless MiniLcm never had it.
        var onlyInLcm = before.Ids().Except(after.Ids()).ToHashSet();
        foreach (var ids in onlyInLcm.Chunk(500))
        {
            var known = await db.Database.SqlQueryRaw<Guid>(
                $"SELECT DISTINCT \"EntityId\" AS \"Value\" FROM \"Snapshots\" WHERE \"EntityId\" IN ({Parameters(ids.Length)})",
                [.. ids.Cast<object>()]).ToListAsync();
            onlyInLcm.ExceptWith(known);
        }
        var changes = await before.Without(onlyInLcm).SyncTo(after, lcm);
        return (changes, onlyInLcm.Count == 0 ? null : Prepare(onlyInLcm, onlyInLcm));
    }

    private void AddPart(ICmObject obj, MiniLcmParts parts)
    {
        if (obj is ILangProject)
        {
            parts.WritingSystems = true;
            return;
        }
        if (obj is ICmFile)
        {
            foreach (var picture in obj.ReferringObjects.OfType<ICmPicture>()) AddPart(picture, parts);
            return;
        }

        var lexDb = Cache.LangProject.LexDbOA;
        for (var owner = obj; owner is not null; owner = owner.Owner)
        {
            if (owner is ILexEntry entry) parts.EntryIds.Add(entry.Guid);
            if (owner is not ICmPossibilityList list) continue;
            if (list == lexDb.PublicationTypesOA) parts.Publications = true;
            else if (list == Cache.LangProject.PartsOfSpeechOA) parts.PartsOfSpeech = true;
            else if (list == Cache.LangProject.SemanticDomainListOA) parts.SemanticDomains = true;
            else if (list == lexDb.ComplexEntryTypesOA) parts.ComplexFormTypes = true;
            else if (list == lexDb.MorphTypesOA) parts.MorphTypes = true;
        }
    }

    private async Task<MiniLcmParts> FindChangedParts(LcmCrdtDbContext db, long sinceRow)
    {
        // Older snapshots too, for the entry that something was moved out of
        var changed = await db.Database.SqlQueryRaw<ChangedEntity>(
            """
            SELECT DISTINCT s."EntityId" AS "Id", s."TypeName" AS "Type",
                json_extract(s."Entity", '$.Obj.EntryId') AS "EntryId",
                json_extract(s."Entity", '$.Obj.SenseId') AS "SenseId",
                json_extract(s."Entity", '$.Obj.ComplexFormEntryId') AS "ComplexFormId"
            FROM "Snapshots" s
            WHERE s."TypeName" IN ('Entry', 'Sense', 'ExampleSentence', 'ComplexFormComponent', 'WritingSystem', 'Publication',
                    'PartOfSpeech', 'SemanticDomain', 'ComplexFormType', 'MorphType')
                AND s."EntityId" IN (
                    SELECT ce."EntityId" FROM "ChangeEntities" ce JOIN "Commits" c ON c."Id" = ce."CommitId" WHERE c.rowid > {0})
            """, sinceRow).ToListAsync();

        var parts = new MiniLcmParts();
        var objects = Cache.ServiceLocator.GetInstance<ICmObjectRepository>();
        foreach (var entity in changed)
        {
            // Where liblcm still has it
            if (objects.TryGetObject(entity.Id, out var obj)) AddPart(obj, parts);
            switch (entity.Type)
            {
                case nameof(Entry): parts.EntryIds.Add(entity.Id); break;
                case nameof(Sense): AddId(entity.EntryId, parts.EntryIds); break;
                case nameof(ComplexFormComponent): AddId(entity.ComplexFormId, parts.EntryIds); break;
                case nameof(WritingSystem): parts.WritingSystems = true; break;
                case nameof(Publication): parts.Publications = true; break;
                case nameof(PartOfSpeech): parts.PartsOfSpeech = true; break;
                case nameof(SemanticDomain): parts.SemanticDomains = true; break;
                case nameof(ComplexFormType): parts.ComplexFormTypes = true; break;
                case nameof(MorphType): parts.MorphTypes = true; break;
            }
        }

        var senseIds = new HashSet<Guid>();
        foreach (var entity in changed.Where(entity => entity.Type == nameof(ExampleSentence))) AddId(entity.SenseId, senseIds);
        foreach (var ids in senseIds.Chunk(500))
            parts.EntryIds.UnionWith(await db.Senses.Where(sense => ids.Contains(sense.Id)).Select(sense => sense.EntryId).ToListAsync());
        return parts;
    }

    private static void AddId(string? value, HashSet<Guid> ids)
    {
        if (value is not null) ids.Add(Guid.Parse(value));
    }

    private static string Parameters(int count) => string.Join(", ", Enumerable.Range(0, count).Select(i => $"{{{i}}}"));

    private sealed record ChangedEntity(Guid Id, string Type, string? EntryId, string? SenseId, string? ComplexFormId);
}
