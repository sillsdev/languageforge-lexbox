namespace MiniLcm.Models.FieldWorks;

/// <summary>The settings of a FLEx list itself (CmPossibilityList). Its items are read separately.</summary>
public record FwPossibilityList
{
    public required Guid Id { get; init; }
    /// <summary>Set for one of FLEx's own lists whose items are plain <see cref="FwPossibility"/> objects.</summary>
    public FwPossibilityListKind? Kind { get; init; }
    /// <summary>Set for a list whose items have a type of their own, such as parts of speech.</summary>
    public FwTypedListKind? TypedKind { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public bool IsSorted { get; init; }
    public bool IsClosed { get; init; }
    public bool IsVernacular { get; init; }
    public bool PreventDuplicates { get; init; }
    public bool PreventNodeChoices { get; init; }
    public bool UseExtendedFields { get; init; }
    public int PreventChoiceAboveLevel { get; init; }
    public int Depth { get; init; }
    public int DisplayOption { get; init; }
    /// <summary>liblcm's class id of the items.</summary>
    public int ItemClass { get; init; }
    /// <summary>liblcm's WritingSystemServices constant for the writing systems the items' names are in.</summary>
    public int WritingSystemSelector { get; init; }
    public string? WritingSystem { get; init; }
    public string? HelpFile { get; init; }
    public Guid ListVersion { get; init; }
}

public enum FwTypedListKind
{
    PartsOfSpeech,
    SemanticDomains,
    MorphTypes,
    Publications,
    ComplexFormTypes,
    VariantTypes,
    LexicalRelationTypes,
}

/// <summary>
/// What an item of any FLEx list has beyond its name, abbreviation and place. The dictionary renderer doesn't need it, so
/// it isn't on the items themselves: those are read again with every entry that refers to them.
/// </summary>
public record FwPossibilityDetails
{
    /// <summary>The id of the item.</summary>
    public required Guid Id { get; init; }
    /// <summary>Empty for semantic domains and morph types, whose MiniLcm classes have it.</summary>
    public RichMultiString Description { get; init; } = new();
    public FwText? Discussion { get; init; }
    public string? HelpId { get; init; }
    public int SortSpec { get; init; }
    public int ForeColor { get; init; }
    public int BackColor { get; init; }
    public int UnderColor { get; init; }
    public int UnderStyle { get; init; }
    public bool IsHidden { get; init; }
    public bool IsProtected { get; init; }
    /// <summary>The questions that help people think of words. Semantic domains only.</summary>
    public List<FwDomainQuestion> Questions { get; init; } = [];
}

public record FwDomainQuestion
{
    public required Guid Id { get; init; }
    public MultiString Question { get; init; } = new();
    public MultiString ExampleWords { get; init; } = new();
    public RichMultiString ExampleSentences { get; init; } = new();
}
