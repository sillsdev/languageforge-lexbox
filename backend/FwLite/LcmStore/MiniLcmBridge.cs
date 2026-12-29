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

    public Func<Task> Prepare(IEnumerable<Guid> changedObjects, IEnumerable<Guid> deletedEntries, bool customFieldsChanged = false)
    {
        if (customFieldsChanged) lcm.ForgetCustomFields();
        var parts = new MiniLcmParts();
        AddParts(changedObjects, parts);
        parts.EntryIds.UnionWith(deletedEntries);
        if (parts.IsEmpty) return () => Task.CompletedTask;
        // liblcm saves on its own thread, which may not run what this waits for
        Task.Run(() => parts.AddEntriesOfNewWritingSystems(lcm, crdt)).GetAwaiter().GetResult();
        // liblcm is all in memory, so this is already done
        var after = parts.Read(lcm).GetAwaiter().GetResult();
        return async () =>
        {
            var before = await parts.Read(crdt);
            StoredMedia.Keep(before.Entries, after.Entries);
            await before.SyncTo(after, crdt);
        };
    }

    /// <summary>Changes liblcm's objects to have what others changed in the CRDT project. It doesn't save them.</summary>
    /// <param name="sinceRow">The last commit liblcm has, or null for a comparison of the whole project.</param>
    /// <param name="deletedElsewhere">Objects that liblcm has to delete, whenever that was.</param>
    /// <returns>How many changes it made, and what is left to write to the CRDT project.</returns>
    public async Task<(int Changes, Func<Task>? WriteMiniLcm)> ApplyToLcm(long? sinceRow, IReadOnlySet<Guid> deletedElsewhere)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var (parts, grammaticalInfo) = sinceRow is { } row ? await FindChangedParts(db, row) : (MiniLcmParts.Everything(), []);
        AddParts(deletedElsewhere, parts);
        if (parts.IsEmpty) return (0, null);

        await parts.AddEntriesOfNewWritingSystems(crdt, lcm);
        var before = await parts.Read(lcm);
        var after = await parts.Read(crdt);
        if (after.WritingSystems is { } writingSystems) after = after with { WritingSystems = LcmWritingSystems.WithoutHidden(writingSystems, Cache) };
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
        if (after.WritingSystems is not null) LcmWritingSystems.Apply(after.WritingSystems, Cache);
        var withOtherEntrysInfo = after.Entries.SelectMany(entry => lcm.EntriesRepository.TryGetObject(entry.Id, out var lexEntry) ? lexEntry.AllSenses : [])
            .Where(sense => sense.MorphoSyntaxAnalysisRA is { } msa && msa.Owner != sense.Entry).ToDictionary(sense => sense.Guid);
        var moved = await EntityStore.FindMoved(db, withOtherEntrysInfo.Keys);
        RepairGrammaticalInfo([.. withOtherEntrysInfo.Values.Where(sense => moved.Contains(sense.Guid))], grammaticalInfo);
        await UpdateChangedEntries(db, sinceRow);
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

    /// <summary>
    /// liblcm loads most of what FW Lite changed straight from the database, so it doesn't notice that an entry has another
    /// modification date and maybe other homographs.
    /// </summary>
    private async Task UpdateChangedEntries(LcmCrdtDbContext db, long? sinceRow)
    {
        // The first of these is the end of the import. What was before that isn't a change to the project. The rows don't tell what
        // was first, because on another device they are in the order that they were synced in.
        var isFromLcm = $"json_extract(c.\"Metadata\", '$.ExtraMetadata.{CrdtObjectStore.MetadataKey}') IS NOT NULL";
        var changed = await db.Database.SqlQueryRaw<ChangedEntry>(
            $$"""
            WITH "Changed" AS (
                SELECT ce."EntityId", MAX(c."DateTime") AS "Time" FROM "ChangeEntities" ce JOIN "Commits" c ON c."Id" = ce."CommitId"
                WHERE c.rowid > {0} AND c."DateTime" > (SELECT MIN(c."DateTime") FROM "Commits" c WHERE {{isFromLcm}}) AND NOT ({{isFromLcm}}) GROUP BY ce."EntityId")
            SELECT "EntryId" AS "Id", MAX("Time") AS "Time" FROM (
                SELECT e."Id" AS "EntryId", "Time" FROM "Changed" JOIN "Entry" e ON e."Id" = "EntityId"
                UNION ALL SELECT s."EntryId", "Time" FROM "Changed" JOIN "Sense" s ON s."Id" = "EntityId"
                UNION ALL SELECT s."EntryId", "Time" FROM "Changed" JOIN "ExampleSentence" x ON x."Id" = "EntityId" JOIN "Sense" s ON s."Id" = x."SenseId")
            GROUP BY "EntryId"
            """, sinceRow ?? 0).ToListAsync();
        var entries = changed.Where(entry => lcm.EntriesRepository.TryGetObject(entry.Id, out _)).ToDictionary(entry => lcm.EntriesRepository.GetObject(entry.Id), entry => entry.Time);
        if (entries.Count == 0) return;

        var forms = new HashSet<string>();
        foreach (var ids in entries.Keys.Select(entry => entry.Guid).Chunk(500))
        {
            // Also what it was before, for those that were homographs until now
            forms.UnionWith(await db.Database.SqlQueryRaw<string>(
                $"""
                SELECT DISTINCT form.value AS "Value" FROM "Snapshots" s, json_each(s."Entity", '$.Obj.LexemeForm') form WHERE s."EntityId" IN ({Parameters(ids.Length)})
                UNION SELECT DISTINCT form.value FROM "Snapshots" s, json_each(s."Entity", '$.Obj.CitationForm') form WHERE s."EntityId" IN ({Parameters(ids.Length)})
                """, [.. ids.Cast<object>()]).ToListAsync());
        }
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Update changed entries", "Revert changed entries", Cache.ActionHandlerAccessor, () =>
        {
            foreach (var (entry, time) in entries)
            {
                // liblcm has no more than milliseconds
                var modified = new DateTime(time.Ticks - time.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc).ToLocalTime();
                if (modified > entry.DateModified) entry.DateModified = modified;
                lcm.EntriesRepository.CorrectHomographNumbers(entry);
            }
            foreach (var form in forms)
            {
                foreach (var entry in lcm.EntriesRepository.GetHomographs(form).ToList()) lcm.EntriesRepository.CorrectHomographNumbers(entry);
            }
        });
    }

    private void AddParts(IEnumerable<Guid> ids, MiniLcmParts parts)
    {
        var objects = Cache.ServiceLocator.GetInstance<ICmObjectRepository>();
        foreach (var id in ids)
        {
            if (objects.TryGetObject(id, out var obj)) AddPart(obj, parts);
        }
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
                CASE s."TypeName" WHEN 'GrammaticalInfo' THEN json_extract(s."Entity", '$.Obj.OwnerId') ELSE json_extract(s."Entity", '$.Obj.EntryId') END AS "EntryId",
                json_extract(s."Entity", '$.Obj.SenseId') AS "SenseId",
                json_extract(s."Entity", '$.Obj.ComplexFormEntryId') AS "ComplexFormId",
                json_extract(s."Entity", '$.Obj.Details.GrammaticalInfoId') AS "GrammaticalInfoId"
            FROM "Snapshots" s
            WHERE s."TypeName" IN ('Entry', 'Sense', 'GrammaticalInfo', 'ExampleSentence', 'ComplexFormComponent', 'WritingSystem', 'Publication',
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

    private sealed record ChangedEntry(Guid Id, DateTime Time);

    private sealed record ChangedEntity(Guid Id, string Type, string? EntryId, string? SenseId, string? ComplexFormId, string? GrammaticalInfoId);
}
