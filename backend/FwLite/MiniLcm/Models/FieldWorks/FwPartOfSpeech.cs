namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The PartOfSpeech that FwDataMiniLcmApi returns: PartOfSpeech plus the FLEx data the dictionary renderer needs.
/// Read as a plain PartOfSpeech by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwPartOfSpeech : PartOfSpeech
{
    /// <summary>The short form FLEx shows in a dictionary's grammatical info ("n", "v").</summary>
    public MultiString Abbreviation { get; set; } = new();
}
