namespace MiniLcm.Models.FieldWorks;

/// <summary>A kind of lexical relation (synonym, part/whole, ...) with every relation of that kind (LexRefType).</summary>
public record FwLexicalRelationType
{
    public required Guid Id { get; init; }
    public Guid? ParentId { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    /// <summary>The name seen from the other end, for a relation whose ends differ (whole, for part/whole).</summary>
    public MultiString ReverseName { get; init; } = new();
    public MultiString ReverseAbbreviation { get; init; } = new();
    /// <summary>liblcm's LexRefTypeTags.MappingTypes: what the relation links and whether its ends differ.</summary>
    public int MappingType { get; init; }
    public List<FwLexicalRelation> Relations { get; init; } = [];
}

/// <summary>Two or more related entries or senses (LexReference).</summary>
public record FwLexicalRelation
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Comment { get; init; } = new();
    /// <summary>The related entries or senses, in order. For an asymmetric relation the first is its head.</summary>
    public List<Guid> TargetIds { get; init; } = [];
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; init; }
}
