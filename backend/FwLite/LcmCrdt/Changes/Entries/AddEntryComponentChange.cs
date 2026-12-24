using System.Text.Json.Serialization;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes.Entries;

public class AddEntryComponentChange : CreateChange<ComplexFormComponent>, ISelfNamedType<AddEntryComponentChange>
{
    public double Order { get; }
    public Guid ComplexFormEntryId { get; }
    public Guid ComponentEntryId { get; }
    public Guid? ComponentSenseId { get; }

    [JsonConstructor]
    public AddEntryComponentChange(Guid entityId,
        double order,
        Guid complexFormEntryId,
        Guid componentEntryId,
        Guid? componentSenseId = null) : base(entityId)
    {
        Order = order;
        ComplexFormEntryId = complexFormEntryId;
        ComponentEntryId = componentEntryId;
        ComponentSenseId = componentSenseId;
    }

    public AddEntryComponentChange(ComplexFormComponent component) : this(component.MaybeId ?? Guid.NewGuid(),
        component.Order,
        component.ComplexFormEntryId,
        component.ComponentEntryId,
        component.ComponentSenseId)
    {
    }

    public override async ValueTask<ComplexFormComponent> NewEntity(Commit commit, IChangeContext context)
    {
        var complexFormEntry = await context.GetCurrent<Entry>(ComplexFormEntryId);
        var componentEntry = await context.GetCurrent<Entry>(ComponentEntryId);
        Sense? componentSense = null;
        if (ComponentSenseId is not null)
            componentSense = await context.GetCurrent<Sense>(ComponentSenseId.Value);
        var shouldBeDeleted = (complexFormEntry is null or {DeletedAt: not null } ||
                               componentEntry is null or { DeletedAt: not null } ||
                               (ComponentSenseId.HasValue && componentSense?.DeletedAt is not null));
        var component = new ComplexFormComponent
        {
            Id = EntityId,
            Order = Order,
            ComplexFormEntryId = ComplexFormEntryId,
            ComplexFormHeadword = complexFormEntry?.Headword(),
            ComponentEntryId = ComponentEntryId,
            ComponentHeadword = componentEntry?.Headword(),
            ComponentSenseId = ComponentSenseId,
            DeletedAt = shouldBeDeleted
                ? commit.DateTime
                : (DateTime?)null,
        };
        if (component.DeletedAt is null && await CreatesReferenceCycleOrDuplicate(component, context))
        {
            component.DeletedAt = commit.DateTime;
        }

        return component;
    }

    private static async ValueTask<bool> CreatesReferenceCycleOrDuplicate(ComplexFormComponent parent, IChangeContext context)
    {
        if (parent.ComplexFormEntryId == parent.ComponentEntryId) return true;
        //used to avoid checking the same ComplexFormComponent multiple times
        HashSet<Guid> visited = [parent.Id];
        //an entry's references are only worth querying once: a second time every one of them has been visited
        HashSet<Guid> queriedEntries = [];
        Queue<ComplexFormComponent> queue = new Queue<ComplexFormComponent>();
        queue.Enqueue(parent);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.ComplexFormEntryId == parent.ComponentEntryId) return true;
            if (!queriedEntries.Add(current.ComplexFormEntryId)) continue;
            await foreach (var o in context.GetObjectsReferencing(current.ComplexFormEntryId))
            {
                if (o is not ComplexFormComponent cfc) continue;
                if (cfc.DeletedAt is not null) continue;
                if (visited.Contains(cfc.Id)) continue;
                if (current == parent)
                {
                    var duplicate = cfc.ComplexFormEntryId == parent.ComplexFormEntryId &&
                                    cfc.ComponentEntryId == parent.ComponentEntryId &&
                                    cfc.ComponentSenseId == parent.ComponentSenseId;
                    if (duplicate) return true;
                }

                if (cfc.ComplexFormEntryId == parent.ComponentEntryId) return true;
                queue.Enqueue(cfc);
                visited.Add(cfc.Id);
            }
        }
        return false;
    }
}
