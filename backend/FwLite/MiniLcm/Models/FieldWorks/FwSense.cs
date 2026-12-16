namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The Sense that FwDataMiniLcmApi returns: Sense plus the FLEx data the dictionary renderer needs.
/// Read as a plain Sense by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwSense : Sense
{
    /// <summary>The sense's MSA. Null when FLEx has none.</summary>
    public FwGrammaticalInfo? GrammaticalInfo { get; set; }
    public RichString? ScientificName { get; set; }
    public RichMultiString Restrictions { get; set; } = new();
    public RichMultiString EncyclopedicInfo { get; set; } = new();
    public List<FwPossibility> UsageTypes { get; set; } = [];
    public List<FwPossibility> DialectLabels { get; set; } = [];
    public List<FwPossibility> DomainTypes { get; set; } = [];
    public FwPossibility? SenseType { get; set; }
}
