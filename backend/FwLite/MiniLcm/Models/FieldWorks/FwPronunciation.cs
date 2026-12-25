namespace MiniLcm.Models.FieldWorks;

/// <summary>One of an entry's pronunciations (LexPronunciation). Its location and media files are not read yet.</summary>
public record FwPronunciation
{
    public required Guid Id { get; init; }
    public MultiString Form { get; init; } = new();
    public RichString? CvPattern { get; init; }
    public RichString? Tone { get; init; }
    public List<Publication> DoNotPublishIn { get; init; } = [];
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; init; }
}
