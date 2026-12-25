using FwDataMiniLcmBridge.Api;
using LcmCrdt;
using Microsoft.EntityFrameworkCore;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Models.Lcm;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>
/// Keeps the MiniLcm data in the CRDT project the same as liblcm's, in both directions. It uses the mapping and the sync
/// helpers that sync a .fwdata file with CRDT.
/// </summary>
internal sealed class MiniLcmBridge(FwDataMiniLcmApi lcm, IMiniLcmApi crdt, IDbContextFactory<LcmCrdtDbContext> dbContextFactory) : IMiniLcmWriter
{
    private LcmCache Cache => lcm.Cache;

    public Func<Task> Prepare(IEnumerable<Guid> changedObjects, IEnumerable<Guid> deletedEntries, IReadOnlyDictionary<Guid, SenseDetails>? newSenses = null)
    {
        var parts = new MiniLcmParts();
        var objects = Cache.ServiceLocator.GetInstance<ICmObjectRepository>();
        foreach (var id in changedObjects)
        {
            if (objects.TryGetObject(id, out var obj)) AddPart(obj, parts);
        }
        parts.EntryIds.UnionWith(deletedEntries);
        if (parts.IsEmpty) return () => Task.CompletedTask;
        // liblcm is all in memory, so this is already done
        var after = parts.Read(lcm).GetAwaiter().GetResult();
        foreach (var sense in after.Entries.SelectMany(entry => entry.Senses))
        {
            // The sync only uses it for a sense that it creates
            if (newSenses?.GetValueOrDefault(sense.Id) is { } details) sense.Details = details;
        }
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
        var (parts, grammaticalInfo) = sinceRow is { } row ? await FindChangedParts(db, row) : (MiniLcmParts.Everything(), []);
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
        var withOtherEntrysInfo = after.Entries.SelectMany(entry => lcm.EntriesRepository.TryGetObject(entry.Id, out var lexEntry) ? lexEntry.AllSenses : [])
            .Where(sense => sense.MorphoSyntaxAnalysisRA is { } msa && msa.Owner != sense.Entry).ToDictionary(sense => sense.Guid);
        var moved = await SenseStore.FindMoved(db, withOtherEntrysInfo.Keys);
        RepairGrammaticalInfo([.. withOtherEntrysInfo.Values.Where(sense => moved.Contains(sense.Guid))], grammaticalInfo);
        return (changes, onlyInLcm.Count == 0 ? null : Prepare(onlyInLcm, onlyInLcm));
    }

    /// <summary>What liblcm does itself when it moves or deletes a sense, but FW Lite can't.</summary>
    private void RepairGrammaticalInfo(List<ILexSense> movedSenses, IReadOnlyCollection<Guid> maybeUnused)
    {
        if (movedSenses.Count == 0 && maybeUnused.Count == 0) return;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Repair grammatical info", "Revert grammatical info", Cache.ActionHandlerAccessor, () =>
        {
            foreach (var sense in movedSenses) sense.EnsureOwnEntryHasMsa();
            var objects = Cache.ServiceLocator.GetInstance<ICmObjectRepository>();
            foreach (var id in maybeUnused)
            {
                if (objects.TryGetObject(id, out var obj) && obj is IMoMorphSynAnalysis msa) msa.DeleteIfUnused();
            }
        });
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

    /// <returns>Also the grammatical info that the changed senses had or have.</returns>
    private async Task<(MiniLcmParts Parts, HashSet<Guid> GrammaticalInfo)> FindChangedParts(LcmCrdtDbContext db, long sinceRow)
    {
        // Older snapshots too, for the entry that something was moved out of
        var changed = await db.Database.SqlQueryRaw<ChangedEntity>(
            """
            SELECT DISTINCT s."EntityId" AS "Id", s."TypeName" AS "Type",
                json_extract(s."Entity", '$.Obj.EntryId') AS "EntryId",
                json_extract(s."Entity", '$.Obj.SenseId') AS "SenseId",
                json_extract(s."Entity", '$.Obj.ComplexFormEntryId') AS "ComplexFormId",
                json_extract(s."Entity", '$.Obj.Details.GrammaticalInfoId') AS "GrammaticalInfoId"
            FROM "Snapshots" s
            WHERE s."TypeName" IN ('Entry', 'Sense', 'GrammaticalInfo','ExampleSentence', 'ComplexFormComponent', 'WritingSystem', 'Publication',
                    'PartOfSpeech', 'SemanticDomain', 'ComplexFormType', 'MorphType')
                AND s."EntityId" IN (
                    SELECT ce."EntityId" FROM "ChangeEntities" ce JOIN "Commits" c ON c."Id" = ce."CommitId" WHERE c.rowid > {0})
            """, sinceRow).ToListAsync();

        var parts = new MiniLcmParts();
        var grammaticalInfo = new HashSet<Guid>();
        var objects = Cache.ServiceLocator.GetInstance<ICmObjectRepository>();
        foreach (var entity in changed)
        {
            AddId(entity.GrammaticalInfoId, grammaticalInfo);
            // Where liblcm still has it
            if (objects.TryGetObject(entity.Id, out var obj)) AddPart(obj, parts);
            switch (entity.Type)
            {
                case nameof(Entry): parts.EntryIds.Add(entity.Id); break;
                case nameof(Sense) or nameof(GrammaticalInfo): AddId(entity.EntryId, parts.EntryIds); break;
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
        return (parts, grammaticalInfo);
    }

    private static void AddId(string? value, HashSet<Guid> ids)
    {
        if (value is not null) ids.Add(Guid.Parse(value));
    }

    private static string Parameters(int count) => string.Join(", ", Enumerable.Range(0, count).Select(i => $"{{{i}}}"));

    private sealed record ChangedEntity(Guid Id, string Type, string? EntryId, string? SenseId, string? ComplexFormId, string? GrammaticalInfoId);
}
