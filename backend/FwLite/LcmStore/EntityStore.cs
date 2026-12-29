using System.Text.Json;
using LcmCrdt;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>An object that <see cref="EntityStore"/> keeps.</summary>
/// <param name="Root">The object that has the entity. Another one than this for a part, such as a feature structure.</param>
internal sealed record KnownObject(string ClassName, EntityKind Kind, Guid Root);

/// <summary>What a save has for <see cref="EntityStore"/>.</summary>
/// <param name="Known">The saved objects that it keeps, with their parts.</param>
/// <param name="Left">Objects that were another kind of entity before.</param>
internal sealed record EntityCommit(ObjectStoreCommit Commit, Dictionary<Guid, KnownObject> Known, List<(EntityKind Kind, Guid Id)> Left);

/// <summary>
/// Keeps liblcm's objects as entities with a property for each field: FW Lite's own ones, such as <see cref="Entry"/>, and those
/// that are <see cref="ILcmEntity"/>. See <see cref="EntityKinds"/>. What FW Lite has of an object is only stored there.
/// </summary>
internal sealed class EntityStore(DataModel dataModel)
{
    private readonly LcmFieldMapper _mapper = new(new LcmTexts());
    private readonly Dictionary<Guid, KnownObject> _known = [];

    public void SetCustomFields(IEnumerable<LcmCustomField> fields) => _mapper.CustomFields = fields.ToLookup(field => field.ClassName);

    /// <summary>
    /// Entries and senses that someone deleted, but that something in the project still belongs or refers to. liblcm gets them
    /// anyway, because only it knows what else to do when one is deleted. <see cref="MiniLcmBridge"/> then deletes them there.
    /// </summary>
    public HashSet<Guid> DeletedElsewhere { get; } = [];

    #region Load

    /// <param name="others">The objects that aren't kept here.</param>
    /// <returns>The objects for liblcm, and the changes for what had to be repaired after a merge.</returns>
    public async Task<(List<LcmObject> Objects, List<IChange> Repairs)> Read(LcmCrdtDbContext db, IReadOnlyCollection<LcmObject> others)
    {
        _known.Clear();
        DeletedElsewhere.Clear();
        var rows = new Dictionary<EntityKind, List<EntityRow>>();
        foreach (var kind in EntityKinds.All) rows.Add(kind, await kind.Load(db, null));
        var repairs = await RepairParents(rows);
        var entryIds = rows[EntityKinds.Entry].Where(entry => entry.Details is not null).Select(entry => entry.Id).ToHashSet();
        repairs.AddRange(await RepairGrammaticalInfo(db, rows, entryIds));
        HostWhatIsInNewObjects(rows, entryIds);

        var objects = new List<LcmObject>();
        foreach (var (kind, items) in rows)
        {
            foreach (var row in items) Add(kind, row);
        }
        await AddDeletedElsewhere(db, objects, others, Add);
        return (objects, repairs);

        void Add(EntityKind kind, EntityRow row)
        {
            if (row.Details is null) return;
            foreach (var (obj, owner) in ToStored(kind, row))
            {
                objects.Add(ToLcmObject(obj, owner));
                _known[obj.Id] = new KnownObject(obj.ClassName, kind, row.Id);
            }
        }
    }

    /// <summary>
    /// Gives each sense the parent it really has. FW Lite knows nothing of subsenses, so it can delete a sense and leave its
    /// subsenses. Those then go to the nearest parent that is still there, because deleting data nobody chose to delete is
    /// worse. Two people can also each have moved one of two senses into the other.
    /// </summary>
    private async Task<List<IChange>> RepairParents(Dictionary<EntityKind, List<EntityRow>> rows)
    {
        var senses = rows[EntityKinds.Sense].ToDictionary(row => row.Id, row => (Sense)row.Entity);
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

        var repairs = new List<IChange>();
        Replace(rows, EntityKinds.Sense, row =>
        {
            var sense = (Sense)row.Entity;
            if (sense.Details is not { } before || before.ParentSenseId == parents[row.Id]) return row;
            sense.Details = before with { ParentSenseId = parents[row.Id] };
            repairs.Add(EntityKinds.Sense.Edit(row.Id, FieldEdits.Diff(before, sense.Details), [])!);
            return EntityKinds.Sense.ToRow(sense);
        });
        return repairs;
    }

    /// <summary>FW Lite can move a sense to another entry without its grammatical info. If only some of its senses moved, liblcm makes a copy.</summary>
    private static async Task<List<IChange>> RepairGrammaticalInfo(LcmCrdtDbContext db, Dictionary<EntityKind, List<EntityRow>> rows, HashSet<Guid> entryIds)
    {
        var users = rows[EntityKinds.Sense].Select(row => (Sense)row.Entity)
            .Where(sense => sense.Details?.GrammaticalInfoId is not null).ToLookup(sense => sense.Details!.GrammaticalInfoId!.Value);
        var elsewhere = rows[EntityKinds.GrammaticalInfo].Where(info => users[info.Id].Any() && users[info.Id].All(sense => sense.EntryId != info.Owner!.ObjectId))
            .Select(info => info.Id).ToHashSet();
        var moved = await FindMoved(db, elsewhere.SelectMany(info => users[info]).Select(sense => sense.Id));
        var repairs = new List<IChange>();
        Replace(rows, EntityKinds.GrammaticalInfo, row =>
        {
            if (!elsewhere.Contains(row.Id)) return row;
            var user = users[row.Id].Where(sense => moved.Contains(sense.Id)).MinBy(sense => sense.Id);
            if (user is null || !entryIds.Contains(user.EntryId)) return row;
            var after = row with { Owner = row.Owner! with { ObjectId = user.EntryId } };
            repairs.Add(EntityKinds.GrammaticalInfo.Save(row, row.Id, row.ClassName, after.Owner, row.Details!)!);
            return after;
        });
        return repairs;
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
            moved.UnionWith(await db.Database.SqlQueryRaw<Guid>(
                $"""
                SELECT "EntityId" AS "Value" FROM "Snapshots" WHERE "EntityId" IN ({Parameters(ids.Length)})
                GROUP BY "EntityId" HAVING COUNT(DISTINCT json_extract("Entity", '$.Obj.EntryId')) > 1
                """, [.. ids.Cast<object>()]).ToListAsync());
        }
        return moved;
    }

    /// <summary>
    /// FW Lite can move a sense or an example to an entry or a sense that liblcm doesn't have yet. It starts somewhere else, so
    /// that liblcm moves it when it gets the new one. Otherwise it would make it again, without what FW Lite doesn't know.
    /// </summary>
    private static void HostWhatIsInNewObjects(Dictionary<EntityKind, List<EntityRow>> rows, HashSet<Guid> entryIds)
    {
        var infoEntries = rows[EntityKinds.GrammaticalInfo].ToDictionary(row => row.Id, row => row.Owner!.ObjectId);
        var senseIds = rows[EntityKinds.Sense].Where(row => row.Details is not null).Select(row => row.Id).ToHashSet();
        Replace(rows, EntityKinds.Sense, row =>
        {
            if (row.Details is not SenseDetails details || details.ParentSenseId is not null || entryIds.Count == 0 || entryIds.Contains(row.Owner!.ObjectId)) return row;
            var host = details.GrammaticalInfoId is { } info && infoEntries.TryGetValue(info, out var entry) && entryIds.Contains(entry) ? entry : entryIds.Min();
            return row with { Owner = row.Owner with { ObjectId = host } };
        });
        Replace(rows, EntityKinds.Example, row => row.Details is null || senseIds.Count == 0 || senseIds.Contains(row.Owner!.ObjectId)
            ? row
            : row with { Owner = row.Owner with { ObjectId = senseIds.Min() } });
    }

    private static void Replace(Dictionary<EntityKind, List<EntityRow>> rows, EntityKind kind, Func<EntityRow, EntityRow> replace) =>
        rows[kind] = rows[kind].ConvertAll(row => replace(row));

    private async Task AddDeletedElsewhere(LcmCrdtDbContext db, List<LcmObject> objects, IReadOnlyCollection<LcmObject> others, Action<EntityKind, EntityRow> add)
    {
        var tried = new HashSet<Guid>();
        while (true)
        {
            var missing = FindMissing([.. objects, .. others.Where(obj => !obj.IsDeleted)]);
            missing.ExceptWith(tried);
            if (missing.Count == 0) return;
            tried.UnionWith(missing);

            var found = new List<MissingEntity>();
            foreach (var chunk in missing.Chunk(500))
            {
                found.AddRange(await db.Database.SqlQueryRaw<MissingEntity>(
                    $"""
                    SELECT DISTINCT "EntityId" AS "Id", "TypeName" AS "Type" FROM "Snapshots"
                    WHERE "EntityId" IN ({Parameters(chunk.Length)}) AND "TypeName" IN ('{nameof(Entry)}', '{nameof(Sense)}')
                    """, [.. chunk.Cast<object>()]).ToListAsync());
            }
            foreach (var (id, type) in found)
            {
                if (type == nameof(Entry))
                {
                    if (await dataModel.GetLatest<Entry>(id) is not { Details: not null, DeletedAt: not null } entry) continue;
                    add(EntityKinds.Entry, EntityKinds.Entry.ToRow(entry));
                }
                else
                {
                    if (await dataModel.GetLatest<Sense>(id) is not { Details: not null, DeletedAt: not null } sense) continue;
                    var row = EntityKinds.Sense.ToRow(sense);
                    // Not in its parent, which can be gone for good. If the entry is deleted too, the next round finds that.
                    add(EntityKinds.Sense, row with { Owner = row.Owner! with { ObjectId = sense.EntryId } });
                }
                DeletedElsewhere.Add(id);
            }
        }
    }

    private sealed record MissingEntity(Guid Id, string Type);

    /// <summary>The objects that aren't there although something is in them, or something that liblcm loads refers to them.</summary>
    private static HashSet<Guid> FindMissing(List<LcmObject> objects)
    {
        var missing = objects.Select(obj => obj.OwnerId).OfType<Guid>().ToHashSet();
        var children = objects.Where(obj => obj.OwnerId is not null).ToLookup(obj => obj.OwnerId!.Value);
        var queue = new Queue<LcmObject>(objects.Where(obj => obj.OwnerId is null));
        var visited = new HashSet<Guid>();
        while (queue.TryDequeue(out var obj))
        {
            if (!visited.Add(obj.ObjectId)) continue;
            foreach (var references in obj.References.Values) missing.UnionWith(references.Items.Select(item => item.Target));
            foreach (var child in children[obj.ObjectId]) queue.Enqueue(child);
        }
        missing.ExceptWith(objects.Select(obj => obj.ObjectId));
        return missing;
    }

    #endregion

    #region Save

    public EntityCommit Analyze(ObjectStoreCommit commit)
    {
        var saved = commit.Saved.ToDictionary(obj => obj.Id);
        var known = new Dictionary<Guid, KnownObject>();
        var left = new List<(EntityKind, Guid)>();
        var visited = new HashSet<Guid>();
        // Each object after its owner, if that is saved too
        var queue = new Queue<(StoredObject Object, string? OwnerField)>(
            commit.Saved.Where(obj => obj.OwnerId is not { } owner || !saved.ContainsKey(owner)).Select(obj => (obj, (string?)null)));
        while (queue.TryDequeue(out var item))
        {
            var (obj, ownerField) = item;
            if (!visited.Add(obj.Id)) continue;
            var before = _known.GetValueOrDefault(obj.Id);
            var owner = obj.OwnerId is { } ownerId ? known.GetValueOrDefault(ownerId) ?? _known.GetValueOrDefault(ownerId) : null;
            KnownObject? now;
            // Only the owner says which field it's in. If that isn't saved, the object is where it was.
            if (ownerField is null && before is not null) now = before;
            else if (owner is not null && ownerField is not null && (owner.Root != obj.OwnerId || owner.Kind.Holds(ownerField))) now = new KnownObject(obj.ClassName, owner.Kind, owner.Root);
            else now = EntityKinds.Find(obj.ClassName, owner?.ClassName) is { } kind ? new KnownObject(obj.ClassName, kind, obj.Id) : null;

            if (now is not null) known[obj.Id] = now;
            if (before is not null && before.Root == obj.Id && now?.Kind != before.Kind) left.Add((before.Kind, obj.Id));
            foreach (var field in obj.Fields.Where(field => field.IsOwning))
            {
                foreach (var target in field.Targets)
                {
                    if (saved.TryGetValue(target, out var child)) queue.Enqueue((child, field.Name));
                }
            }
        }
        if (saved.Values.FirstOrDefault(obj => !visited.Contains(obj.Id)) is { } lost) throw new InvalidDataException($"The {lost.ClassName} {lost.Id} isn't in any field of its owner");
        return new EntityCommit(commit, known, left);
    }

    /// <summary>After the save succeeded.</summary>
    public void Accept(EntityCommit commit)
    {
        foreach (var (_, id) in commit.Left) _known.Remove(id);
        foreach (var (id, known) in commit.Known) _known[id] = known;
    }

    /// <summary>Whether the object must not be stored as an <see cref="LcmObject"/>.</summary>
    public bool Keeps(EntityCommit commit, Guid id) => Find(commit, id) is not null;

    public List<Guid> EntriesAmong(IEnumerable<Guid> ids) => [.. ids.Where(id => _known.GetValueOrDefault(id) is { } known && known.Kind == EntityKinds.Entry && known.Root == id)];

    private KnownObject? Find(EntityCommit commit, Guid id) =>
        commit.Known.GetValueOrDefault(id) ?? (commit.Left.Any(left => left.Id == id) ? null : _known.GetValueOrDefault(id));

    /// <summary>
    /// Adds the objects that moved without a change of their own, if FW Lite has part of them. When an entry gets another lexeme
    /// form, FW Lite's text is that of the new one, so the old one needs its text back. Has to be done before FW Lite's data changes.
    /// </summary>
    public async Task<EntityCommit> Complete(LcmCrdtDbContext db, EntityCommit commit)
    {
        var saved = commit.Commit.Saved.Select(obj => obj.Id).ToHashSet();
        var places = FindPlaces(commit).Where(place => !saved.Contains(place.Key) && place.Value.Kind is LcmEntityKind { ValuesDependOnField: true }).ToDictionary();
        var added = new List<StoredObject>();
        foreach (var group in places.GroupBy(place => place.Value.Kind))
        {
            foreach (var row in await group.Key.Load(db, [.. group.Select(place => place.Key)]))
            {
                if (places[row.Id].Field.Name != row.Owner?.Field) added.AddRange(ToStored(group.Key, row).Select(obj => obj.Object));
            }
        }
        if (added.Count == 0) return commit;
        var known = new Dictionary<Guid, KnownObject>(commit.Known);
        foreach (var obj in added) known[obj.Id] = _known[obj.Id];
        var (all, deleted) = (commit.Commit, commit.Commit.Deleted);
        return commit with { Commit = new ObjectStoreCommit(all.ModelVersion, [.. all.Saved, .. added], deleted, all.CustomFields), Known = known };
    }

    private sealed record Place(EntityKind Kind, StoredObject Owner, StoredField Field);

    /// <summary>Where the objects are that saved ones own. Not the parts.</summary>
    private Dictionary<Guid, Place> FindPlaces(EntityCommit commit)
    {
        var places = new Dictionary<Guid, Place>();
        foreach (var obj in commit.Commit.Saved)
        {
            foreach (var field in obj.Fields.Where(field => field.IsOwning))
            {
                foreach (var target in field.Targets)
                {
                    if (Find(commit, target) is { } known && known.Root == target) places[target] = new Place(known.Kind, obj, field);
                }
            }
        }
        return places;
    }

    /// <summary>What is left to change after FW Lite's part was saved. The changes in one list have to stay together.</summary>
    /// <param name="isImport">The project is new, so nobody else can have changed anything.</param>
    public async Task<List<List<IChange>>> FindChanges(LcmCrdtDbContext db, EntityCommit commit, bool isImport)
    {
        var deleted = commit.Commit.Deleted.ToHashSet();
        var places = FindPlaces(commit);
        var parts = commit.Commit.Saved.Where(obj => commit.Known.ContainsKey(obj.Id)).ToLookup(obj => commit.Known[obj.Id].Root);
        var idsByKind = commit.Known.Values.Select(known => (known.Kind, known.Root)).Concat(places.Select(place => (place.Value.Kind, Root: place.Key)))
            .Where(root => !deleted.Contains(root.Root)).Distinct().ToLookup(root => root.Kind, root => root.Root);

        var changes = new List<List<IChange>>();
        var infos = new Dictionary<Guid, (GrammaticalInfo? Before, GrammaticalInfo After)>();
        foreach (var kind in EntityKinds.All)
        {
            var ids = idsByKind[kind].ToList();
            if (ids.Count == 0 && kind != EntityKinds.Sense) continue;
            if (kind is LcmEntityKind lcmKind) await SaveLcmEntities(lcmKind, ids);
            else if (kind == EntityKinds.Sense) changes.AddRange(await FindSenseChanges(db, ids, places, parts, infos, isImport));
            else if (kind == EntityKinds.Entry) await SaveDetails(EntityKinds.Entry, ids);
            else await SaveDetails(EntityKinds.Example, ids);
        }
        if (!isImport) changes.AddRange((await FindDeletions(db, commit, places)).Select(change => new List<IChange> { change }));
        return changes;

        async Task SaveLcmEntities(LcmEntityKind kind, List<Guid> ids)
        {
            var rows = (await kind.Load(db, ids)).ToDictionary(row => row.Id);
            var owners = new Dictionary<Guid, LcmOwner>();
            foreach (var place in places.Values.Where(place => place.Kind == kind).DistinctBy(place => (place.Owner.Id, place.Field.Name)))
            {
                foreach (var (id, owner) in LcmObjectDiff.AssignOwners(place.Owner.Id, place.Field, id => rows.GetValueOrDefault(id)?.Owner)) owners[id] = owner;
            }
            var located = ids.ConvertAll(id => (Id: id, Owner: owners.GetValueOrDefault(id) ?? rows.GetValueOrDefault(id)?.Owner));
            var values = await kind.LoadValues(db, located);
            foreach (var (id, owner) in located)
            {
                var before = rows.GetValueOrDefault(id);
                var (className, details) = (before?.ClassName, before?.Details);
                if (parts.Contains(id))
                {
                    var root = ReadDetails(kind, id, before, parts[id], values.GetValueOrDefault(id, FwLiteValues.None));
                    (className, details) = (root.ClassName, root.Details);
                }
                if (details is null) throw new InvalidDataException($"The object {id} has an owner but was never saved");
                if (kind == EntityKinds.GrammaticalInfo)
                    infos[id] = ((GrammaticalInfo?)before?.Entity, new GrammaticalInfo { Id = id, ClassName = className!, OwnerId = owner!.ObjectId, Details = (GrammaticalInfoDetails)details });
                if (kind.Save(before, id, className!, owner, details) is { } change) changes.Add([change]);
            }
        }

        async Task SaveDetails<T>(FwLiteEntityKind<T> kind, List<Guid> ids) where T : class, IObjectWithId
        {
            ids = [.. ids.Where(parts.Contains)];
            var rows = (await kind.Load(db, ids)).ToDictionary(row => row.Id);
            foreach (var id in ids)
            {
                var before = rows.GetValueOrDefault(id) ?? throw NotInFwLite(id);
                var details = ReadDetails(kind, id, before, parts[id], before.Values).Details;
                if (kind.Edit(id, FieldEdits.Diff(kind.DetailsType, before.Details, details), ReadItems(before, parts[id])) is { } change) changes.Add([change]);
            }
        }
    }

    private static InvalidOperationException NotInFwLite(Guid id) => new($"The object {id} is new, and isn't in FW Lite's data");

    private async Task<List<List<IChange>>> FindSenseChanges(LcmCrdtDbContext db,
        List<Guid> ids,
        Dictionary<Guid, Place> places,
        ILookup<Guid, StoredObject> parts,
        Dictionary<Guid, (GrammaticalInfo? Before, GrammaticalInfo After)> infos,
        bool isImport)
    {
        var kind = EntityKinds.Sense;
        var rows = (await kind.Load(db, ids)).ToDictionary(row => row.Id);
        if (ids.FirstOrDefault(id => !rows.ContainsKey(id)) is var unknown && unknown != Guid.Empty) throw NotInFwLite(unknown);
        // liblcm doesn't say that the senses with these changed
        var otherPartOfSpeech = infos.Where(info => info.Value.Before is { } before && before.GetPartOfSpeechId() != info.Value.After.GetPartOfSpeechId()).ToDictionary();
        foreach (var chunk in otherPartOfSpeech.Keys.Chunk(500))
        {
            // In any entry, not only the one that owns the grammatical info
            var senseIds = await db.Database.SqlQueryRaw<Guid>(
                $"SELECT \"Id\" AS \"Value\" FROM \"Sense\" WHERE json_extract(\"Details\", '$.GrammaticalInfoId') IN ({Parameters(chunk.Length)})",
                [.. chunk.Select(id => (object)id.ToString())]).ToListAsync();
            foreach (var row in await kind.Load(db, senseIds)) rows.TryAdd(row.Id, row);
        }

        var after = new Dictionary<Guid, (SenseDetails Details, Dictionary<Guid, Dictionary<string, JsonElement>> Items)>();
        foreach (var (id, before) in rows)
        {
            var details = (SenseDetails?)before.Details;
            var parentId = details?.ParentSenseId;
            // An entry owns the others
            if (places.TryGetValue(id, out var place)) parentId = place.Owner.ClassName == LexSenseTags.kClassName ? place.Owner.Id : null;
            Dictionary<Guid, Dictionary<string, JsonElement>> items = [];
            if (parts.Contains(id))
            {
                details = (SenseDetails)ReadDetails(kind, id, before, parts[id], before.Values).Details;
                items = ReadItems(before, parts[id]);
            }
            // liblcm would have saved a sense that has none
            if (details is not null) after.Add(id, (details with { ParentSenseId = parentId }, items));
        }

        var missing = after.Values.Select(sense => sense.Details.GrammaticalInfoId).OfType<Guid>().Except(infos.Keys).ToList();
        var others = (await EntityKinds.GrammaticalInfo.Load(db, missing)).ToDictionary(row => row.Id, row => (GrammaticalInfo)row.Entity);
        var changes = new List<List<IChange>>();
        foreach (var (id, (details, items)) in after)
        {
            var before = (Sense)rows[id].Entity;
            var infoId = details.GrammaticalInfoId;
            var partOfSpeechId = infoId is { } key ? (infos.TryGetValue(key, out var info) ? info.After : others.GetValueOrDefault(key))?.GetPartOfSpeechId() : null;
            // Always both, so that someone else's change can't replace only one. If they then differ, FW Lite changed it.
            var setBoth = (!isImport && infoId != before.Details?.GrammaticalInfoId)
                || (infoId is { } sameId && otherPartOfSpeech.ContainsKey(sameId))
                || (parts.Contains(id) && partOfSpeechId != before.PartOfSpeechId);
            var edit = FieldEdits.Diff(before.Details, details);
            if (setBoth)
            {
                edit = FieldEdits.Diff(before.Details is null ? null : before.Details with { GrammaticalInfoId = Guid.Empty }, details)
                    ?? FieldEdits.Diff(null, new SenseDetails { GrammaticalInfoId = infoId });
            }
            var group = new List<IChange>();
            if (setBoth) group.Add(new SetPartOfSpeechChange(id, partOfSpeechId));
            if (kind.Edit(id, edit, items) is { } change) group.Add(change);
            if (group.Count > 0) changes.Add(group);
        }
        return changes;
    }

    /// <summary>What to delete, last because nothing may use it any more.</summary>
    private async Task<List<IChange>> FindDeletions(LcmCrdtDbContext db, EntityCommit commit, Dictionary<Guid, Place> places)
    {
        var gone = commit.Left.ToHashSet();
        foreach (var id in commit.Commit.Deleted)
        {
            if (_known.GetValueOrDefault(id) is { } known && known.Root == id) gone.Add((known.Kind, id));
        }
        // Two people can each have filled a field that has one object. liblcm only knows the one that LcmObjectReader chose.
        var savedIds = commit.Commit.Saved.Select(obj => obj.Id).ToList();
        foreach (var kind in EntityKinds.All.OfType<LcmEntityKind>().Where(kind => kind.CanBeAtomic))
        {
            foreach (var id in await kind.FindOwnedBy(db, savedIds))
            {
                if (!places.ContainsKey(id) && !commit.Known.ContainsKey(id)) gone.Add((kind, id));
            }
        }
        var changes = new List<IChange>();
        foreach (var group in gone.GroupBy(item => item.Kind))
        {
            foreach (var row in await group.Key.Load(db, [.. group.Select(item => item.Id)])) changes.Add(group.Key.Delete(row.Id));
        }
        return changes;
    }

    /// <summary>
    /// Nothing may be lost without anyone noticing, so this fails the save if what is stored now isn't what liblcm saved.
    /// </summary>
    public async Task Verify(LcmCrdtDbContext db, EntityCommit commit)
    {
        var idsByKind = commit.Known.Values.Select(known => (known.Kind, known.Root)).Concat(FindPlaces(commit).Select(place => (place.Value.Kind, Root: place.Key)))
            .Distinct().ToLookup(root => root.Kind, root => root.Root);
        var stored = new Dictionary<Guid, (StoredObject Object, LcmOwner? Owner)>();
        foreach (var ids in idsByKind)
        {
            foreach (var row in await ids.Key.Load(db, [.. ids]))
            {
                if (row.Details is null) continue;
                foreach (var obj in ToStored(ids.Key, row)) stored[obj.Object.Id] = obj;
            }
        }

        foreach (var obj in commit.Commit.Saved)
        {
            foreach (var field in obj.Fields.Where(field => field.IsOwning))
            {
                var children = field.Targets.Where(id => Keeps(commit, id)).ToList();
                foreach (var id in children)
                {
                    if (!stored.TryGetValue(id, out var child)) throw new InvalidDataException($"The {obj.ClassName} {obj.Id} would lose {id} in '{field.Name}'");
                    if (child.Owner?.ObjectId != obj.Id || child.Owner.Field != field.Name)
                        throw new InvalidDataException($"The {child.Object.ClassName} {id} would be in '{child.Owner?.Field}' of {child.Owner?.ObjectId}, not in '{field.Name}' of the {obj.ClassName} {obj.Id}");
                }
                if (field.Kind == StoredFieldKind.OwningSequence && !children.OrderBy(id => stored[id].Owner!.Order).ThenBy(id => id).SequenceEqual(children))
                    throw new InvalidDataException($"The {obj.ClassName} {obj.Id} would get another order in '{field.Name}'");
            }
            if (!commit.Known.ContainsKey(obj.Id)) continue;
            if (!stored.TryGetValue(obj.Id, out var actual)) throw new InvalidDataException($"The {obj.ClassName} {obj.Id} would be lost");
            var differences = LcmXml.Differences(obj, actual.Object);
            if (actual.Owner?.ObjectId != obj.OwnerId) differences.Add("owner");
            if (differences.Count > 0)
                throw new InvalidDataException($"The {obj.ClassName} {obj.Id} can't be stored without losing data in '{string.Join("', '", differences)}'");
        }
    }

    /// <param name="saved">The parts of the entity that are saved. The others stay as they are.</param>
    private (string ClassName, LcmDetails Details) ReadDetails(EntityKind kind, Guid id, EntityRow? before, IEnumerable<StoredObject> saved, FwLiteValues values)
    {
        var objects = before?.Details is null ? [] : ToStored(kind, before).ToDictionary(obj => obj.Object.Id, obj => obj.Object);
        foreach (var obj in saved) objects[obj.Id] = obj;
        var root = objects[id];
        return (root.ClassName, LcmFieldMapper.RemoveWhatFwLiteHas(_mapper.Read(kind.DetailsType, root, before?.Details, objects), values));
    }

    /// <returns>The edits of the saved <see cref="EntityRow.Items"/>. <see cref="Verify"/> notices when one isn't in FW Lite's data.</returns>
    private Dictionary<Guid, Dictionary<string, JsonElement>> ReadItems(EntityRow before, IEnumerable<StoredObject> saved)
    {
        var edits = new Dictionary<Guid, Dictionary<string, JsonElement>>();
        var items = before.Items.ToDictionary(item => item.Id);
        foreach (var obj in saved)
        {
            if (!items.TryGetValue(obj.Id, out var item)) continue;
            var type = obj.ClassName == CmPictureTags.kClassName ? typeof(PictureDetails) : typeof(TranslationDetails);
            var details = LcmFieldMapper.RemoveWhatFwLiteHas(_mapper.Read(type, obj, item.Details, new Dictionary<Guid, StoredObject>()), item.Values);
            if (FieldEdits.Diff(type, item.Details, details) is { } edit) edits.Add(obj.Id, new() { ["Details"] = edit });
        }
        return edits;
    }

    #endregion

    /// <returns>First the object itself, and each part after its owner.</returns>
    private List<(StoredObject Object, LcmOwner? Owner)> ToStored(EntityKind kind, EntityRow row)
    {
        var fields = new List<StoredField>();
        var parts = new List<StoredObject>();
        _mapper.Write(LcmFieldMapper.AddFromFwLite(row.Details!, row.Values), row.Id, fields, parts);
        var result = new List<(StoredObject Object, LcmOwner? Owner)> { (new StoredObject(row.Id, row.ClassName, row.Owner?.ObjectId, fields), row.Owner) };
        foreach (var item in row.Items.Where(item => item.Details is not null))
        {
            var itemFields = new List<StoredField>();
            _mapper.Write(LcmFieldMapper.AddFromFwLite(item.Details!, item.Values), item.Id, itemFields, parts);
            result.Add((new StoredObject(item.Id, item.ClassName, row.Id, itemFields), item.Owner));
        }
        if (parts.Count == 0) return result;

        var owners = new Dictionary<Guid, LcmOwner>();
        foreach (var obj in parts.Prepend(result[0].Object))
        {
            foreach (var field in obj.Fields.Where(field => field.IsOwning))
            {
                for (var i = 0; i < field.Targets.Count; i++)
                    owners[field.Targets[i]] = new LcmOwner(obj.Id, field.Name, LcmObjectDiff.ToKind(field.Kind), field.Kind == StoredFieldKind.OwningSequence ? i : 0);
            }
        }
        result.AddRange(parts.Select(part => (part, (LcmOwner?)owners[part.Id])));
        return result;
    }

    private static LcmObject ToLcmObject(StoredObject stored, LcmOwner? owner)
    {
        var obj = new LcmObject
        {
            ObjectId = stored.Id,
            ClassName = stored.ClassName,
            OwnerId = owner?.ObjectId,
            OwnerField = owner?.Field,
            OwnerKind = owner?.Kind ?? default,
            OwnerOrder = owner?.Order ?? 0,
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
                    var kind = LcmObjectDiff.ToKind(field.Kind);
                    obj.References.Add(field.Name, new LcmReferences(kind, [.. field.Targets.Select((target, i) => new LcmReference(target, kind == LcmFieldKind.Sequence ? i : 0))]));
                    break;
            }
        }
        return obj;
    }

    private static string Parameters(int count) => string.Join(", ", Enumerable.Range(0, count).Select(i => $"{{{i}}}"));
}
