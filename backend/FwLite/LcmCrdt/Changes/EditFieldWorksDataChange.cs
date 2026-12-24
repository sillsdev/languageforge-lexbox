using System.Text.Json;
using System.Text.Json.Serialization;
using MiniLcm.Models.FieldWorks;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

/// <summary>Holds only the data properties that changed, so edits to different properties of an object are all kept.</summary>
public class EditFieldWorksDataChange : EditChange<FieldWorksData>, ISelfNamedType<EditFieldWorksDataChange>
{
    /// <summary>Null when nothing changed.</summary>
    public static EditFieldWorksDataChange? Diff(FieldWorksData before, FieldWorksData after)
    {
        var change = new EditFieldWorksDataChange(before.Id)
        {
            OwnerId = after.OwnerId,
            Index = after.Index,
            SetProperties = after.Data
                .Where(p => !before.Data.TryGetValue(p.Key, out var old) || !JsonElement.DeepEquals(old, p.Value))
                .ToDictionary(),
            RemovedProperties = [.. before.Data.Keys.Except(after.Data.Keys)],
        };
        var same = change.SetProperties.Count == 0 && change.RemovedProperties.Length == 0
            && before.OwnerId == after.OwnerId && before.Index == after.Index;
        return same ? null : change;
    }

    [JsonConstructor]
    public EditFieldWorksDataChange(Guid entityId) : base(entityId)
    {
    }

    public Guid? OwnerId { get; set; }
    public int Index { get; set; }
    public Dictionary<string, JsonElement> SetProperties { get; set; } = [];
    public string[] RemovedProperties { get; set; } = [];

    public override async ValueTask ApplyChange(FieldWorksData entity, IChangeContext context)
    {
        if (OwnerId is { } ownerId && ownerId != entity.OwnerId && await context.IsObjectDeleted(ownerId))
            entity.DeletedAt = context.Commit.DateTime;
        entity.OwnerId = OwnerId;
        entity.Index = Index;
        foreach (var name in RemovedProperties) entity.Data.Remove(name);
        foreach (var (name, value) in SetProperties) entity.Data[name] = value;
    }
}
