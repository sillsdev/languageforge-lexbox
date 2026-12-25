namespace MiniLcm.Models.FieldWorks;

/// <summary>A folder that FLEx groups picture files in (CmFolder). It isn't a folder on disk.</summary>
public record FwMediaFolder
{
    public required Guid Id { get; init; }
    public Guid? ParentId { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
}

/// <summary>What FLEx stores about a picture file (CmFile). Several pictures can use the same one.</summary>
public record FwMediaFile
{
    public required Guid Id { get; init; }
    public required Guid FolderId { get; init; }
    public MultiString Name { get; init; } = new();
    public RichMultiString Description { get; init; } = new();
    public RichMultiString Copyright { get; init; } = new();
    /// <summary>The path in the project's linked files, or an absolute one.</summary>
    public string? Path { get; init; }
    public string? OriginalPath { get; init; }
}
