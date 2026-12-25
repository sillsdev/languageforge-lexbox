namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The Picture that FwDataMiniLcmApi returns: Picture plus the FLEx data the dictionary renderer needs.
/// Read as a plain Picture by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwPicture : Picture
{
    /// <summary>
    /// The path FLEx stores for the picture's file. <see cref="Picture.MediaUri"/> can't stand in for it: a file that's
    /// missing from the project has a path and no media id.
    /// </summary>
    public string? FilePath { get; set; }
    /// <summary>The <see cref="FwMediaFile"/>.</summary>
    public Guid? FileId { get; set; }
    public List<Publication> DoNotPublishIn { get; set; } = [];
}
