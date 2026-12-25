using LcmCrdt.Changes;
using MiniLcm.Models.Lcm;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>Finds the smallest changes that make the stored objects what liblcm saves.</summary>
internal static class LcmObjectDiff
{
    /// <param name="saved">The new state of the objects that changed.</param>
    /// <param name="stored">
    /// The current state of the saved, the deleted and all owned objects, of the other objects in the saved ones' fields, and
    /// of the owners of all those.
    /// </param>
    /// <param name="keptElsewhere">Objects that aren't stored as <see cref="LcmObject"/>s. What they own can be.</param>
    public static List<SaveLcmObjectChange> Diff(IReadOnlyCollection<StoredObject> saved,
        IReadOnlyCollection<Guid> deleted,
        IReadOnlyDictionary<Guid, LcmObject> stored,
        Func<Guid, bool>? keptElsewhere = null)
    {
        var deletedIds = deleted.ToHashSet();
        var changes = new Dictionary<Guid, SaveLcmObjectChange>();
        foreach (var obj in saved)
        {
            if (keptElsewhere?.Invoke(obj.Id) == true) continue;
            var change = DiffFields(obj, stored.GetValueOrDefault(obj.Id));
            changes.Add(obj.Id, change);
        }

        var owners = new Dictionary<Guid, LcmOwner>();
        var childrenByOwner = stored.Values.Where(obj => obj is { IsDeleted: false, OwnerId: not null }).ToLookup(obj => obj.OwnerId!.Value);
        foreach (var obj in saved)
        {
            foreach (var field in obj.Fields.Where(field => field.IsOwning))
            {
                foreach (var (id, owner) in AssignOwners(obj.Id, field, id => stored.GetValueOrDefault(id)?.Owner)) owners[id] = owner;
            }
        }
        foreach (var (id, owner) in owners)
        {
            if (keptElsewhere?.Invoke(id) == true) continue;
            var before = stored.GetValueOrDefault(id);
            if (before is not null && before.Owner == owner) continue;
            if (!changes.TryGetValue(id, out var change))
            {
                if (before is null) throw new InvalidOperationException($"Object {id} has an owner but was never saved");
                change = changes[id] = new SaveLcmObjectChange(id, before.ClassName);
            }
            change.Owner = owner;
        }

        // liblcm doesn't know about objects LcmObjectReader left out, so they would come back when the one it did load goes.
        foreach (var obj in saved)
        {
            foreach (var child in childrenByOwner[obj.Id])
            {
                if (child.OwnerKind == LcmFieldKind.Atomic && !owners.ContainsKey(child.ObjectId)) deletedIds.Add(child.ObjectId);
            }
        }
        foreach (var id in deletedIds)
        {
            if (stored.GetValueOrDefault(id) is not { IsDeleted: false } before) continue;
            changes[id] = new SaveLcmObjectChange(id, before.ClassName) { IsDeleted = true };
        }

        // An owner before what it owns, because a move into one of an object's own descendants is ignored.
        return [.. changes.Values.Where(change => !change.IsEmpty || !stored.ContainsKey(change.ObjectId))
            .OrderBy(change => change.Owner is null ? 0 : Depth(change.ObjectId, owners, stored))];
    }

    private static int Depth(Guid id, Dictionary<Guid, LcmOwner> owners, IReadOnlyDictionary<Guid, LcmObject> stored)
    {
        var visited = new HashSet<Guid>();
        for (Guid? next = id; next is { } current && visited.Add(current);)
            next = owners.TryGetValue(current, out var owner) ? owner.ObjectId : stored.GetValueOrDefault(current)?.OwnerId;
        return visited.Count;
    }

    /// <summary>Where the objects in the field are. An object that is in the right place already keeps its order if possible.</summary>
    /// <param name="current">Where an object is now.</param>
    public static IEnumerable<(Guid Id, LcmOwner Owner)> AssignOwners(Guid ownerId, StoredField field, Func<Guid, LcmOwner?> current)
    {
        var kind = ToKind(field.Kind);
        var orders = kind == LcmFieldKind.Sequence
            ? Ordering.Assign([.. field.Targets.Select(id => current(id) is { } owner && owner.ObjectId == ownerId && owner.Field == field.Name ? owner.Order : (double?)null)])
            : new double[field.Targets.Count];
        return field.Targets.Select((id, i) => (id, new LcmOwner(ownerId, field.Name, kind, orders[i])));
    }

    private static SaveLcmObjectChange DiffFields(StoredObject obj, LcmObject? before)
    {
        var change = new SaveLcmObjectChange(obj.Id, obj.ClassName) { IsDeleted = before is { IsDeleted: true } ? false : null };

        var values = obj.Fields.Where(field => field.Kind == StoredFieldKind.Value).ToDictionary(field => field.Name, field => field.Xml);
        change.Values = DiffTexts(before?.Values, values);

        var alternatives = new Dictionary<string, Dictionary<string, string?>>();
        var after = obj.Fields.Where(field => field.Kind == StoredFieldKind.MultiAlt).ToLookup(field => field.Name);
        foreach (var name in after.Select(field => field.Key).Union(before?.Alternatives.Keys ?? Enumerable.Empty<string>()))
        {
            if (DiffTexts(before?.Alternatives.GetValueOrDefault(name), after[name].ToDictionary(text => text.Alt, text => text.Xml)) is { } texts)
                alternatives.Add(name, texts);
        }
        if (alternatives.Count > 0) change.Alternatives = alternatives;

        var references = new Dictionary<string, LcmReferencesChange>();
        var fields = obj.Fields.Where(field => !field.IsOwning && field.Kind is not (StoredFieldKind.Value or StoredFieldKind.MultiAlt))
            .ToDictionary(field => field.Name);
        foreach (var name in fields.Keys.Union(before?.References.Keys ?? Enumerable.Empty<string>()))
        {
            if (DiffReferences(before?.References.GetValueOrDefault(name), fields.GetValueOrDefault(name)) is { } items)
                references.Add(name, items);
        }
        if (references.Count > 0) change.References = references;
        return change;
    }

    private static Dictionary<string, string?>? DiffTexts(Dictionary<string, string>? before, Dictionary<string, string> after)
    {
        var result = new Dictionary<string, string?>();
        foreach (var (name, xml) in after)
        {
            if (before?.GetValueOrDefault(name) != xml) result.Add(name, xml);
        }
        foreach (var name in before?.Keys.Except(after.Keys) ?? []) result.Add(name, null);
        return result.Count == 0 ? null : result;
    }

    private static LcmReferencesChange? DiffReferences(LcmReferences? before, StoredField? after)
    {
        var kind = after is null ? before!.Kind : ToKind(after.Kind);
        var old = before?.Items.ToDictionary(item => (item.Target, item.Occurrence)) ?? [];
        var occurrences = new Dictionary<Guid, int>();
        var keys = (after?.Targets ?? []).Select(target =>
        {
            var occurrence = occurrences.GetValueOrDefault(target);
            occurrences[target] = occurrence + 1;
            return (Target: target, Occurrence: occurrence);
        }).ToList();
        var orders = kind == LcmFieldKind.Sequence
            ? Ordering.Assign([.. keys.Select(key => old.GetValueOrDefault(key)?.Order)])
            : new double[keys.Count];

        var set = new List<LcmReference>();
        for (var i = 0; i < keys.Count; i++)
        {
            var item = new LcmReference(keys[i].Target, orders[i], keys[i].Occurrence);
            if (old.GetValueOrDefault(keys[i]) != item) set.Add(item);
        }
        // Setting an atomic field replaces what it had.
        List<LcmReference> removed = kind == LcmFieldKind.Atomic && set.Count > 0 ? [] : [.. old.ExceptBy(keys, item => item.Key).Select(item => item.Value)];
        if (set.Count == 0 && removed.Count == 0) return null;
        return new LcmReferencesChange(kind, set.Count == 0 ? null : set, removed.Count == 0 ? null : removed);
    }

    public static LcmFieldKind ToKind(StoredFieldKind kind) => kind switch
    {
        StoredFieldKind.OwningAtomic or StoredFieldKind.ReferenceAtomic => LcmFieldKind.Atomic,
        StoredFieldKind.OwningSequence or StoredFieldKind.ReferenceSequence => LcmFieldKind.Sequence,
        StoredFieldKind.OwningCollection or StoredFieldKind.ReferenceCollection => LcmFieldKind.Collection,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
