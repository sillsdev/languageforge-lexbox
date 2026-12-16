namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The WritingSystem that FwDataMiniLcmApi returns: WritingSystem plus the FLEx data the dictionary renderer needs.
/// Read as a plain WritingSystem by everything except the renderer. See README.md in this folder.
/// </summary>
public record FwWritingSystem : WritingSystem
{
    /// <summary>The script runs right to left.</summary>
    public bool RightToLeft { get; init; }
}
