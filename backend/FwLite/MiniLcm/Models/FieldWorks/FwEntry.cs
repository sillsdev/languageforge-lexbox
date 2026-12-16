namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The Entry that FwDataMiniLcmApi returns: Entry plus the FLEx data the dictionary renderer needs.
/// Read as a plain Entry by everything except the renderer. See README.md in this folder.
/// </summary>
public record FwEntry : Entry
{
    public List<FwEtymology> Etymology { get; set; } = [];
    public List<FwAllomorph> AlternateForms { get; set; } = [];
    public List<FwPossibility> DialectLabels { get; set; } = [];
    public RichMultiString SummaryDefinition { get; set; } = new();
    /// <summary>The publications that show this entry only as a minor entry, not as a main one.</summary>
    public List<Publication> DoNotShowMainEntryIn { get; set; } = [];
}
