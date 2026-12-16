using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;

namespace MiniLcm.DictionaryRendering;

/// <summary>
/// The project-level facts the renderer needs, read through MiniLcm. What MiniLcm does not provide yet is left empty
/// or null and named in <see cref="Gaps"/>, so a render reports it rather than quietly differing from FLEx.
/// </summary>
public static class ProjectFactsReader
{
    /// <summary>Facts MiniLcm cannot give yet. Each one is a field or list to add to the FieldWorks types.</summary>
    public static readonly IReadOnlyList<string> Gaps =
    [
        "project: variant types",
        "project: lexical relation types",
        "project: extended note types",
        "project: the linked files folder",
        "project: the user interface writing system (taken as en)",
        "project: writing systems' own digits",
    ];

    public static async Task<ProjectFacts> Read(IMiniLcmReadApi api)
    {
        var writingSystems = await api.GetWritingSystems() as FwWritingSystems
            ?? throw new NotSupportedException("The dictionary renderer reads FieldWorks projects only, through FwDataMiniLcmApi");
        static List<string> Ids(IEnumerable<WritingSystem> list) => list.Select(ws => ws.WsId.Code).ToList();
        var currentVernacular = Ids(writingSystems.Vernacular);
        var currentAnalysis = Ids(writingSystems.Analysis);
        return new ProjectFacts
        {
            DefaultVernacular = currentVernacular.FirstOrDefault() ?? "",
            DefaultAnalysis = currentAnalysis.FirstOrDefault() ?? "",
            DefaultPronunciation = writingSystems.CurrentPronunciation.FirstOrDefault()?.WsId.Code ?? "",
            CurrentVernacular = currentVernacular,
            CurrentAnalysis = currentAnalysis,
            CurrentPronunciation = Ids(writingSystems.CurrentPronunciation),
            Vernacular = Ids(writingSystems.AllVernacular),
            Analysis = Ids(writingSystems.AllAnalysis),
            WritingSystems = writingSystems.AllVernacular.Concat(writingSystems.AllAnalysis)
                .DistinctBy(ws => ws.WsId.Code)
                .Select(ws => new WritingSystemFacts
                {
                    Id = ws.WsId.Code,
                    Abbreviation = ws.Abbreviation,
                    RightToLeft = ws is FwWritingSystem { RightToLeft: true },
                })
                .ToList(),
            ComplexFormTypes = await api.GetComplexFormTypes().Select(t => t.Id).ToListAsync(),
        };
    }
}
