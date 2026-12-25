using FwLiteRoundTrip.Tests.Compare;
using SIL.LCModel.Core.Cellar;

namespace FwLiteRoundTrip.Tests;

/// <summary>Checks the comparer itself on hand-written fwdata, so a passing round-trip means something.</summary>
public class FwDataComparerTests
{
    private static readonly LcmModelInfo Model = new(
        new()
        {
            ["CmObject"] = null,
            ["LangProject"] = "CmObject",
            ["LexDb"] = "CmObject",
            ["LexEntry"] = "CmObject",
            ["MoForm"] = "CmObject",
            ["MoStemAllomorph"] = "MoForm",
            ["LexSense"] = "CmObject",
            ["CmPossibility"] = "CmObject",
            ["CmSemanticDomain"] = "CmPossibility",
        },
        new()
        {
            ["LangProject"] = new() { ["LexDb"] = CellarPropertyType.OwningAtomic },
            ["LexDb"] = new() { ["Name"] = CellarPropertyType.MultiUnicode },
            ["LexEntry"] = new() { ["LexemeForm"] = CellarPropertyType.OwningAtomic, ["Senses"] = CellarPropertyType.OwningSequence, ["DoNotUseForParsing"] = CellarPropertyType.Boolean },
            ["LexSense"] = new()
            {
                ["Gloss"] = CellarPropertyType.MultiUnicode,
                ["Definition"] = CellarPropertyType.MultiString,
                ["SemanticDomains"] = CellarPropertyType.ReferenceCollection,
                ["Subsenses"] = CellarPropertyType.OwningSequence,
            },
            ["CmPossibility"] = new() { ["Description"] = CellarPropertyType.MultiString },
            ["MoForm"] = new() { ["Form"] = CellarPropertyType.MultiUnicode },
        });

    private const string LpA = "00000000-0000-0000-0000-00000000000a";
    private const string LpB = "00000000-0000-0000-0000-00000000000b";
    private const string Entry = "11111111-0000-0000-0000-000000000001";
    private const string Sense1 = "22222222-0000-0000-0000-000000000001";
    private const string Sense2 = "22222222-0000-0000-0000-000000000002";
    private const string Dom1 = "33333333-0000-0000-0000-000000000001";
    private const string Dom2 = "33333333-0000-0000-0000-000000000002";

    /// <summary>
    /// A minimal project; the LangProject and LexDb guids vary to exercise container pairing. The entry is
    /// unowned, as in real fwdata (LexDb.Entries is virtual).
    /// </summary>
    private static string Project(string lp, string lexDb, string senses, string sense1Body, string sense2Body = "", string entryExtra = "") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <languageproject version="7000072">
        <rt class="LangProject" guid="{lp}"><LexDb><objsur guid="{lexDb}" t="o" /></LexDb></rt>
        <rt class="LexDb" guid="{lexDb}" ownerguid="{lp}"><Name><AUni ws="en">Lexicon</AUni></Name></rt>
        <rt class="LexEntry" guid="{Entry}"><Senses>{senses}</Senses>{entryExtra}</rt>
        <rt class="LexSense" guid="{Sense1}" ownerguid="{Entry}">{sense1Body}</rt>
        {(sense2Body.Length > 0 ? $"""<rt class="LexSense" guid="{Sense2}" ownerguid="{Entry}">{sense2Body}</rt>""" : "")}
        </languageproject>
        """;

    private static string Obj(string guid, char t = 'o') => $"""<objsur guid="{guid}" t="{t}" />""";
    private const string Gloss = """<Gloss><AUni ws="en">dog</AUni></Gloss>""";

    private static RoundTripComparison Compare(string orig, string rt, Blacklist? blacklist = null) =>
        new FwDataComparer(Model, blacklist ?? Blacklist.Empty).Compare(FwDataFile.OpenString(orig), FwDataFile.OpenString(rt));

    private static string[] FailingKeys(RoundTripComparison r) => r.Failures.Select(f => f.Key).ToArray();

    [Fact]
    public void IdenticalProjectsWithDifferentContainerGuidsMatch()
    {
        var result = Compare(
            Project(LpA, "dddddddd-0000-0000-0000-000000000001", Obj(Sense1), Gloss),
            Project(LpB, "dddddddd-0000-0000-0000-000000000002", Obj(Sense1), Gloss));
        FailingKeys(result).Should().BeEmpty();
        result.OriginalObjectsInScope.Should().Be(3); // LexDb, entry, sense
    }

    [Fact]
    public void MissingUnownedEntryIsReported()
    {
        var orig = Project(LpA, LpB, Obj(Sense1), Gloss);
        var rt = """
            <?xml version="1.0" encoding="utf-8"?>
            <languageproject version="7000072">
            <rt class="LangProject" guid="00000000-0000-0000-0000-00000000000a"><LexDb><objsur guid="00000000-0000-0000-0000-00000000000b" t="o" /></LexDb></rt>
            <rt class="LexDb" guid="00000000-0000-0000-0000-00000000000b" ownerguid="00000000-0000-0000-0000-00000000000a"><Name><AUni ws="en">Lexicon</AUni></Name></rt>
            </languageproject>
            """;
        var result = Compare(orig, rt);
        FailingKeys(result).Should().Equal("LexEntry.(missing)");
        result.OriginalObjectsInScope.Should().Be(3);
    }

    private static string WithLexemeForm(string project, string allomorph, string form) => project
        .Replace("<Senses>", $"<LexemeForm>{Obj(allomorph)}</LexemeForm><Senses>")
        .Replace("</languageproject>", $"""<rt class="MoStemAllomorph" guid="{allomorph}" ownerguid="{Entry}"><Form><AUni ws="fr">{form}</AUni></Form></rt></languageproject>""");

    private const string AlloA = "44444444-0000-0000-0000-000000000001";
    private const string AlloB = "44444444-0000-0000-0000-000000000002";

    [Fact]
    public void UnstableGuidObjectsArePairedThroughTheirOwnerAndCompared()
    {
        var orig = WithLexemeForm(Project(LpA, LpB, Obj(Sense1), Gloss), AlloA, "chien");
        var rtSame = WithLexemeForm(Project(LpA, LpB, Obj(Sense1), Gloss), AlloB, "chien");
        var rtChanged = WithLexemeForm(Project(LpA, LpB, Obj(Sense1), Gloss), AlloB, "chat");

        // Without the (guid) entry, a new guid is a missing + extra object.
        FailingKeys(Compare(orig, rtSame)).Should().BeEquivalentTo(["MoStemAllomorph.(missing)", "MoStemAllomorph.(extra)", "LexEntry.LexemeForm"]);

        var unstable = Blacklist.Parse(("MoForm.(guid)", "test"));
        FailingKeys(Compare(orig, rtSame, unstable)).Should().BeEmpty();
        FailingKeys(Compare(orig, rtChanged, unstable)).Should().Equal("MoStemAllomorph.Form");
    }

    [Fact]
    public void BooleanCaseIsIgnored()
    {
        FwDataComparer.Normalize(System.Xml.Linq.XElement.Parse("""<IsProtected val="true" />"""), CellarPropertyType.Boolean, g => g, _ => true)
            .Should().Be(FwDataComparer.Normalize(System.Xml.Linq.XElement.Parse("""<IsProtected val="True" />"""), CellarPropertyType.Boolean, g => g, _ => true));
    }

    [Theory]
    [InlineData("""<Run ws="en">a </Run><Run ws="en">dog</Run>""", """<Run ws="en">a dog</Run>""", true)]
    [InlineData("""<Run ws="en">a </Run>  <Run ws="en">dog</Run>""", """<Run ws="en">a dog</Run>""", true)]
    [InlineData("""<Run ws="en">a </Run><Run ws="en">dog</Run>""", """<Run ws="en">a cat</Run>""", false)]
    [InlineData("""<Run ws="en">a </Run><Run ws="en" bold="on">dog</Run>""", """<Run ws="en">a dog</Run>""", false)]
    [InlineData("""<Run ws="en">a </Run><Run ws="fr">dog</Run>""", """<Run ws="en">a dog</Run>""", false)]
    [InlineData("""<Run ws="en">a</Run><Run ws="fr">b</Run><Run ws="en">c</Run>""", """<Run ws="en">ac</Run><Run ws="fr">b</Run>""", false)]
    public void HowTextIsSplitIntoEqualRunsIsIgnored(string original, string roundTrip, bool same)
    {
        string Definition(string runs) => Project(LpA, LpB, Obj(Sense1), $"""<Definition><AStr ws="en">{runs}</AStr></Definition>""");
        FailingKeys(Compare(Definition(original), Definition(roundTrip))).Should().Equal(same ? [] : ["LexSense.Definition"]);
    }

    [Fact]
    public void OnlyTextInWritingSystemsLiblcmDropsIsNotCompared()
    {
        var orig = Project(LpA, LpB, Obj(Sense1), """<Gloss><AUni ws="en">dog</AUni><AUni ws="fr">chien</AUni><AUni ws="es">perro</AUni></Gloss>""");
        var rt = Project(LpA, LpB, Obj(Sense1), Gloss);
        RoundTripComparison Run(params string[] unloaded) => new FwDataComparer(Model, Blacklist.Empty, unloadedWritingSystems: unloaded.ToHashSet())
            .Compare(FwDataFile.OpenString(orig), FwDataFile.OpenString(rt));

        FailingKeys(Run()).Should().Equal("LexSense.Gloss");
        FailingKeys(Run("fr")).Should().Equal("LexSense.Gloss");
        var both = Run("fr", "es");
        FailingKeys(both).Should().BeEmpty();
        both.UnloadedTexts.Should().BeEquivalentTo(new Dictionary<string, int> { ["LexSense.Gloss"] = 2 });
    }

    [Fact]
    public void ChangedGlossIsReported()
    {
        var result = Compare(
            Project(LpA, LpA.Replace('a', 'd'), Obj(Sense1), Gloss),
            Project(LpA, LpA.Replace('a', 'd'), Obj(Sense1), """<Gloss><AUni ws="en">cat</AUni></Gloss>"""));
        FailingKeys(result).Should().Equal("LexSense.Gloss");
        var example = result.Keys["LexSense.Gloss"].Examples.Single();
        example.Expected.Should().Be("en: dog");
        example.Actual.Should().Be("en: cat");
        example.Entry.Should().Be(Guid.Parse(Entry));
    }

    [Fact]
    public void DroppedFieldIsReportedAndBlacklistIgnoresIt()
    {
        var orig = Project(LpA, LpB, Obj(Sense1), Gloss + """<Definition><AStr ws="en"><Run ws="en">a dog</Run></AStr></Definition>""");
        var rt = Project(LpA, LpB, Obj(Sense1), Gloss);
        FailingKeys(Compare(orig, rt)).Should().Equal("LexSense.Definition");

        var ignored = Compare(orig, rt, Blacklist.Parse(("LexSense.Definition", "test")));
        FailingKeys(ignored).Should().BeEmpty();
        ignored.Keys["LexSense.Definition"].Diffs.Should().Be(1);
        ignored.Keys["LexSense.Definition"].IgnoredBy.Should().Be("LexSense.Definition");
    }

    [Fact]
    public void BlacklistMatchesBaseClassesAndGlobs()
    {
        var blacklist = Blacklist.Parse(("CmPossibility.Desc*", "test"), ("*.DateModified", "test"), ("CmPossibility", "test"));
        blacklist.Match("CmSemanticDomain", "Description", Model).Should().NotBeNull();
        blacklist.Match("LexEntry", "DateModified", Model).Should().NotBeNull();
        blacklist.Match("LexEntry", "Description", Model).Should().BeNull();
        blacklist.IgnoresClass("CmSemanticDomain", Model).Should().BeTrue();
        blacklist.IgnoresClass("LexSense", Model).Should().BeFalse();
    }

    [Fact]
    public void EmptyAndMissingValuesAreEqual()
    {
        var result = Compare(
            Project(LpA, LpB, Obj(Sense1), Gloss + """<Definition><AStr ws="en" /></Definition>""", entryExtra: """<DoNotUseForParsing val="False" />"""),
            Project(LpA, LpB, Obj(Sense1), Gloss));
        FailingKeys(result).Should().BeEmpty();
    }

    [Fact]
    public void MissingSenseIsReportedOnceWithOwnerFieldDiff()
    {
        var result = Compare(
            Project(LpA, LpB, Obj(Sense1) + Obj(Sense2), Gloss, Gloss),
            Project(LpA, LpB, Obj(Sense1), Gloss));
        FailingKeys(result).Should().BeEquivalentTo(["LexSense.(missing)", "LexEntry.Senses"]);
    }

    [Fact]
    public void ExtraSenseIsReported()
    {
        var result = Compare(
            Project(LpA, LpB, Obj(Sense1), Gloss),
            Project(LpA, LpB, Obj(Sense1) + Obj(Sense2), Gloss, Gloss));
        FailingKeys(result).Should().BeEquivalentTo(["LexSense.(extra)", "LexEntry.Senses"]);
    }

    [Fact]
    public void SequenceOrderMattersButCollectionOrderDoesNot()
    {
        var reordered = Compare(
            Project(LpA, LpB, Obj(Sense1) + Obj(Sense2), Gloss, Gloss),
            Project(LpA, LpB, Obj(Sense2) + Obj(Sense1), Gloss, Gloss));
        FailingKeys(reordered).Should().Equal("LexEntry.Senses");

        var domains = Compare(
            Project(LpA, LpB, Obj(Sense1), $"<SemanticDomains>{Obj(Dom1, 'r')}{Obj(Dom2, 'r')}</SemanticDomains>"),
            Project(LpA, LpB, Obj(Sense1), $"<SemanticDomains>{Obj(Dom2, 'r')}{Obj(Dom1, 'r')}</SemanticDomains>"));
        FailingKeys(domains).Should().BeEmpty();
    }

    [Fact]
    public void IgnoredOwningFieldPrunesOwnedObjects()
    {
        var orig = Project(LpA, LpB, Obj(Sense1), Gloss + $"<Subsenses>{Obj(Sense2)}</Subsenses>", Gloss);
        var rt = Project(LpA, LpB, Obj(Sense1), Gloss);
        FailingKeys(Compare(orig, rt)).Should().BeEquivalentTo(["LexSense.Subsenses", "LexSense.(missing)"]);
        FailingKeys(Compare(orig, rt, Blacklist.Parse(("LexSense.Subsenses", "test")))).Should().BeEmpty();
    }

    private static string WithCustomField(string project, string attributes, string value) => project
        .Replace("<rt class=\"LangProject\"", $"""<AdditionalFields><CustomField class="LexSense" name="Note" {attributes} /></AdditionalFields><rt class="LangProject" """)
        .Replace(Gloss, $"""{Gloss}<Custom name="Note">{value}</Custom>""");

    [Fact]
    public void CustomFieldDefinitionsAreCompared()
    {
        const string value = """<AStr ws="en"><Run ws="en">hm</Run></AStr>""";
        var plain = Project(LpA, LpB, Obj(Sense1), Gloss);
        var orig = WithCustomField(plain, """type="String" wsSelector="-1" """, value);
        FailingKeys(Compare(orig, orig)).Should().BeEmpty();
        FailingKeys(Compare(orig, WithCustomField(plain, """type="String" wsSelector="-2" """, value))).Should().Equal("CustomField.wsSelector");
        FailingKeys(Compare(orig, plain)).Should().BeEquivalentTo(["CustomField.(missing)", "LexSense.custom:Note"]);
        FailingKeys(Compare(plain, orig)).Should().BeEquivalentTo(["CustomField.(extra)", "LexSense.custom:Note"]);
    }

    [Fact]
    public void CustomStringsAreComparedByTextNotByTheElementHoldingThem()
    {
        var plain = Project(LpA, LpB, Obj(Sense1), Gloss);
        string With(string value) => WithCustomField(plain, """type="String" """, value);
        var current = With("""<AStr ws="en"><Run ws="en">hm</Run></AStr>""");
        FailingKeys(Compare(With("""<Str><Run ws="en">hm</Run></Str>"""), current)).Should().BeEmpty();
        FailingKeys(Compare(With("""<Str><Run ws="en">oh</Run></Str>"""), current)).Should().Equal("LexSense.custom:Note");
        FailingKeys(Compare(With("""<Str><Run ws="fr">hm</Run></Str>"""), current)).Should().Equal("LexSense.custom:Note");
        FailingKeys(Compare(With("<AStr ws=\"en\">\n<Run ws=\"en\"></Run>\n</AStr>"), With(""))).Should().BeEmpty();
    }

    [Fact]
    public void FilesNothingRefersToAreOutOfScope()
    {
        string WithFile(string sense) => Project(LpA, LpB, Obj(Sense1), sense)
            .Replace("</LexDb></rt>", $"</LexDb><Pictures>{Obj(Dom1)}</Pictures></rt>")
            .Replace("</languageproject>", $"""<rt class="CmFile" guid="{Dom1}" ownerguid="{LpA}"><InternalPath><Uni>a.png</Uni></InternalPath></rt></languageproject>""");
        var plain = Project(LpA, LpB, Obj(Sense1), Gloss);
        FailingKeys(Compare(WithFile(Gloss), plain)).Should().BeEmpty();
        FailingKeys(Compare(WithFile($"{Gloss}<SemanticDomains>{Obj(Dom1, 'r')}</SemanticDomains>"), plain))
            .Should().Contain("CmFile.(missing)");
    }

    [Fact]
    public void RichTextRunPropertiesAreCompared()
    {
        var result = Compare(
            Project(LpA, LpB, Obj(Sense1), """<Definition><AStr ws="en"><Run ws="en" bold="invert">a dog</Run></AStr></Definition>"""),
            Project(LpA, LpB, Obj(Sense1), """<Definition><AStr ws="en"><Run ws="en">a dog</Run></AStr></Definition>"""));
        FailingKeys(result).Should().Equal("LexSense.Definition");
    }
}
