using MiniLcm.SyncHelpers;

namespace MiniLcm.Tests;

/// <summary>
/// Conformance tests for searching definitions, examples and example translations:
/// both IMiniLcmApi implementations must agree on which entries the extra fields find and where they rank.
/// </summary>
public abstract class SearchExtraFieldsTestsBase : MiniLcmTestBase
{
    // the query appears: in Headword's lexeme form, in Gloss's gloss, in Definition's definition,
    // in Example's example sentence and in Translation's example translation
    private const string Query = "tamba";
    private const string Headword = "tambala";
    private const string Gloss = "aaa-gloss";
    private const string Definition = "bbb-definition";
    private const string Example = "ccc-example";
    private const string Translation = "ddd-translation";
    private const string Unrelated = "unrelated";

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        await Api.CreateEntry(new Entry { LexemeForm = { ["en"] = Unrelated }, Senses = [new() { Gloss = { ["en"] = "nothing" } }] });
        await Api.CreateEntry(new Entry
        {
            LexemeForm = { ["en"] = Translation },
            Senses =
            [
                new()
                {
                    ExampleSentences =
                    [
                        new()
                        {
                            Sentence = { ["en"] = new RichString("first sentence") },
                            Translations = [new() { Text = { ["en"] = new RichString("they danced the Tamba all night") } }]
                        }
                    ]
                }
            ]
        });
        await Api.CreateEntry(new Entry
        {
            LexemeForm = { ["en"] = Example },
            Senses =
            [
                new() { Gloss = { ["en"] = "first sense" } },
                new()
                {
                    ExampleSentences =
                    [
                        new() { Sentence = { ["en"] = new RichString("no match here") } },
                        new() { Sentence = { ["en"] = new RichString("ndi tambá kuno") } }
                    ]
                }
            ]
        });
        await Api.CreateEntry(new Entry
        {
            LexemeForm = { ["en"] = Definition },
            Senses = [new() { Definition = { ["en"] = new RichString("a dance called tamba") } }]
        });
        await Api.CreateEntry(new Entry { LexemeForm = { ["en"] = Gloss }, Senses = [new() { Gloss = { ["en"] = "tamba dance" } }] });
        await Api.CreateEntry(new Entry { LexemeForm = { ["en"] = Headword } });
    }

    private async Task<string[]> Search(string query, ExtraSearchFields fields, SortField sort = SortField.SearchRelevance, bool matchDiacritics = false)
    {
        var options = new QueryOptions(new SortOptions(sort, "en"), MatchDiacritics: matchDiacritics) { SearchFields = fields };
        var results = await Api.SearchEntries(query, options).Select(e => e.LexemeForm["en"]).ToArrayAsync();
        (await Api.CountEntries(query, options)).Should().Be(results.Length);
        return results;
    }

    [Fact]
    public async Task ByDefault_OnlyCoreFieldsAreSearched()
    {
        (await Search(Query, ExtraSearchFields.None)).Should().Equal(Headword, Gloss);
    }

    [Fact]
    public async Task Definition_IsSearchedWhenAsked()
    {
        (await Search(Query, ExtraSearchFields.Definition)).Should().Equal(Headword, Gloss, Definition);
    }

    [Fact]
    public async Task Examples_AreSearchedWhenAsked_SentencesAndTranslations()
    {
        // entries that only match an example come last, shortest headword first
        (await Search(Query, ExtraSearchFields.Examples)).Should().Equal(Headword, Gloss, Example, Translation);
    }

    [Fact]
    public async Task AllExtraFields_RankBelowEveryCoreMatch()
    {
        (await Search(Query, ExtraSearchFields.All)).Should().Equal(Headword, Gloss, Definition, Example, Translation);
    }

    [Fact]
    public async Task HeadwordSort_IsUnaffectedByTiers()
    {
        (await Search(Query, ExtraSearchFields.All, SortField.Headword)).Should().Equal(Gloss, Definition, Example, Translation, Headword);
    }

    [Fact]
    public async Task ExcludeCoreMatches_ReturnsOnlyWhatTheExtraFieldsAdd()
    {
        (await Search(Query, ExtraSearchFields.AllOnly)).Should().Equal(Definition, Example, Translation);
        (await Search(Query, ExtraSearchFields.Definition | ExtraSearchFields.ExcludeCoreMatches)).Should().Equal(Definition);
        // each section keeps the chosen sort
        (await Search(Query, ExtraSearchFields.AllOnly, SortField.Headword)).Should().Equal(Definition, Example, Translation);
        // core results + extra-only results = the union
        var union = await Search(Query, ExtraSearchFields.All);
        var core = await Search(Query, ExtraSearchFields.None);
        union.Should().Equal([.. core, .. await Search(Query, ExtraSearchFields.AllOnly)]);
    }

    [Fact]
    public async Task CountLimit_CapsTheCount()
    {
        var options = new FilterQueryOptions { SearchFields = ExtraSearchFields.AllOnly };
        (await Api.CountEntries(Query, options)).Should().Be(3);
        (await Api.CountEntries(Query, options with { CountLimit = 2 })).Should().Be(2);
        (await Api.CountEntries(Query, options with { CountLimit = 10 })).Should().Be(3);
        (await Api.CountEntries("zzqxj", options with { CountLimit = 1 })).Should().Be(0);
        var negative = () => options with { CountLimit = -1 };
        negative.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ExcludeCoreMatches_ShortQueriesReturnNothing()
    {
        (await Search("ta", ExtraSearchFields.AllOnly)).Should().BeEmpty();
        (await Search("t", ExtraSearchFields.AllOnly)).Should().BeEmpty();
    }

    [Fact]
    public async Task MatchDiacritics_AppliesToExtraFields()
    {
        (await Search("tambá", ExtraSearchFields.All, matchDiacritics: true)).Should().Equal(Example);
        (await Search("tamba", ExtraSearchFields.All, matchDiacritics: true)).Should().Equal(Headword, Gloss, Definition, Translation);
    }

    [Fact]
    public async Task ShortQueries_NeverSearchExtraFields()
    {
        // "ta" is in the definition, example and translation that "tamba" finds
        (await Search("ta", ExtraSearchFields.All)).Should().Equal(Headword, Gloss);
        (await Search("t", ExtraSearchFields.All)).Should().Equal(await Search("t", ExtraSearchFields.None));
    }

    [Fact]
    public async Task AMatchCannotSpanTwoValues()
    {
        // "first sentence" and "they danced..." are an example and its translation; "here" and "ndi" end and start two examples
        (await Search("sentence they", ExtraSearchFields.All)).Should().BeEmpty();
        (await Search("here ndi", ExtraSearchFields.All)).Should().BeEmpty();
        (await Search("herendi", ExtraSearchFields.All)).Should().BeEmpty();
    }

    [Fact]
    public async Task EditingAnExample_UpdatesWhatSearchFinds()
    {
        var entry = await Api.SearchEntries(Example).SingleAsync();
        var sense = entry.Senses[1];
        var before = sense.ExampleSentences[1];
        var after = before.Copy();
        after.Sentence["en"] = new RichString("ndi zungu kuno");
        await Api.UpdateExampleSentence(entry.Id, sense.Id, before, after);
        (await Search(Query, ExtraSearchFields.Examples)).Should().Equal(Headword, Gloss, Translation);
        (await Search("zungu", ExtraSearchFields.Examples)).Should().Equal(Example);

        await Api.DeleteExampleSentence(entry.Id, sense.Id, before.Id);
        (await Search("zungu", ExtraSearchFields.Examples)).Should().BeEmpty();

        await Api.CreateExampleSentence(entry.Id, sense.Id, new ExampleSentence { Sentence = { ["en"] = new RichString("a new zungu") } });
        (await Search("zungu", ExtraSearchFields.Examples)).Should().Equal(Example);
    }

    [Fact]
    public async Task MovingAnExampleToAnotherEntry_MovesWhatSearchFinds()
    {
        var from = await Api.SearchEntries(Example).SingleAsync();
        var to = await Api.SearchEntries(Gloss).SingleAsync();
        (await Search("kuno", ExtraSearchFields.Examples)).Should().Equal(Example);

        await Api.MoveExampleSentence(to.Id, to.Senses[0].Id, from.Senses[1].ExampleSentences[1].Id, new BetweenPosition(null, null), MoveKind.Reparent);

        (await Search("kuno", ExtraSearchFields.Examples)).Should().Equal(Gloss);
    }

    [Fact]
    public async Task MovingASenseToAnotherEntry_MovesWhatSearchFinds()
    {
        var from = await Api.SearchEntries(Definition).SingleAsync();
        var to = await Api.SearchEntries(Headword).SingleAsync();
        (await Search("dance called", ExtraSearchFields.Definition)).Should().Equal(Definition);

        await Api.MoveSense(to.Id, from.Senses[0].Id, new BetweenPosition(null, null), MoveKind.Reparent);

        (await Search("dance called", ExtraSearchFields.Definition)).Should().Equal(Headword);
    }

    [Fact]
    public async Task CoreOrder_IsTheSameWithExtraFields()
    {
        // a second gloss match whose examples repeat the query must not overtake the first because of them
        await Api.CreateEntry(new Entry
        {
            LexemeForm = { ["en"] = "aab-gloss" },
            Senses =
            [
                new()
                {
                    Gloss = { ["en"] = "a tamba song" },
                    ExampleSentences = [new() { Sentence = { ["en"] = new RichString("tamba tamba tamba tamba") } }]
                }
            ]
        });
        var core = await Search(Query, ExtraSearchFields.None);
        core.Should().HaveCount(3);
        (await Search(Query, ExtraSearchFields.All)).Should().StartWith(core);
    }
}
