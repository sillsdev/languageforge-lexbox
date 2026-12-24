namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// The ExampleSentence that FwDataMiniLcmApi returns: ExampleSentence plus the FLEx data the dictionary renderer needs.
/// Read as a plain ExampleSentence by everything except the renderer. See README.md in this folder.
/// </summary>
public class FwExampleSentence : ExampleSentence
{
    public CustomFields CustomFields { get; set; } = [];
    public List<Publication> DoNotPublishIn { get; set; } = [];
}
