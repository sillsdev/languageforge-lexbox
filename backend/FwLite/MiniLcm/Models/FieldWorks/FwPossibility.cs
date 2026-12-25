namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// An item of a FLEx list that MiniLcm does not model (usage types, dialect labels, etymology languages, ...), as
/// the dictionary renderer shows it. Also used for an inflectional affix slot, which has a name but no abbreviation.
/// </summary>
public record FwPossibility
{
    public required Guid Id { get; init; }
    /// <summary>The item this one is nested under. Null at the top of its list.</summary>
    public Guid? ParentId { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
}

/// <summary>The FLEx lists read as plain <see cref="FwPossibility"/> items.</summary>
public enum FwPossibilityListKind
{
    UsageTypes,
    DialectLabels,
    DomainTypes,
    SenseTypes,
    ExtendedNoteTypes,
    Languages,
    /// <summary>A sense's status (confirmed, tentative, ...).</summary>
    Status,
    /// <summary>The categories of FLEx's anthropology notes (OCM).</summary>
    AnthropologyCodes,
    Thesaurus,
    /// <summary>What a translation of an example is: free, literal, ...</summary>
    TranslationTypes,
}
