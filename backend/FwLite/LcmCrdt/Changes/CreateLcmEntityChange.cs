using System.Text.Json;
using System.Text.Json.Serialization;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

/// <summary>Creates an entity that only liblcm knows more about. Also brings a deleted one back.</summary>
public class CreateLcmEntityChange<T> : CreateChange<T>, IPolyType where T : class, ILcmEntity, new()
{
    public static string TypeName => "createLcm:" + typeof(T).Name;

    public CreateLcmEntityChange(T entity) : base(entity.Id)
    {
        Fields = FieldEdits.DiffEntity(new T(), entity);
    }

    [JsonConstructor]
    private CreateLcmEntityChange(Guid entityId, Dictionary<string, JsonElement> fields) : base(entityId)
    {
        Fields = fields;
    }

    /// <summary>What to change in an empty entity, see <see cref="EditFieldsChange{T}.Fields"/>.</summary>
    public Dictionary<string, JsonElement> Fields { get; init; }

    public override ValueTask<T> NewEntity(Commit commit, IChangeContext context)
    {
        var entity = new T { Id = EntityId };
        FieldEdits.Apply(entity, Fields);
        return ValueTask.FromResult(entity);
    }
}
