namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The Entry that FwDataMiniLcmApi returns: Entry plus the FLEx data the dictionary renderer needs.
/// Read as a plain Entry by everything except the renderer. See README.md in this folder.
/// </summary>
public record FwEntry : Entry;
