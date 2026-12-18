using LcmCrdt.Culture;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm.Culture;
using MiniLcm.Models;
using SIL.WritingSystems;

namespace LcmCrdt.Tests.Culture;

public class WritingSystemCollatorProviderTests
{
    private static IWritingSystemCollatorProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IMiniLcmCultureProvider, LcmCrdtCultureProvider>();
        services.AddSingleton<IWritingSystemCollatorProvider, WritingSystemCollatorProvider>();
        return services.BuildServiceProvider().GetRequiredService<IWritingSystemCollatorProvider>();
    }

    private static WritingSystem BaseWs() => new()
    {
        Id = Guid.NewGuid(),
        WsId = "en",
        Name = "English",
        Abbreviation = "En",
        Font = "Arial",
        Type = WritingSystemType.Vernacular,
    };

    [Fact]
    public void GetCollator_UsesIcuCollator_WhenLocaleSet()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { SystemCollationLocale = "de" });
        collator.Should().BeOfType<IcuCollator>();
    }

    [Fact]
    public void GetCollator_UsesIcuCollator_WhenRulesSet()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { IcuCollationRules = "&a < b" });
        collator.Should().BeOfType<IcuCollator>();
    }

    [Fact]
    public void GetCollator_PrefersRulesOverLocale_WhenBothSet()
    {
        var provider = CreateProvider();
        // the locale alone sorts a before z; the rules put z first
        var collator = provider.GetCollator(BaseWs() with { IcuCollationRules = "&z < a", SystemCollationLocale = "sv" });
        collator.Compare("z", "a").Should().BeLessThan(0);
    }

    [Fact]
    public void GetCollator_UsesIcuCollator_WhenCollationUnset()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { IcuCollationRules = null, SystemCollationLocale = null });
        collator.Should().BeOfType<IcuCollator>();
    }

    [Fact]
    public void DefaultCollator_SortsByTheWritingSystemsOwnLocale()
    {
        var provider = CreateProvider();
        // ICU root sorts Latin before Thai; the Thai tailoring puts Thai first
        provider.GetCollator(BaseWs() with { WsId = "th" }).Compare("ลาบ", "test").Should().BeLessThan(0);
        provider.GetCollator(BaseWs() with { WsId = "en" }).Compare("ลาบ", "test").Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData("th-Zxxx-x-audio")]
    [InlineData("en-Shaw")]
    [InlineData("qaa-x-made-up")]
    [InlineData("default")]
    public void DefaultCollator_UsesIcu_ForTagsIcuHasNoCollationFor(string wsId)
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { WsId = wsId });
        collator.Should().BeOfType<IcuCollator>();
        collator.Compare("a", "b").Should().BeLessThan(0);
    }

    [Theory]
    [InlineData("ลาบ", "test")]
    [InlineData("test", "ลาบ")]
    [InlineData("Ab", "ab")]
    [InlineData("ไนไก", "ลาบ")]
    [InlineData("same", "same")]
    [InlineData("", "a")]
    public void CompareUtf8_AgreesWithCompare(string x, string y)
    {
        var collator = IcuCollator.FromLocale("th");
        var utf8 = collator.CompareUtf8(System.Text.Encoding.UTF8.GetBytes(x), System.Text.Encoding.UTF8.GetBytes(y));
        Math.Sign(utf8).Should().Be(Math.Sign(collator.Compare(x, y)));
    }

    [Fact]
    public void RootCollator_SortsLatinBeforeThai()
    {
        IcuCollator.Root().Compare("test", "ลาบ").Should().BeLessThan(0);
    }

    [Fact]
    public void IcuRulesCollator_SortsByCustomRules()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { IcuCollationRules = "&z < a" });
        collator.Compare("z", "a").Should().BeLessThan(0);
    }

    [Fact]
    public void IcuRulesCollator_ReversesAAndB()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { IcuCollationRules = "&b < a &B < A" });
        collator.Compare("Banane", "Apfel").Should().BeLessThan(0);
    }

    [Fact]
    public void IcuRulesCollator_DecodesUnicodeEscapes()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { IcuCollationRules = @"&z < \u0061" });
        collator.Compare("z", "a").Should().BeLessThan(0);
    }

    [Fact]
    public void IcuLocaleCollator_SortsByLocale()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { SystemCollationLocale = "sv" });
        // Swedish sorts ä after z
        collator.Compare("ä", "z").Should().BeGreaterThan(0);
    }

    [Fact]
    public void DefaultCollator_PrefersLowercaseOnCaseInsensitiveTie()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs());
        collator.Compare("Ab", "ab").Should().BeGreaterThan(0);
        // case only breaks ties, it doesn't outrank the letters
        collator.Compare("Ab", "ac").Should().BeLessThan(0);
    }

    [Fact]
    public void GetCollator_FallsBackToDefaultCollation_WhenRulesInvalid()
    {
        var provider = CreateProvider();
        var collator = provider.GetCollator(BaseWs() with { WsId = "th", IcuCollationRules = "not valid icu rules <<<<" });
        collator.Should().BeOfType<IcuCollator>();
        collator.Compare("ลาบ", "test").Should().BeLessThan(0);
    }
}
