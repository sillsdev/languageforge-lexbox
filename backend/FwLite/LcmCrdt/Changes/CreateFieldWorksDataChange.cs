using System.Text.Json;
using System.Text.Json.Serialization;
using MiniLcm.Models.FieldWorks;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

public class CreateFieldWorksDataChange : CreateChange<FieldWorksData>, ISelfNamedType<CreateFieldWorksDataChange>
{
    public CreateFieldWorksDataChange(FieldWorksData fieldWorksData) : base(fieldWorksData.Id)
    {
        Type = fieldWorksData.Type;
        ObjectId = fieldWorksData.ObjectId;
        OwnerId = fieldWorksData.OwnerId;
        Index = fieldWorksData.Index;
        Data = fieldWorksData.Data;
    }

    [JsonConstructor]
    private CreateFieldWorksDataChange(Guid entityId) : base(entityId)
    {
    }

    /// <inheritdoc cref="FieldWorksData.Type"/>
    public string Type { get; set; } = "";
    public Guid ObjectId { get; set; }
    public Guid? OwnerId { get; set; }
    public int Index { get; set; }
    public Dictionary<string, JsonElement> Data { get; set; } = [];

    public override async ValueTask<FieldWorksData> NewEntity(Commit commit, IChangeContext context)
    {
        return new FieldWorksData
        {
            Id = EntityId,
            Type = Type,
            ObjectId = ObjectId,
            OwnerId = OwnerId,
            Index = Index,
            Data = new(Data),
            DeletedAt = OwnerId is { } ownerId && await context.IsObjectDeleted(ownerId) ? commit.DateTime : null
        };
    }
}
