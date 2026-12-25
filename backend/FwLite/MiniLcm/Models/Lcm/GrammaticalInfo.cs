using MiniLcm.Models.FieldWorks;

namespace MiniLcm.Models.Lcm;

/// <summary>
/// The grammatical info of one or more senses of an entry, which FLEx calls an MSA. Its id is the MSA's.
/// FW Lite only knows <see cref="Sense.PartOfSpeechId"/>. That one counts when the two don't agree, because released versions
/// of FW Lite change it without knowing about this. liblcm then finds or makes a GrammaticalInfo that does agree.
/// Only used in a project that liblcm opens straight from CRDT, see backend/FwLite/LcmStore/README.md.
/// </summary>
public class GrammaticalInfo : IObjectWithId<GrammaticalInfo>
{
    public Guid Id { get; set; }
    public Guid EntryId { get; set; }
    public FwGrammaticalInfoKind Kind { get; set; }
    public GrammaticalInfoDetails Details { get; set; } = new();
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// None, on purpose. References to something that isn't there any more are left out when liblcm reads the project. When
    /// entries are merged in FLEx, this moves and its old entry is deleted, which must not delete this too.
    /// </summary>
    public Guid[] GetReferences() => [];

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
    }

    public GrammaticalInfo Copy()
    {
        return new GrammaticalInfo { Id = Id, EntryId = EntryId, Kind = Kind, Details = Details.Copy(),DeletedAt = DeletedAt };
    }

    /// <summary>The one a sense has in FW Lite.</summary>
    public Guid? GetPartOfSpeechId() => Kind == FwGrammaticalInfoKind.DerivationalAffix ? Details.FromPartOfSpeechId : Details.PartOfSpeechId;
}
