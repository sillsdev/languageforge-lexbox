namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// An item of a FLEx list that MiniLcm does not model (usage types, dialect labels, etymology languages, ...), as
/// the dictionary renderer shows it. Also used for an inflectional affix slot, which has a name but no abbreviation.
/// </summary>
public record FwPossibility
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
}
