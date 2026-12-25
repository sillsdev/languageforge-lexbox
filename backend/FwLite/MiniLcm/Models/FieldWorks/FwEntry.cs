namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The Entry that FwDataMiniLcmApi returns: Entry plus the FLEx data the dictionary renderer needs.
/// Read as a plain Entry by everything except the renderer. See README.md in this folder.
/// </summary>
public record FwEntry : Entry
{
    public CustomFields CustomFields { get; set; } = [];
    /// <summary>The object FLEx stores the lexeme form in; its text is also in <see cref="Entry.LexemeForm"/>.</summary>
    public FwAllomorph? LexemeFormAllomorph { get; set; }
    /// <summary>What this entry is a complex form or a variant of, reference by reference.</summary>
    public List<FwEntryRef> EntryRefs { get; set; } = [];
    /// <summary>
    /// The MSAs the entry owns. Its senses' <see cref="FwSense.GrammaticalInfo"/> are normally among them, but a project
    /// can have ones no sense uses, and a sense that uses another entry's.
    /// </summary>
    public List<FwGrammaticalInfo> GrammaticalInfos { get; set; } = [];
    public List<FwPronunciation> Pronunciations { get; set; } = [];
    public RichMultiString Restrictions { get; set; } = new();
    public RichMultiString Bibliography { get; set; } = new();
    public List<FwEtymology> Etymology { get; set; } = [];
    public List<FwAllomorph> AlternateForms { get; set; } = [];
    public List<FwPossibility> DialectLabels { get; set; } = [];
    public RichMultiString SummaryDefinition { get; set; } = new();
    /// <summary>The publications that show this entry only as a minor entry, not as a main one.</summary>
    public List<Publication> DoNotShowMainEntryIn { get; set; } = [];
    public bool DoNotUseForParsing { get; set; }
    /// <summary>What an import couldn't place, kept by FLEx as text.</summary>
    public RichString? ImportResidue { get; set; }
    /// <summary>The parts of a LIFT file that FLEx has no field for.</summary>
    public string? LiftResidue { get; set; }
}
