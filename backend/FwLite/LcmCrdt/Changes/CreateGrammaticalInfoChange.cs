using System.Text.Json;
using System.Text.Json.Serialization;
using MiniLcm.Models.FieldWorks;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

public class CreateGrammaticalInfoChange : CreateChange<GrammaticalInfo>, ISelfNamedType<CreateGrammaticalInfoChange>
{
    public CreateGrammaticalInfoChange(GrammaticalInfo info) : base(info.Id)
    {
        EntryId = info.EntryId;
        Kind = info.Kind;
        Details = FieldEdits.Diff(null, info.Details);
    }

    [JsonConstructor]
    private CreateGrammaticalInfoChange(Guid entityId) : base(entityId)
    {
    }

    public Guid EntryId { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public FwGrammaticalInfoKind Kind { get; set; }
    /// <summary>What to change in empty details, see <see cref="FieldEdits"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Details { get; set; }

    public override ValueTask<GrammaticalInfo> NewEntity(Commit commit, IChangeContext context)
    {
        return ValueTask.FromResult(new GrammaticalInfo
        {
            Id = EntityId,
            EntryId = EntryId,
            Kind = Kind,
            Details = FieldEdits.Create<GrammaticalInfoDetails>(Details) ?? new(),
        });
    }
}
