namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// One of an entry's references to the entries or senses it is a complex form or a variant of (LexEntryRef). An entry
/// can have several; <see cref="Entry.Components"/> and <see cref="Entry.ComplexFormTypes"/> merge the complex form ones.
/// </summary>
public record FwEntryRef
{
    public required Guid Id { get; init; }
    public required FwEntryRefKind Kind { get; init; }
    /// <summary>True when FLEx is told not to show this entry as a minor entry because of this reference.</summary>
    public bool HideMinorEntry { get; init; }
    public RichMultiString Summary { get; init; } = new();
    /// <summary>The entries or senses referred to, in order.</summary>
    public List<Guid> ComponentIds { get; init; } = [];
    /// <summary>The components this complex form is a subentry of.</summary>
    public List<Guid> PrimaryComponentIds { get; init; } = [];
    /// <summary>The components that list this complex form among their complex forms.</summary>
    public List<Guid> ShowComplexFormInIds { get; init; } = [];
    public List<Guid> ComplexFormTypeIds { get; init; } = [];
    public List<Guid> VariantTypeIds { get; init; } = [];
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; init; }
}

public enum FwEntryRefKind
{
    Variant = 0,
    ComplexForm = 1,
}
