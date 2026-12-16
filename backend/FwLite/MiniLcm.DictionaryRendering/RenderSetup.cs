using MiniLcm.DictionaryRendering.Configuration;
using MiniLcm.Models;

namespace MiniLcm.DictionaryRendering;

/// <summary>
/// What a render takes from outside MiniLcm: the stylesheet's class names and character styles, what the picture files
/// say about themselves, and the vernacular sort order. FLEx works these out from its stylesheet, the media files and
/// ICU, none of which MiniLcm carries.
/// </summary>
public sealed record RenderInputs
{
    /// <summary>FLEx's stylesheet's class name for each configuration path (headword, headword-2, ...).</summary>
    public Dictionary<string, string> ClassNames { get; init; } = [];
    /// <summary>Inline CSS for each character style, by style name and then writing system.</summary>
    public Dictionary<string, Dictionary<string, string>> RunStyles { get; init; } = [];
    public Dictionary<Guid, PictureFacts> Pictures { get; init; } = [];
    public Dictionary<string, int> SortRanks { get; init; } = [];
}

/// <summary>A render's data and settings, read through MiniLcm, with everything the reading could not provide.</summary>
public sealed record RenderSetup(RenderBundle Bundle, Lexicon Lexicon, IReadOnlyList<string> Gaps)
{
    /// <summary>
    /// Reads the project and the configuration through <paramref name="api"/> (a FieldWorks project, for now) and loads the
    /// configuration as FLEx does. <paramref name="publication"/> is a publication's name; null means the first, as FLEx's
    /// export picks it.
    /// </summary>
    public static async Task<RenderSetup> Read(IMiniLcmReadApi api, string configurationId, RenderInputs inputs, string? publication = null)
    {
        var gaps = new List<string>(ProjectFactsReader.Gaps);
        gaps.AddRange(MiniLcmLexicon.Gaps);
        var project = await ProjectFactsReader.Read(api);
        var publications = await api.GetPublications().ToListAsync();
        var chosen = publication == null
            ? publications.FirstOrDefault()
            : publications.FirstOrDefault(p => p.Name.Values.Values.Contains(publication))
              ?? throw new ArgumentException($"The project has no publication '{publication}'", nameof(publication));
        project.Publication = chosen?.Id;
        project.LexDb = MiniLcmLexicon.LexDb;

        var configuration = await api.GetDictionaryConfiguration(configurationId)
            ?? throw new ArgumentException($"The project has no dictionary configuration '{configurationId}'", nameof(configurationId));
        if (configuration.HomographConfiguration is { } homographs)
        {
            project.Homographs = new HomographFacts
            {
                NumberBefore = homographs.HomographNumberBefore,
                ShowNumberMain = homographs.ShowHwNumber,
                ShowNumberCrossRef = homographs.ShowHwNumInCrossRef,
                ShowNumberReversalCrossRef = homographs.ShowHwNumInReversalCrossRef,
                ShowSenseNumberCrossRef = homographs.ShowSenseNumber,
                ShowSenseNumberReversalCrossRef = homographs.ShowSenseNumberReversal,
                WritingSystem = string.IsNullOrEmpty(homographs.HomographWritingSystem) ? null : homographs.HomographWritingSystem,
                CustomNumbers = (homographs.CustomHomographNumbers ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            };
        }
        else
        {
            gaps.Add("project: homograph settings kept in the project, used when the configuration has none");
        }
        var facts = ConfigurationLoader.Load(configuration, project, gaps);

        var bundle = new RenderBundle
        {
            Project = project,
            Configuration = facts,
            ClassNames = inputs.ClassNames,
            RunStyles = inputs.RunStyles,
            Pictures = inputs.Pictures,
            SortRanks = inputs.SortRanks,
        };
        return new RenderSetup(bundle, await MiniLcmLexicon.Read(api), gaps.Distinct().ToList());
    }
}
