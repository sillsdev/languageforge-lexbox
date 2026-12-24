namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The ComplexFormType that FwDataMiniLcmApi returns: ComplexFormType plus the FLEx data the dictionary renderer needs.
/// Read as a plain ComplexFormType by everything except the renderer. See README.md in this folder.
/// </summary>
public record FwComplexFormType : ComplexFormType
{
    /// <summary>The type this one is nested under. Null at the top of the list.</summary>
    public Guid? ParentId { get; init; }
    public MultiString ReverseName { get; init; } = new();
    public MultiString Abbreviation { get; init; } = new();
    /// <summary>The abbreviation FLEx shows on the component's side ("comp. of").</summary>
    public MultiString ReverseAbbr { get; init; } = new();
}
