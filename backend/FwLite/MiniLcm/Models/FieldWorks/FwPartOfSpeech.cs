namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The PartOfSpeech that FwDataMiniLcmApi returns: PartOfSpeech plus the FLEx data the dictionary renderer needs.
/// Read as a plain PartOfSpeech by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwPartOfSpeech : PartOfSpeech;
