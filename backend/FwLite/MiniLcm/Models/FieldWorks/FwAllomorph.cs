namespace MiniLcm.Models.FieldWorks;

/// <summary>One of an entry's other forms (allomorphs), as FLEx stores it.</summary>
public record FwAllomorph
{
    public required Guid Id { get; init; }
    public MultiString Form { get; init; } = new();
    public Guid? MorphTypeId { get; init; }
    /// <summary>True for an affix allomorph, false for a stem allomorph.</summary>
    public bool IsAffix { get; init; }
}
