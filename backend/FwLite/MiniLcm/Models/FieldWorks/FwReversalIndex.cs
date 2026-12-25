namespace MiniLcm.Models.FieldWorks;

/// <summary>An index from an analysis language to the senses (ReversalIndex).</summary>
public record FwReversalIndex
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public string? WritingSystem { get; init; }
    /// <summary>The index has its own parts of speech: read them with GetPossibilities(listId).</summary>
    public Guid? PartsOfSpeechListId { get; init; }
}

public record FwReversalEntry
{
    public required Guid Id { get; init; }
    public required Guid ReversalIndexId { get; init; }
    /// <summary>The entry this one is a subentry of.</summary>
    public Guid? ParentId { get; init; }
    /// <summary>Its place among the subentries of its parent, from 0. FLEx keeps no order for the others.</summary>
    public int Index { get; init; }
    public MultiString Form { get; init; } = new();
    /// <summary>One of the reversal index's own parts of speech.</summary>
    public Guid? PartOfSpeechId { get; init; }
    public List<Guid> SenseIds { get; init; } = [];
}
