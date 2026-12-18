using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using MiniLcm.Culture;
using MiniLcm.Models;
using SIL.WritingSystems;

namespace LcmCrdt.Culture;

public class WritingSystemCollatorProvider(
    IMemoryCache cache,
    IMiniLcmCultureProvider cultureProvider,
    ILogger<WritingSystemCollatorProvider> logger) : IWritingSystemCollatorProvider
{
    public ICollator GetCollator(WritingSystem writingSystem)
    {
        return cache.GetOrCreate(CacheKey(writingSystem), entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromHours(1);
            return CreateCollator(writingSystem);
        }) ?? CreateCollator(writingSystem);
    }

    private ICollator CreateCollator(WritingSystem writingSystem)
    {
        // Rules win over the locale: they're explicit tailoring for this writing system, and FLEx only falls
        // back to a system collation when the rules are empty or invalid. The validator rejects both being set.
        // https://github.com/sillsdev/FieldWorks/blob/32068b620/Src/Common/Filters/RecordSorter.cs#L2213-L2217
        if (!string.IsNullOrEmpty(writingSystem.IcuCollationRules))
        {
            return TryCreateRulesCollator(writingSystem);
        }

        if (!string.IsNullOrEmpty(writingSystem.SystemCollationLocale))
        {
            return TryCreateLocaleCollator(writingSystem);
        }

        return CreateDefaultCollator(writingSystem);
    }

    /// <summary>
    /// No imported collation: ICU's collation for the writing system's own language, then ICU root, and
    /// .NET's culture comparison only when ICU is unavailable. .NET's comparison differs per platform,
    /// so it must stay the last resort.
    /// </summary>
    private ICollator CreateDefaultCollator(WritingSystem writingSystem)
    {
        try
        {
            return IcuCollator.FromLocale(writingSystem.WsId.Code);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to create ICU collator for writing system '{WsId}'; using ICU root collation",
                writingSystem.WsId);
        }

        try
        {
            return IcuCollator.Root();
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to create ICU root collator for writing system '{WsId}'; using .NET collation fallback",
                writingSystem.WsId);
            return new LegacyCompareInfoCollator(cultureProvider.GetCompareInfo(writingSystem));
        }
    }

    private ICollator TryCreateLocaleCollator(WritingSystem writingSystem)
    {
        try
        {
            return IcuCollator.FromLocale(writingSystem.SystemCollationLocale!);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to create ICU locale collator for '{Locale}' on writing system '{WsId}'; using .NET collation fallback",
                writingSystem.SystemCollationLocale,
                writingSystem.WsId);
            return CreateCultureCollator(writingSystem.SystemCollationLocale!);
        }
    }

    private ICollator TryCreateRulesCollator(WritingSystem writingSystem)
    {
        try
        {
            return IcuCollator.FromRules(writingSystem.IcuCollationRules!);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to create ICU rules collator for writing system '{WsId}'; using default collation",
                writingSystem.WsId);
            return CreateDefaultCollator(writingSystem);
        }
    }

    private ICollator CreateCultureCollator(string locale)
    {
        try
        {
            return new CultureCompareInfoCollator(CultureInfo.GetCultureInfo(locale).CompareInfo);
        }
        catch (CultureNotFoundException ex)
        {
            logger.LogWarning(ex, "Unknown system collation locale '{Locale}'; using invariant collation", locale);
            return new CultureCompareInfoCollator(CultureInfo.InvariantCulture.CompareInfo);
        }
    }

    private static string CacheKey(WritingSystem writingSystem) =>
        $"collator|{writingSystem.WsId}|{writingSystem.Type}|{writingSystem.IcuCollationRules}|{writingSystem.SystemCollationLocale}";
}
