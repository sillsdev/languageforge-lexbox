namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The ExampleSentence that FwDataMiniLcmApi returns: ExampleSentence plus the FLEx data the dictionary renderer needs.
/// Read as a plain ExampleSentence by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwExampleSentence : ExampleSentence
{
    public CustomFields CustomFields { get; set; } = [];
    public List<Publication> DoNotPublishIn { get; set; } = [];
    /// <summary>The translations with another type than a free translation, or without one.</summary>
    public List<FwTranslationType> TranslationTypes { get; set; } = [];
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; set; }
}

public record FwTranslationType
{
    public required Guid TranslationId { get; init; }
    /// <summary>An item of the <see cref="FwPossibilityListKind.TranslationTypes"/> list. Null when FLEx has none.</summary>
    public Guid? TypeId { get; init; }
}
