using LcmCrdt;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using MiniLcm.Models.Lcm;
using MiniLcm.SyncHelpers;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>What a save has for <see cref="SenseStore"/>.</summary>
/// <param name="Ids">The objects that <see cref="SenseStore"/> keeps, so they must not be stored as <see cref="LcmObject"/>s.</param>
/// <param name="Parents">The new parent of each sense whose owner was saved. Null for a sense of the entry itself.</param>
internal sealed record SenseCommit(ObjectStoreCommit Commit, HashSet<Guid> Ids, Dictionary<Guid, Guid?> Parents);

/// <summary>
/// Keeps liblcm's senses (LexSense) and the entries' grammatical info (MSAs, with the feature structures they own) as FW Lite's
/// <see cref="Sense"/> and as <see cref="GrammaticalInfo"/>, instead of as <see cref="LcmObject"/>s.
/// </summary>
internal sealed class SenseStore(DataModel dataModel)
{
    private const string Senses = "Senses";
    private const string MorphoSyntaxAnalyses = "MorphoSyntaxAnalyses";

    private static readonly Dictionary<string, FwGrammaticalInfoKind> Kinds = new()
    {
        [MoStemMsaTags.kClassName] = FwGrammaticalInfoKind.Stem,
        [MoInflAffMsaTags.kClassName] = FwGrammaticalInfoKind.InflectionalAffix,
        [MoDerivAffMsaTags.kClassName] = FwGrammaticalInfoKind.DerivationalAffix,
        [MoDerivStepMsaTags.kClassName] = FwGrammaticalInfoKind.DerivationalStep,
        [MoUnclassifiedAffixMsaTags.kClassName] = FwGrammaticalInfoKind.UnclassifiedAffix,
    };
    private static readonly Dictionary<FwGrammaticalInfoKind, string> ClassNames = Kinds.ToDictionary(k => k.Value, k => k.Key);
    private static readonly Dictionary<Guid, StoredObject> OwnsNothing = [];

    private readonly LcmFieldMapper _mapper = new(new LcmTexts());
    /// <summary>
    /// The <see cref="GrammaticalInfo"/> of each object that is one or is inside of one, because liblcm can save each on its
    /// own. An MSA that isn't here belongs to a compound rule and not to an entry, so it's an <see cref="LcmObject"/>.
    /// </summary>
    private readonly Dictionary<Guid, Guid> _infoByPart = [];

    public void SetCustomFields(IEnumerable<LcmCustomField> fields) =>
        _mapper.CustomFields = fields.Where(field => field.ClassName == LexSenseTags.kClassName).ToDictionary(field => field.Name);

    #region Load

    /// <param name="others">The objects that aren't kept here.</param>
    /// <returns>The objects for liblcm, and the changes for what had to be repaired after a merge.</returns>
    public async Task<(List<LcmObject> Objects, List<IChange> Repairs)> Read(LcmCrdtDbContext db, IReadOnlyCollection<LcmObject> others)
    {
        var senses = await db.Senses.ToDictionaryAsync(sense => sense.Id);
        var infos = await db.GrammaticalInfo.ToListAsync();
        var parents = await FindParents(senses);
        var objects = new List<LcmObject>();
        var repairs = new List<IChange>();
        var entryIds = others.Where(obj => obj is { IsDeleted: false, ClassName: LexEntryTags.kClassName }).Select(obj => obj.ObjectId).ToHashSet();
        var users = senses.Values.Where(sense => sense.Details?.GrammaticalInfoId is not null).ToLookup(sense => sense.Details!.GrammaticalInfoId!.Value);
        var elsewhere = infos.Where(info => users[info.Id].Any() && users[info.Id].All(sense => sense.EntryId != info.EntryId)).ToList();
        var moved = await FindMoved(db, elsewhere.SelectMany(info => users[info.Id]).Select(sense => sense.Id));
        foreach (var info in elsewhere)
        {
            // FW Lite can move a sense to another entry without this. If only some of its senses moved, liblcm makes a copy.
            var user = users[info.Id].Where(sense => moved.Contains(sense.Id)).MinBy(sense => sense.Id);
            if (user is null || !entryIds.Contains(user.EntryId)) continue;
            var before = info.Copy();
            info.EntryId = user.EntryId;
            repairs.Add(Edit(before, info)!);
        }

        var infoEntries = infos.ToDictionary(info => info.Id, info => info.EntryId);
        var owners = others.Where(obj => obj is { IsDeleted: false, OwnerId: not null }).Select(obj => obj.OwnerId!.Value)
            .Concat(parents.Values.OfType<Guid>()).ToHashSet();
        foreach (var sense in senses.Values)
        {
            var parent = parents[sense.Id];
            if (parent != sense.Details?.ParentSenseId)
                repairs.Add(EditDetails(sense.Id, sense.Details, (sense.Details ?? new()) with { ParentSenseId = parent })!);
            var ownerId = parent ?? sense.EntryId;
            if (parent is null && !entryIds.Contains(ownerId) && (sense.Details is not null || owners.Contains(sense.Id)))
            {
                // Someone moved the sense to an entry that liblcm doesn't have yet. It starts in another entry, so that liblcm
                // moves it when it gets the new one. Otherwise it would make the sense again, without what FW Lite doesn't know.
                ownerId = sense.Details?.GrammaticalInfoId is { } infoId && infoEntries.TryGetValue(infoId, out var infoEntry) && entryIds.Contains(infoEntry)
                    ? infoEntry
                    : entryIds.DefaultIfEmpty(ownerId).Min();
            }
            objects.Add(ToLcmObject(ToStored(sense, ownerId), new LcmOwner(ownerId, Senses, LcmFieldKind.Sequence, sense.Order)));
        }

        _infoByPart.Clear();
        foreach (var info in infos)
        {
            var stored = ToStored(info);
            var infoOwners = new Dictionary<Guid, LcmOwner> {[info.Id] = new(info.EntryId, MorphoSyntaxAnalyses, LcmFieldKind.Collection, 0) };
            foreach (var obj in stored)
            {
                foreach (var field in obj.Fields.Where(field => field.IsOwning))
                {
                    var kind = field.Kind == StoredFieldKind.OwningAtomic ? LcmFieldKind.Atomic : LcmFieldKind.Collection;
                    foreach (var target in field.Targets) infoOwners[target] =new LcmOwner(obj.Id, field.Name, kind, 0);
                }
                objects.Add(ToLcmObject(obj, infoOwners[obj.Id]));
                _infoByPart[obj.Id] = info.Id;
            }
        }
        return (objects, repairs);
    }

    /// <summary>
    /// The senses that have ever been in another entry. Projects also have senses that were always in another entry than their
    /// grammatical info. Those stay as they are, because opening a project may not change what nobody touched.
    /// </summary>
    public static async Task<HashSet<Guid>> FindMoved(LcmCrdtDbContext db, IEnumerable<Guid> senseIds)
    {
        var moved = new HashSet<Guid>();
        foreach (var ids in senseIds.Chunk(500))
        {
            var parameters = string.Join(", ", Enumerable.Range(0, ids.Length).Select(i => $"{{{i}}}"));
            moved.UnionWith(await db.Database.SqlQueryRaw<Guid>(
                $"""
                SELECT "EntityId" AS "Value" FROM "Snapshots" WHERE "EntityId" IN ({parameters})
                GROUP BY "EntityId" HAVING COUNT(DISTINCT json_extract("Entity", '$.Obj.EntryId')) > 1
                """, [.. ids.Cast<object>()]).ToListAsync());
        }
        return moved;
    }

    /// <summary>
    /// The parent each sense really has. FW Lite knows nothing of subsenses, so it can delete a sense and leave its subsenses.
    /// Those then go to the nearest parent that is still there, because deleting data nobody chose to delete is worse. Two
    /// people can also each have moved one of two senses into the other.
    /// </summary>
    private async Task<Dictionary<Guid, Guid?>> FindParents(Dictionary<Guid, Sense> senses)
    {
        var parents = new Dictionary<Guid, Guid?>();
        foreach (var sense in senses.Values)
        {
            var parent = sense.Details?.ParentSenseId;
            var visited = new HashSet<Guid>();
            while (parent is { } id && !senses.ContainsKey(id))
                parent = visited.Add(id) ? (await dataModel.GetLatest<Sense>(id))?.Details?.ParentSenseId : null;
            parents[sense.Id] = parent is { } found && senses[found].EntryId == sense.EntryId ? parent : null;
        }
        // In the order of the ids, so every device breaks a circle at the same place
        foreach (var id in senses.Keys.Order())
        {
            var visited = new HashSet<Guid>();
            var parent = parents[id];
            while (parent is { } next && next != id && visited.Add(next)) parent = parents[next];
            if (parent == id) parents[id] = null;
        }
        return parents;
    }

    #endregion

    #region Save

    public SenseCommit Analyze(ObjectStoreCommit commit)
    {
        var ids = new HashSet<Guid>();
        var parents = new Dictionary<Guid, Guid?>();
        var saved = commit.Saved.ToDictionary(obj => obj.Id);
        foreach (var obj in commit.Saved)
        {
            var isSense = obj.ClassName == LexSenseTags.kClassName;
            if (isSense) ids.Add(obj.Id);
            if (!isSense && obj.ClassName != LexEntryTags.kClassName) continue;
            foreach (var target in Targets(obj, Senses))
            {
                ids.Add(target);
                parents[target] = isSense ? obj.Id : null;
            }
            foreach (var target in Targets(obj, MorphoSyntaxAnalyses))
            {
                ids.Add(target);
                _infoByPart[target] = target;
            }
        }

        var queue = new Queue<(StoredObject Object, Guid InfoId)>();
        foreach (var obj in commit.Saved)
        {
            if (_infoByPart.TryGetValue(obj.Id, out var infoId)) queue.Enqueue((obj, infoId));
        }
        while (queue.TryDequeue(out var item))
        {
            ids.Add(item.Object.Id);
            foreach (var part in item.Object.Fields.Where(field => field.IsOwning).SelectMany(field => field.Targets))
            {
                ids.Add(part);
                _infoByPart[part] = item.InfoId;
                if (saved.TryGetValue(part, out var obj)) queue.Enqueue((obj, item.InfoId));
            }
        }
        return new SenseCommit(commit, ids, parents);
    }

    /// <summary>The details of new senses, so FW Lite's data for a sense can be created together with them.</summary>
    public Dictionary<Guid, SenseDetails> ReadDetails(SenseCommit commit)
    {
        var details = new Dictionary<Guid, SenseDetails>();
        foreach (var obj in SavedSenses(commit))
        {
            if (commit.Parents.TryGetValue(obj.Id, out var parent) && ReadDetails(obj, null, parent) is { } value) details.Add(obj.Id, value);
        }
        return details;
    }

    /// <summary>What is left to change after FW Lite's part was saved. The changes in one list have to stay together.</summary>
    /// <param name="isImport">The project is new, so nobody else can have changed anything.</param>
    /// <param name="isInMiniLcm">Whether FW Lite's part was saved. If not, it can have changes liblcm doesn't know yet.</param>
    public async Task<List<List<IChange>>> FindChanges(LcmCrdtDbContext db, SenseCommit commit, bool isImport, bool isInMiniLcm)
    {
        var deleted = commit.Commit.Deleted.ToHashSet();
        var parts = commit.Commit.Saved.Where(obj => commit.Ids.Contains(obj.Id)).ToDictionary(obj => obj.Id);
        var infoIds = parts.Keys.Where(_infoByPart.ContainsKey).Select(id => _infoByPart[id]).Except(deleted).ToList();
        var savedSenses = SavedSenses(commit).ToDictionary(obj => obj.Id);
        var infos = await Load(db.GrammaticalInfo, [.. infoIds, .. savedSenses.Values.SelectMany(obj => Targets(obj, "MorphoSyntaxAnalysis"))]);
        var senses = await Load(db.Senses, savedSenses.Keys.Union(commit.Parents.Keys).Except(deleted));

        var changes = new List<List<IChange>>();
        var otherPartOfSpeech = new HashSet<Guid>();
        var entryIds = new HashSet<Guid>();
        foreach (var id in infoIds)
        {
            var before = infos.GetValueOrDefault(id);
            var after = ReadInfo(id, before, parts);
            infos[id] = after;
            if (before is null) changes.Add([new CreateGrammaticalInfoChange(after)]);
            else if (Edit(before, after) is { } edit) changes.Add([edit]);
            if (before is null || before.GetPartOfSpeechId() == after.GetPartOfSpeechId()) continue;
            otherPartOfSpeech.Add(id);
            entryIds.UnionWith([before.EntryId, after.EntryId]);
        }
        // liblcm doesn't say that these senses changed
        foreach (var sense in await db.Senses.Where(sense => entryIds.Contains(sense.EntryId)).ToListAsync())
        {
            if (sense.Details?.GrammaticalInfoId is { } infoId && otherPartOfSpeech.Contains(infoId)) senses.TryAdd(sense.Id, sense);
        }

        var missing = savedSenses.Keys.Except(senses.Keys).Except(deleted).ToList();
        if (missing.Count > 0) throw new InvalidOperationException($"Sense {missing[0]} is new, and isn't in FW Lite's data");
        foreach (var before in senses.Values)
        {
            var saved = savedSenses.GetValueOrDefault(before.Id);
            var parent = commit.Parents.TryGetValue(before.Id, out var newParent) ? newParent : before.Details?.ParentSenseId;
            var after = saved is null ? (before.Details ?? new()) with { ParentSenseId = parent } : ReadDetails(saved, before.Details, parent) ?? new();
            var infoId = after.GrammaticalInfoId;
            var partOfSpeechId = infoId is { } id ? infos.GetValueOrDefault(id)?.GetPartOfSpeechId() : null;

            var group = new List<IChange>();
            if (saved is not null) group.AddRange(await FindOtherChanges(db, before, saved));
            // Always both, so that someone else's change can't replace only one. If they then differ, FW Lite changed it.
            var setBoth = (!isImport && infoId != before.Details?.GrammaticalInfoId)
                || (infoId is { } sameId && otherPartOfSpeech.Contains(sameId))
                || (saved is not null && isInMiniLcm && partOfSpeechId != before.PartOfSpeechId);
            if (setBoth) group.Add(new SetPartOfSpeechChange(before.Id, partOfSpeechId));
            if (EditDetails(before.Id, before.Details, after, withGrammaticalInfo: setBoth) is { } edit) group.Add(edit);
            if (group.Count > 0) changes.Add(group);
        }

        // Last, because nothing may use them any more
        foreach (var ids in deleted.Chunk(500))
        {
            foreach (var id in await db.Senses.Where(sense => ids.Contains(sense.Id)).Select(sense => sense.Id).ToListAsync())
                changes.Add([new DeleteChange<Sense>(id)]);
            foreach (var id in await db.GrammaticalInfo.Where(info => ids.Contains(info.Id)).Select(info => info.Id).ToListAsync())
                changes.Add([new DeleteChange<GrammaticalInfo>(id)]);
        }
        return changes;
    }

    /// <summary>
    /// Nothing may be lost without anyone noticing, so this fails the save if what is stored now isn't what liblcm saved.
    /// </summary>
    /// <param name="isInMiniLcm">Whether FW Lite's part was saved, which has the place of the senses.</param>
    public async Task Verify(LcmCrdtDbContext db, SenseCommit commit, bool isInMiniLcm)
    {
        var parts = commit.Commit.Saved.Where(obj => commit.Ids.Contains(obj.Id)).ToDictionary(obj => obj.Id);
        var savedSenses = SavedSenses(commit).ToList();
        var senses = await Load(db.Senses, savedSenses.Select(obj => obj.Id).Union(commit.Parents.Keys));
        var infos = await Load(db.GrammaticalInfo, parts.Keys.Select(id => _infoByPart.GetValueOrDefault(id, id)).Except(senses.Keys));
        var stored = senses.Values.Select(sense => ToStored(sense, sense.Details?.ParentSenseId ?? sense.EntryId))
            .Concat(infos.Values.SelectMany(ToStored)).ToDictionary(obj => obj.Id);

        foreach (var obj in parts.Values)
        {
            if (!stored.TryGetValue(obj.Id, out var actual)) throw new InvalidDataException($"The {obj.ClassName} {obj.Id} would be lost");
            var differences = LcmXml.Differences(obj, actual);
            if (actual.OwnerId != obj.OwnerId && (isInMiniLcm || obj.ClassName != LexSenseTags.kClassName)) differences.Add("owner");
            if (differences.Count > 0)
                throw new InvalidDataException($"The {obj.ClassName} {obj.Id} can't be stored without losing data in '{string.Join("', '", differences)}'");
        }
        if (!isInMiniLcm) return;
        foreach (var owner in commit.Commit.Saved.Where(obj => obj.ClassName is LexEntryTags.kClassName or LexSenseTags.kClassName))
        {
            var children = Targets(owner, Senses);
            if (!children.OrderBy(id => senses[id].Order).SequenceEqual(children))
                throw new InvalidDataException($"The senses of the {owner.ClassName} {owner.Id} would get another order");
        }
    }

    /// <summary>FW Lite's own fields, which it only lacks if liblcm saves before it has FW Lite's data.</summary>
    private async Task<List<IChange>> FindOtherChanges(LcmCrdtDbContext db, Sense before, StoredObject saved)
    {
        var changes = new List<IChange>();
        var after = new Sense
        {
            Gloss = _mapper.ReadTexts(saved.Fields.Where(field => field.Name == nameof(Sense.Gloss))) ?? new(),
            Definition = _mapper.ReadRichTexts(saved.Fields.Where(field => field.Name == nameof(Sense.Definition))) ?? new(),
        };
        if (SenseSync.SenseDiffToUpdate(before, after) is { } update) changes.Add(new JsonPatchChange<Sense>(before.Id, update.Patch));

        var domains = Targets(saved, nameof(Sense.SemanticDomains));
        var added = domains.Except(before.SemanticDomains.Select(domain => domain.Id)).ToList();
        if (added.Count > 0)
        {
            foreach (var domain in await db.SemanticDomains.Where(domain => added.Contains(domain.Id)).ToListAsync())
                changes.Add(new AddSemanticDomainChange(domain, before.Id));
        }
        changes.AddRange(before.SemanticDomains.Where(domain => !domains.Contains(domain.Id)).Select(domain => new RemoveSemanticDomainChange(domain.Id, before.Id)));
        return changes;
    }

    private static EditFieldsChange<Sense>? EditDetails(Guid id, SenseDetails? before, SenseDetails after, bool withGrammaticalInfo = false)
    {
        var edit = FieldEdits.Diff(before, after);
        if (withGrammaticalInfo)
        {
            var same = new SenseDetails { GrammaticalInfoId = after.GrammaticalInfoId };
            edit = FieldEdits.Diff(before is null ? null : before with { GrammaticalInfoId = Guid.Empty }, after)
                ?? FieldEdits.Diff(null, same);
        }
        return edit is null ? null : new EditFieldsChange<Sense>(id, new() { [nameof(Sense.Details)] = edit.Value });
    }

    private static EditFieldsChange<GrammaticalInfo>? Edit(GrammaticalInfo before, GrammaticalInfo after)
    {
        var fields = new Dictionary<string, System.Text.Json.JsonElement>();
        if (FieldEdits.Diff<Guid?>(before.EntryId, after.EntryId) is { } entryId) fields.Add(nameof(GrammaticalInfo.EntryId), entryId);
        if (FieldEdits.Diff(before.Details, after.Details) is { } details) fields.Add(nameof(GrammaticalInfo.Details), details);
        return fields.Count == 0 ? null : new EditFieldsChange<GrammaticalInfo>(before.Id, fields);
    }

    private GrammaticalInfo ReadInfo(Guid id, GrammaticalInfo? before, Dictionary<Guid, StoredObject> saved)
    {
        var objects = before is null ? [] : ToStored(before).ToDictionary(obj => obj.Id);
        foreach (var (partId, obj) in saved) objects[partId] = obj;
        var root = objects[id];
        return new GrammaticalInfo
        {
            Id = id,
            EntryId = root.OwnerId ?? throw new InvalidDataException($"The {root.ClassName} {id} has no entry"),
            Kind = Kinds[root.ClassName],
            Details = _mapper.Read(root, before?.Details, objects),
        };
    }

    private SenseDetails? ReadDetails(StoredObject obj, SenseDetails? before, Guid? parent)
    {
        var details = _mapper.Read(obj, before, OwnsNothing) with { ParentSenseId = parent, CustomFields = _mapper.ReadCustomFields(obj) };
        return details == new SenseDetails() ? null : details;
    }

    private static IEnumerable<StoredObject> SavedSenses(SenseCommit commit) => commit.Commit.Saved.Where(obj => obj.ClassName == LexSenseTags.kClassName);

    private static async Task<Dictionary<Guid, T>> Load<T>(IQueryable<T> table, IEnumerable<Guid> ids) where T : IObjectWithId
    {
        var result = new Dictionary<Guid, T>();
        foreach (var chunk in ids.Distinct().Chunk(500))
        {
            foreach (var item in await table.Where(item => chunk.Contains(EF.Property<Guid>(item, nameof(IObjectWithId.Id)))).ToListAsync()) result.Add(item.Id, item);
        }
        return result;
    }

    #endregion

    private StoredObject ToStored(Sense sense, Guid ownerId)
    {
        var fields = new List<StoredField>();
        LcmFieldMapper.WriteTexts(nameof(Sense.Gloss), sense.Gloss, fields);
        _mapper.WriteRichTexts(nameof(Sense.Definition), sense.Definition, fields);
        if (sense.SemanticDomains.Count > 0)
            fields.Add(StoredField.Objects(nameof(Sense.SemanticDomains), StoredFieldKind.ReferenceCollection, [.. sense.SemanticDomains.Select(domain => domain.Id).Distinct()]));
        if (sense.Details is { } details)
        {
            _mapper.Write(details, sense.Id, fields, []);
            if (details.CustomFields is { } customFields) _mapper.WriteCustomFields(customFields, fields);
        }
        return new StoredObject(sense.Id, LexSenseTags.kClassName, ownerId, fields);
    }

    /// <returns>First the MSA itself, and each object after its owner.</returns>
    private List<StoredObject> ToStored(GrammaticalInfo info)
    {
        var fields = new List<StoredField>();
        var owned = new List<StoredObject>();
        _mapper.Write(info.Details, info.Id, fields, owned);
        return [new StoredObject(info.Id, ClassNames[info.Kind], info.EntryId, fields), .. owned];
    }

    private static LcmObject ToLcmObject(StoredObject stored, LcmOwner owner)
    {
        var obj = new LcmObject
        {
            ObjectId = stored.Id,
            ClassName = stored.ClassName,
            OwnerId = owner.ObjectId,
            OwnerField = owner.Field,
            OwnerKind = owner.Kind,
            OwnerOrder = owner.Order,
        };
        foreach (var field in stored.Fields)
        {
            switch (field.Kind)
            {
                case StoredFieldKind.Value: obj.Values.Add(field.Name, field.Xml); break;
                case StoredFieldKind.MultiAlt:
                    if (!obj.Alternatives.TryGetValue(field.Name, out var texts)) obj.Alternatives.Add(field.Name, texts = []);
                    texts.Add(field.Alt, field.Xml);
                    break;
                case StoredFieldKind.ReferenceAtomic or StoredFieldKind.ReferenceCollection or StoredFieldKind.ReferenceSequence:
                    var kind = field.Kind switch
                    {
                        StoredFieldKind.ReferenceAtomic => LcmFieldKind.Atomic,
                        StoredFieldKind.ReferenceSequence => LcmFieldKind.Sequence,
                        _ => LcmFieldKind.Collection,
                    };
                    obj.References.Add(field.Name, new LcmReferences(kind, [.. field.Targets.Select((target, i) => new LcmReference(target, kind == LcmFieldKind.Sequence ? i : 0))]));
                    break;
            }
        }
        return obj;
    }

    private static IReadOnlyList<Guid> Targets(StoredObject obj, string field) => obj.Fields.FirstOrDefault(f => f.Name == field)?.Targets ?? [];
}
