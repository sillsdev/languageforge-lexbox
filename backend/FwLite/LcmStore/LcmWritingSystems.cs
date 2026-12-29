using FwDataMiniLcmBridge.Collation;
using MiniLcm.Models;
using SIL.LCModel;
using SIL.LCModel.Core.WritingSystems;
using SIL.WritingSystems;

namespace LcmStore;

/// <summary>
/// The parts of writing systems that the sync with a .fwdata file never changes in FLEx. Here they have to be, because a device that
/// got the project by syncing doesn't have the .ldml files. It would write liblcm's defaults over what the others have.
/// </summary>
internal static class LcmWritingSystems
{
    /// <summary>
    /// Leaves out those that FLEx has but doesn't show. MiniLcm only lists what it shows, so they look new, but can't be made again.
    /// </summary>
    public static WritingSystems WithoutHidden(WritingSystems writingSystems, LcmCache cache)
    {
        var container = cache.ServiceLocator.WritingSystems;
        return writingSystems with
        {
            Vernacular = Without(writingSystems.Vernacular, container.VernacularWritingSystems, container.CurrentVernacularWritingSystems),
            Analysis = Without(writingSystems.Analysis, container.AnalysisWritingSystems, container.CurrentAnalysisWritingSystems),
        };

        static WritingSystem[] Without(WritingSystem[] list, IEnumerable<CoreWritingSystemDefinition> all, IEnumerable<CoreWritingSystemDefinition> shown)
        {
            var hidden = all.Except(shown).Select(ws => ws.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [.. list.Where(ws => !hidden.Contains(ws.WsId.Code))];
        }
    }

    /// <summary>Gives liblcm's writing systems the names and the sort orders that these have.</summary>
    public static void Apply(WritingSystems writingSystems, LcmCache cache)
    {
        // One that is used for both is one definition in FLEx
        foreach (var writingSystem in writingSystems.Vernacular.Concat(writingSystems.Analysis).DistinctBy(ws => ws.WsId))
        {
            if (!cache.ServiceLocator.WritingSystemManager.TryGet(writingSystem.WsId.Code, out var definition)) continue;
            if (writingSystem.Name.Length > 0 && definition.LanguageName != writingSystem.Name)
                definition.Language = new LanguageSubtag(definition.Language, writingSystem.Name);
            if (WritingSystemCollationExtractor.Extract(definition) != (writingSystem.IcuCollationRules, writingSystem.SystemCollationLocale))
                definition.DefaultCollation = ToCollation(writingSystem, definition);
        }
    }

    private static CollationDefinition ToCollation(WritingSystem writingSystem, CoreWritingSystemDefinition definition) =>
        writingSystem.IcuCollationRules is { Length: > 0 } rules
            ? new IcuRulesCollationDefinition("standard") { IcuRules = rules }
            : new SystemCollationDefinition { LanguageTag = writingSystem.SystemCollationLocale ?? definition.LanguageTag };
}
