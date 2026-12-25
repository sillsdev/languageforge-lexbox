namespace MiniLcm.Models.FieldWorks;

/// <summary>The VariantType that FwDataMiniLcmApi returns, with the FLEx data the dictionary renderer needs.</summary>
public class FwVariantType : VariantType
{
    public Guid? ParentId { get; init; }
    public MultiString Abbreviation { get; init; } = new();
    public MultiString ReverseName { get; init; } = new();
    /// <summary>The abbreviation FLEx shows on the main entry's side ("var. of").</summary>
    public MultiString ReverseAbbr { get; init; } = new();
    /// <summary>Set for an irregularly inflected form's type (LexEntryInflType). Null for any other variant type.</summary>
    public FwInflectionalVariant? Inflectional { get; init; }
}

public record FwInflectionalVariant
{
    public MultiString GlossPrepend { get; init; } = new();
    public MultiString GlossAppend { get; init; } = new();
    public FwFeatureStructure? Features { get; init; }
    /// <summary>The affix slots this form fills by itself.</summary>
    public List<Guid> SlotIds { get; init; } = [];
}
