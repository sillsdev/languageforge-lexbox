namespace MiniLcm.Models.FieldWorks;

/// <summary>A note on a sense with its own type and examples (LexExtendedNote).</summary>
public record FwExtendedNote
{
    public required Guid Id { get; init; }
    public FwPossibility? Type { get; init; }
    public RichMultiString Discussion { get; init; } = new();
    public List<FwExampleSentence> Examples { get; init; } = [];
}
