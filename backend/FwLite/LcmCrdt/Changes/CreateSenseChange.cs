using System.Text.Json;
using System.Text.Json.Serialization;
using LcmCrdt.Utils;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

public class CreateSenseChange: CreateChange<Sense>, ISelfNamedType<CreateSenseChange>
{
    public CreateSenseChange(Sense sense, Guid entryId) : base(sense.Id == Guid.Empty ? Guid.NewGuid() : sense.Id)
    {
        sense.Id = EntityId;
        EntryId = entryId;
        Order = sense.Order;
        Definition = sense.Definition;
        SemanticDomains = sense.SemanticDomains;
        Gloss = sense.Gloss;
        PartOfSpeechId = sense.PartOfSpeech?.Id ?? sense.PartOfSpeechId;
        Pictures = sense.Pictures;
        Details = FieldEdits.Diff(null, sense.Details);
    }

    [JsonConstructor]
    private CreateSenseChange(Guid entityId, Guid entryId) : base(entityId)
    {
        EntryId = entryId;
    }

    public Guid EntryId { get; set; }
    public double Order { get; set; }
    public RichMultiString? Definition { get; set; }
    public MultiString? Gloss { get; set; }
    public Guid? PartOfSpeechId { get; set; }
    public IList<SemanticDomain>? SemanticDomains { get; set; }
    public List<Picture>? Pictures { get; set; }
    /// <summary>What to change in empty details, see <see cref="FieldEdits"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Details { get; set; }

    public override async ValueTask<Sense> NewEntity(Commit commit, IChangeContext context)
    {
        var partOfSpeech = PartOfSpeechId is null ? null : await context.GetCurrent<PartOfSpeech>(PartOfSpeechId.Value);
        partOfSpeech = partOfSpeech is { DeletedAt: null } ? partOfSpeech : null;
        return new Sense
        {
            Id = EntityId,
            EntryId = EntryId,
            Order = Order,
            Definition = Definition ?? new(),
            Gloss = Gloss ?? new MultiString(),
            PartOfSpeech = partOfSpeech,
            PartOfSpeechId = partOfSpeech?.Id,
            Pictures = Pictures ?? [],
            Details = FieldEdits.Create<SenseDetails>(Details),
            SemanticDomains = await context.FilterDeleted(SemanticDomains ?? []).ToArrayAsync(),
            DeletedAt = await context.IsObjectDeleted(EntryId) ? commit.DateTime : (DateTime?)null
        };
    }
}
