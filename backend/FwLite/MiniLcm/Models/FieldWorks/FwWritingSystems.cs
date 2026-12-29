namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// FLEx's lists of writing systems that <see cref="WritingSystems"/> doesn't have, for the dictionary renderer.
/// They can name a writing system that the project has no definition of, which isn't in here.
/// </summary>
public record FwWritingSystems
{
    /// <summary>Every vernacular writing system of the project, current or not, in FLEx's order.</summary>
    public WritingSystem[] AllVernacular { get; set; } = [];
    /// <summary>Every analysis writing system of the project, current or not, in FLEx's order.</summary>
    public WritingSystem[] AllAnalysis { get; set; } = [];
    /// <summary>The current pronunciation writing systems (vernacular ones), in FLEx's order.</summary>
    public WritingSystem[] CurrentPronunciation { get; set; } = [];
}
