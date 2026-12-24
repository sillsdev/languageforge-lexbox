namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The PartOfSpeech that FwDataMiniLcmApi returns: PartOfSpeech plus the FLEx data the dictionary renderer needs.
/// Read as a plain PartOfSpeech by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwPartOfSpeech : PartOfSpeech
{
    /// <summary>The part of speech this one is nested under. Null at the top of the list.</summary>
    public Guid? ParentId { get; set; }
    /// <summary>Its place among the parts of speech with the same parent, from 0. GetPartsOfSpeech sorts by name.</summary>
    public int Index { get; set; }
    /// <summary>The slots of this part of speech's inflectional affixes, which <see cref="FwGrammaticalInfo.Slots"/> refers to.</summary>
    public List<FwPossibility> AffixSlots { get; set; } = [];
    /// <summary>The short form FLEx shows in a dictionary's grammatical info ("n", "v").</summary>
    public MultiString Abbreviation { get; set; } = new();
}
