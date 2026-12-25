namespace MiniLcm.Models.FieldWorks;

/// <summary>What FLEx stores about the lexicon as a whole (LexDb).</summary>
public record FwLexicon
{
    public required Guid Id { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public FwText? Introduction { get; init; }
    public bool IsHeadwordCitationForm { get; init; }
    public bool IsBodyInSeparateSubentry { get; init; }
    public List<FwResource> Resources { get; init; } = [];
}

/// <summary>Which version of a file that ships with FLEx was loaded into the project (CmResource).</summary>
public record FwResource
{
    public required Guid Id { get; init; }
    public string? Name { get; init; }
    public Guid Version { get; init; }
}
