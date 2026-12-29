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
        "project: the linked files folder",
        "project: the user interface writing system (taken as en)",
        "project: writing systems' own digits",
    ];

    /// <summary>The API's FLEx lists, or an error: only a FieldWorks project has them.</summary>
    public static IFieldWorksReadApi FieldWorks(IMiniLcmReadApi api) => api as IFieldWorksReadApi
        ?? throw new NotSupportedException("The dictionary renderer reads FieldWorks projects only, through FwDataMiniLcmApi");

    public static async Task<ProjectFacts> Read(IMiniLcmReadApi api)
    {
        var fieldWorks = FieldWorks(api);
        var extendedNoteTypes = await fieldWorks.GetPossibilities(FwPossibilityListKind.ExtendedNoteTypes);
        var writingSystems = await api.GetWritingSystems();
        var allWritingSystems = await fieldWorks.GetFwWritingSystems()
            ?? throw new NotSupportedException("The dictionary renderer needs FLEx's own lists of writing systems");
        static List<string> Ids(IEnumerable<WritingSystem> list) => list.Select(ws => ws.WsId.Code).ToList();
        var currentVernacular = Ids(writingSystems.Vernacular);
        var currentAnalysis = Ids(writingSystems.Analysis);
        return new ProjectFacts
        {
            DefaultVernacular = currentVernacular.FirstOrDefault() ?? "",
            DefaultAnalysis = currentAnalysis.FirstOrDefault() ?? "",
            DefaultPronunciation = allWritingSystems.CurrentPronunciation.FirstOrDefault()?.WsId.Code ?? "",
            CurrentVernacular = currentVernacular,
            CurrentAnalysis = currentAnalysis,
            CurrentPronunciation = Ids(allWritingSystems.CurrentPronunciation),
            Vernacular = Ids(allWritingSystems.AllVernacular),
            Analysis = Ids(allWritingSystems.AllAnalysis),
            WritingSystems = allWritingSystems.AllVernacular.Concat(allWritingSystems.AllAnalysis)
                .DistinctBy(ws => ws.WsId.Code)
                .Select(ws => new WritingSystemFacts
                {
                    Id = ws.WsId.Code,
                    Abbreviation = ws.Abbreviation,
                    RightToLeft = ws is FwWritingSystem { RightToLeft: true },
                })
                .ToList(),
            ComplexFormTypes = await api.GetComplexFormTypes().Select(t => t.Id).ToListAsync(),
            VariantTypes = await fieldWorks.GetFwVariantTypes().Select(t => new VariantTypeFacts(t.Id, t.Inflectional is not null)).ToListAsync(),
            LexicalRelationTypes = await fieldWorks.GetLexicalRelationTypes().Where(t => t.ParentId is null)
                .Select(t => new RelationTypeFacts(t.Id, t.MappingType)).ToListAsync(),
            HasExtendedNoteTypeList = extendedNoteTypes is not null,
            ExtendedNoteTypes = extendedNoteTypes?.Select(t => t.Id).ToList(),
        };
    }
}
