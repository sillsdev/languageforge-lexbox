namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The WritingSystems that FwDataMiniLcmApi returns: the current writing systems, plus FLEx's other lists the
/// dictionary renderer needs. Read as plain WritingSystems by everything except the renderer. See README.md in this folder.
/// </summary>
public record FwWritingSystems : WritingSystems
{
    /// <summary>Every vernacular writing system of the project, current or not, in FLEx's order.</summary>
    public WritingSystem[] AllVernacular { get; set; } = [];
    /// <summary>Every analysis writing system of the project, current or not, in FLEx's order.</summary>
    public WritingSystem[] AllAnalysis { get; set; } = [];
    /// <summary>The current pronunciation writing systems (vernacular ones), in FLEx's order.</summary>
    public WritingSystem[] CurrentPronunciation { get; set; } = [];
}
