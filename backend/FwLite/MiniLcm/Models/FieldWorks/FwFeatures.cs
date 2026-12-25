namespace MiniLcm.Models.FieldWorks;

/// <summary>A set of features with their values, such as [class: 1, number: singular] (FsFeatStruc).</summary>
public record FwFeatureStructure
{
    public required Guid Id { get; init; }
    /// <summary>The <see cref="FwFeatureType"/>.</summary>
    public Guid? TypeId { get; init; }
    public List<FwFeatureValue> Values { get; init; } = [];
    public List<FwFeatureAlternatives> Alternatives { get; init; } = [];

    public FwFeatureStructure Copy() => this with
    {
        Values = Values.ConvertAll(value => value.Copy()),
        Alternatives = Alternatives.ConvertAll(alternatives => alternatives.Copy()),
    };
}

/// <summary>Feature structures of which any one applies (FsFeatStrucDisj).</summary>
public record FwFeatureAlternatives
{
    public required Guid Id { get; init; }
    public List<FwFeatureStructure> Structures { get; init; } = [];

    public FwFeatureAlternatives Copy() => this with { Structures = Structures.ConvertAll(structure => structure.Copy()) };
}

/// <summary>A feature with its value (FsFeatureSpecification). <see cref="Kind"/> says which property holds the value.</summary>
public record FwFeatureValue
{
    public required Guid Id { get; init; }
    public required FwFeatureValueKind Kind { get; init; }
    /// <summary>The <see cref="FwFeature"/>.</summary>
    public Guid? FeatureId { get; init; }
    public int RefNumber { get; init; }
    public int ValueState { get; init; }
    /// <summary>One <see cref="FwFeatureSymbol"/> for Closed and Negated, any number for AnyOf.</summary>
    public List<Guid> SymbolIds { get; init; } = [];
    /// <summary>The value for Complex, unless it is <see cref="Alternatives"/>.</summary>
    public FwFeatureStructure? Structure { get; init; }
    public FwFeatureAlternatives? Alternatives { get; init; }
    /// <summary>The value for Open.</summary>
    public MultiString Text { get; init; } = new();
    /// <summary>For Shared, the other <see cref="FwFeatureValue"/> that has the value.</summary>
    public Guid? SharedValueId { get; init; }

    public FwFeatureValue Copy() => this with { SymbolIds = [.. SymbolIds], Structure = Structure?.Copy(), Alternatives = Alternatives?.Copy(), Text = Text.Copy() };
}

public enum FwFeatureValueKind
{
    Closed,
    Complex,
    Open,
    Negated,
    AnyOf,
    Shared,
}

/// <summary>A feature the project defines, such as noun class (FsFeatDefn).</summary>
public record FwFeature
{
    public required Guid Id { get; init; }
    public required FwFeatureKind Kind { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public MultiString GlossAbbreviation { get; init; } = new();
    public MultiString RightGlossSeparator { get; init; } = new();
    public bool ShowInGloss { get; init; }
    public bool DisplayToRightOfValues { get; init; }
    public string? CatalogSourceId { get; init; }
    public FwFeatureValue? Default { get; init; }
    /// <summary>The values a Closed feature can have.</summary>
    public List<FwFeatureSymbol> Symbols { get; init; } = [];
    /// <summary>The <see cref="FwFeatureType"/> of a Complex feature's value.</summary>
    public Guid? TypeId { get; init; }
    /// <summary>The writing system of an Open feature's value.</summary>
    public string? WritingSystem { get; init; }
    public int WritingSystemSelector { get; init; }
}

public enum FwFeatureKind
{
    Closed,
    Complex,
    Open,
}

/// <summary>A value of a closed feature, such as singular (FsSymFeatVal).</summary>
public record FwFeatureSymbol
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public MultiString GlossAbbreviation { get; init; } = new();
    public MultiString RightGlossSeparator { get; init; } = new();
    public bool ShowInGloss { get; init; }
    public string? CatalogSourceId { get; init; }
}

/// <summary>Which features go together in a feature structure, such as agreement (FsFeatStrucType).</summary>
public record FwFeatureType
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public string? CatalogSourceId { get; init; }
    public List<Guid> FeatureIds { get; init; } = [];
}
