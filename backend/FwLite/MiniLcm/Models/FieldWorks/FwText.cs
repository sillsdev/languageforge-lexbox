namespace MiniLcm.Models.FieldWorks;

/// <summary>A text of one or more paragraphs (StText).</summary>
public record FwText
{
    public required Guid Id { get; init; }
    public bool RightToLeft { get; init; }
    public List<FwParagraph> Paragraphs { get; init; } = [];
}

public record FwParagraph
{
    public required Guid Id { get; init; }
    public RichString? Contents { get; init; }
    /// <summary>The paragraph's own formatting. Its <see cref="RichSpan.Text"/> is empty.</summary>
    public RichSpan? Style { get; init; }
    /// <summary>The sentences FLEx split the text into. Empty until someone opens it for analysis.</summary>
    public List<FwSegment> Segments { get; init; } = [];
}

/// <summary>Where a sentence starts (Segment). Its translations and word analyses aren't read.</summary>
public record FwSegment
{
    public required Guid Id { get; init; }
    public int BeginOffset { get; init; }
}
