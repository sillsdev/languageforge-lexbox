namespace MiniLcm.Models.FieldWorks;

/// <summary>One of an entry's etymologies, as FLEx stores it.</summary>
public record FwEtymology
{
    public required Guid Id { get; init; }
    public RichMultiString Form { get; init; } = new();
    public RichMultiString Gloss { get; init; } = new();
    public RichMultiString Comment { get; init; } = new();
    public RichMultiString LanguageNotes { get; init; } = new();
    public RichMultiString Note { get; init; } = new();
    public RichMultiString PrecComment { get; init; } = new();
    public RichMultiString Bibliography { get; init; } = new();
    /// <summary>The source languages, from FLEx's Languages list.</summary>
    public List<FwPossibility> Language { get; init; } = [];
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; init; }
}
