namespace MiniLcm.Models.FieldWorks;

/// <summary>An entry's lexeme form or one of its other forms (allomorphs), as FLEx stores it.</summary>
public record FwAllomorph
{
    public required Guid Id { get; init; }
    public MultiString Form { get; init; } = new();
    public CustomFields CustomFields { get; init; } = [];
    public Guid? MorphTypeId { get; init; }
    /// <summary>True for an affix allomorph, false for a stem allomorph.</summary>
    public bool IsAffix { get; init; }
    /// <summary>True for a form that only stands for the others and is never written this way.</summary>
    public bool IsAbstract { get; init; }
}
