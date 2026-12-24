namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The Sense that FwDataMiniLcmApi returns: Sense plus the FLEx data the dictionary renderer needs.
/// Read as a plain Sense by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwSense : Sense
{
    public CustomFields CustomFields { get; set; } = [];
    /// <summary>
    /// The sense this one is a subsense of; null for a sense of the entry itself. <see cref="Entry.Senses"/> lists
    /// every sense, each one followed by its subsenses.
    /// </summary>
    public Guid? ParentSenseId { get; set; }
    /// <summary>The sense's MSA. Null when FLEx has none.</summary>
    public FwGrammaticalInfo? GrammaticalInfo { get; set; }
    public RichMultiString Exemplar { get; set; } = new();
    public RichString? ScientificName { get; set; }
    public RichMultiString Restrictions { get; set; } = new();
    public RichMultiString EncyclopedicInfo { get; set; } = new();
    public List<FwPossibility> UsageTypes { get; set; } = [];
    public List<FwPossibility> DialectLabels { get; set; } = [];
    public List<FwPossibility> DomainTypes { get; set; } = [];
    public FwPossibility? SenseType { get; set; }
    public FwPossibility? Status { get; set; }
    public List<FwExtendedNote> ExtendedNotes { get; set; } = [];
    public RichMultiString GeneralNote { get; set; } = new();
    public RichMultiString AnthropologyNote { get; set; } = new();
    public RichMultiString DiscourseNote { get; set; } = new();
    public RichMultiString GrammarNote { get; set; } = new();
    public RichMultiString PhonologyNote { get; set; } = new();
    public RichMultiString SemanticsNote { get; set; } = new();
    public RichMultiString SociolinguisticsNote { get; set; } = new();
    public RichMultiString Bibliography { get; set; } = new();
    public RichString? Source { get; set; }
    /// <summary>The publications that leave this sense out. An entry's are in <see cref="Entry.PublishIn"/>.</summary>
    public List<Publication> DoNotPublishIn { get; set; } = [];
}
