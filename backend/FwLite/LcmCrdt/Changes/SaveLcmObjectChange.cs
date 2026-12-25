using System.Text.Json.Serialization;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

/// <param name="Set">Items to add, or to give another place.</param>
/// <param name="Removed">Only <see cref="LcmReference.Target"/> and <see cref="LcmReference.Occurrence"/> matter.</param>
public record LcmReferencesChange(
    LcmFieldKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<LcmReference>? Set = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<LcmReference>? Removed = null);

/// <summary>
/// Creates or changes a FLEx object. It only has what changed, down to one writing system of a text or one item of a
/// list, so two people's changes to different parts of an object are both kept.
/// </summary>
public class SaveLcmObjectChange : Change<LcmObject>, ISelfNamedType<SaveLcmObjectChange>
{
    public SaveLcmObjectChange(Guid objectId, string className) : base(LcmObject.IdFor(objectId))
    {
        ObjectId = objectId;
        ClassName = className;
    }

    [JsonConstructor]
    private SaveLcmObjectChange(Guid entityId) : base(entityId)
    {
    }

    public Guid ObjectId { get; set; }
    public string ClassName { get; set; } = "";

    /// <summary>Null when it stays as it is. False brings a deleted object back.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsDeleted { get; set; }

    /// <summary>Null when it stays as it is. An object in FLEx never loses its owner without being deleted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LcmOwner? Owner { get; set; }

    /// <summary>A null value removes the field.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(LcmTextsConverter))]
    public Dictionary<string, string?>? Values { get; set; }

    /// <summary>By field and writing system. A null value removes the text in that writing system.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(LcmAlternativesConverter))]
    public Dictionary<string, Dictionary<string, string?>>? Alternatives { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, LcmReferencesChange>? References { get; set; }

    [JsonIgnore]
    public bool IsEmpty => IsDeleted is null && Owner is null && Values is null && Alternatives is null && References is null;

    public override ValueTask<LcmObject> NewEntity(Commit commit, IChangeContext context)
    {
        var entity = new LcmObject { Id = EntityId, ObjectId = ObjectId, ClassName = ClassName };
        Apply(entity, Owner);
        return ValueTask.FromResult(entity);
    }

    public override async ValueTask ApplyChange(LcmObject entity, IChangeContext context)
    {
        Apply(entity, Owner is not null && await WouldOwnItself(Owner, context) ? null : Owner);
    }

    /// <summary>Two people can each move one of two objects into the other. The later move is then ignored.</summary>
    private async ValueTask<bool> WouldOwnItself(LcmOwner owner, IChangeContext context)
    {
        var visited = new HashSet<Guid>();
        for (Guid? id = owner.ObjectId; id is { } ownerId && visited.Add(ownerId);)
        {
            if (ownerId == ObjectId) return true;
            id = (await context.GetCurrent<LcmObject>(LcmObject.IdFor(ownerId)))?.OwnerId;
        }
        return false;
    }

    private void Apply(LcmObject entity, LcmOwner? owner)
    {
        if (IsDeleted is { } isDeleted) entity.IsDeleted = isDeleted;
        if (owner is not null)
        {
            entity.OwnerId = owner.ObjectId;
            entity.OwnerField = owner.Field;
            entity.OwnerKind = owner.Kind;
            entity.OwnerOrder = owner.Order;
        }
        foreach (var (field, value) in Values ?? []) SetOrRemove(entity.Values, field, value);
        foreach (var (field, texts) in Alternatives ?? [])
        {
            var current = entity.Alternatives.GetValueOrDefault(field) ?? [];
            foreach (var (ws, text) in texts) SetOrRemove(current, ws, text);
            SetOrRemove(entity.Alternatives, field, current.Count == 0 ? null : current);
        }
        foreach (var (field, change) in References ?? [])
        {
            var removed = (change.Removed ?? []).Concat(change.Set ?? []).Select(Key).ToHashSet();
            // Setting a field that holds one reference replaces it, whoever set it before.
            var kept = change is { Kind: LcmFieldKind.Atomic, Set: not null }
                ? []
                : entity.References.GetValueOrDefault(field)?.Items.Where(item => !removed.Contains(Key(item))) ?? [];
            List<LcmReference> items = [.. kept, .. change.Set ?? []];
            SetOrRemove(entity.References, field, items.Count == 0 ? null : new LcmReferences(change.Kind, items));
        }
    }

    private static (Guid, int) Key(LcmReference reference) => (reference.Target, reference.Occurrence);

    private static void SetOrRemove<T>(Dictionary<string, T> values, string key, T? value) where T : class
    {
        if (value is null) values.Remove(key);
        else values[key] = value;
    }
}
