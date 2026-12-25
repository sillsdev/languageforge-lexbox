using MiniLcm.Models.Lcm;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>
/// Turns the stored objects into what liblcm loads. After a merge they can disagree with each other in ways liblcm
/// doesn't accept, so this leaves out what doesn't fit. Every device leaves out the same.
/// </summary>
internal static class LcmObjectReader
{
    public static IEnumerable<StoredObject> Read(IReadOnlyCollection<LcmObject> objects, LcmProjectInfo info)
    {
        var customFields = info.CustomFields.Values.Select(field => StoredField.CustomPrefix + field.Name).ToHashSet();
        var children = objects.Where(obj => !obj.IsDeleted && obj.OwnerId is not null).ToLookup(obj => obj.OwnerId!.Value);

        // Only what can be reached from an object without an owner, so not what someone added to a deleted object.
        var loaded = new Dictionary<Guid, (LcmObject Object, List<(string Field, LcmFieldKind Kind, List<Guid> Ids)> Owned)>();
        var queue = new Queue<LcmObject>(objects.Where(obj => !obj.IsDeleted && obj.OwnerId is null));
        while (queue.TryDequeue(out var obj))
        {
            if (loaded.ContainsKey(obj.ObjectId)) continue;
            var owned = new List<(string, LcmFieldKind, List<Guid>)>();
            foreach (var field in children[obj.ObjectId].Where(child => IsKnown(child.OwnerField!)).GroupBy(child => child.OwnerField!))
            {
                var kind = field.First().OwnerKind;
                IEnumerable<LcmObject> items = kind == LcmFieldKind.Sequence
                    ? field.OrderBy(child => child.OwnerOrder).ThenBy(child => child.ObjectId)
                    : field.OrderBy(child => child.ObjectId);
                // Two people can each have filled an empty field.
                if (kind == LcmFieldKind.Atomic) items = items.Take(1);
                var list = items.ToList();
                owned.Add((field.Key, kind, list.ConvertAll(child => child.ObjectId)));
                foreach (var child in list) queue.Enqueue(child);
            }
            loaded.Add(obj.ObjectId, (obj, owned));
        }

        foreach (var (obj, owned) in loaded.Values)
        {
            var fields = new List<StoredField>();
            foreach (var (name, xml) in obj.Values)
            {
                if (IsKnown(name)) fields.Add(StoredField.Value(name, xml));
            }
            foreach (var (name, texts) in obj.Alternatives)
            {
                if (IsKnown(name)) fields.AddRange(texts.Select(text => StoredField.MultiAlt(name, text.Key, text.Value)));
            }
            foreach (var (name, kind, ids) in owned) fields.Add(StoredField.Objects(name, OwningKind(kind), ids));
            foreach (var (name, references) in obj.References)
            {
                if (!IsKnown(name)) continue;
                var targets = references.Items
                    .Where(item => loaded.ContainsKey(item.Target))
                    .OrderBy(item => item.Order).ThenBy(item => item.Target).ThenBy(item => item.Occurrence)
                    .Select(item => item.Target)
                    .ToList();
                if (targets.Count > 0) fields.Add(StoredField.Objects(name, ReferenceKind(references.Kind), targets));
            }
            yield return new StoredObject(obj.ObjectId, obj.ClassName, obj.OwnerId, fields);
        }

        // Someone can fill a custom field while someone else deletes it.
        bool IsKnown(string field) => !field.StartsWith(StoredField.CustomPrefix) || customFields.Contains(field);
    }

    private static StoredFieldKind OwningKind(LcmFieldKind kind) => kind switch
    {
        LcmFieldKind.Atomic => StoredFieldKind.OwningAtomic,
        LcmFieldKind.Sequence => StoredFieldKind.OwningSequence,
        LcmFieldKind.Collection => StoredFieldKind.OwningCollection,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static StoredFieldKind ReferenceKind(LcmFieldKind kind) => kind switch
    {
        LcmFieldKind.Atomic => StoredFieldKind.ReferenceAtomic,
        LcmFieldKind.Sequence => StoredFieldKind.ReferenceSequence,
        LcmFieldKind.Collection => StoredFieldKind.ReferenceCollection,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
