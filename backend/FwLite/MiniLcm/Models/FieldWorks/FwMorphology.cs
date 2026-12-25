namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// What FLEx's parser and grammar views know about a part of speech. Separate from <see cref="FwPartOfSpeech"/>, which is
/// read again with every sense that refers to it.
/// </summary>
public record FwPartOfSpeechMorphology
{
    /// <summary>The id of the part of speech. It can be one of a reversal index's own.</summary>
    public required Guid Id { get; init; }
    /// <summary>The GOLD catalog item it was made from.</summary>
    public string? CatalogSourceId { get; init; }
    public List<FwAffixTemplate> AffixTemplates { get; init; } = [];
    /// <summary>More about the slots in <see cref="FwPartOfSpeech.AffixSlots"/>.</summary>
    public List<FwAffixSlotDetails> AffixSlots { get; init; } = [];
    public List<FwInflectionClass> InflectionClasses { get; init; } = [];
    public Guid? DefaultInflectionClassId { get; init; }
    public List<FwStemName> StemNames { get; init; } = [];
    public List<Guid> InflectableFeatureIds { get; init; } = [];
    public List<Guid> BearableFeatureIds { get; init; } = [];
    public FwFeatureStructure? DefaultFeatures { get; init; }
    public FwFeatureStructure? InherentFeatures { get; init; }
    public List<FwFeatureStructure> ReferenceForms { get; init; } = [];
}

/// <summary>Which slots an inflected word's affixes go in, and in what order (MoInflAffixTemplate).</summary>
public record FwAffixTemplate
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public List<Guid> SlotIds { get; init; } = [];
    public List<Guid> PrefixSlotIds { get; init; } = [];
    public List<Guid> SuffixSlotIds { get; init; } = [];
    public List<Guid> ProcliticSlotIds { get; init; } = [];
    public List<Guid> EncliticSlotIds { get; init; } = [];
    public FwFeatureStructure? Region { get; init; }
    public bool IsFinal { get; init; }
    public bool IsDisabled { get; init; }
}

public record FwAffixSlotDetails
{
    public required Guid Id { get; init; }
    public RichMultiString Description { get; init; } = new();
    public bool IsOptional { get; init; }
}

/// <summary>A declension or conjugation (MoInflClass).</summary>
public record FwInflectionClass
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public List<FwInflectionClass> Subclasses { get; init; } = [];
    public List<FwStemName> StemNames { get; init; } = [];
    public List<FwFeatureStructure> ReferenceForms { get; init; } = [];
}

/// <summary>A named stem that is used for some inflected forms (MoStemName).</summary>
public record FwStemName
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public List<FwFeatureStructure> Regions { get; init; } = [];
}

/// <summary>
/// Where in a word an allomorph can occur (PhEnvironment), as people type it: "/ _ [V]". The phonological contexts FLEx
/// can also store for it aren't read.
/// </summary>
public record FwEnvironment
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public RichString? Representation { get; init; }
}
