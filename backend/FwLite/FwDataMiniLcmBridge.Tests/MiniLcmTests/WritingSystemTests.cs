using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.Tests.Fixtures;
using MiniLcm.Exceptions;
using MiniLcm.Models;

namespace FwDataMiniLcmBridge.Tests.MiniLcmTests;

[Collection(ProjectLoaderFixture.Name)]
public class WritingSystemTests(ProjectLoaderFixture fixture) : WritingSystemTestsBase
{
    protected override async Task<IMiniLcmApi> NewApi()
    {
        var api = fixture.NewProjectApi("ws-test", "en", "en");

        //exemplars come from entries so we need to create one
        await api.CreateEntry(new Entry()
        {
            Id = Guid.NewGuid(),
            LexemeForm = { { "en", "new-lexeme-form" } },
            Senses = new List<Sense>() { new Sense() { Gloss = { { "en", "new-sense-gloss" } } } }
        });
        return api;
    }

    [Fact]
    public async Task CreateWritingSystem_IgnoresFont()
    {
        var ws = await Api.CreateWritingSystem(new()
        {
            Id = Guid.NewGuid(),
            Type = WritingSystemType.Vernacular,
            WsId = "es",
            Name = "Spanish",
            Abbreviation = "Es",
            Font = "Arial"
        });
        // the input Font is intentionally dropped (see FwDataMiniLcmApi.CreateWritingSystem);
        // "Charis SIL" is liblcm's fallback for a fresh writing system with no <lang>.ldml template
        ws.Font.Should().Be("Charis SIL");
    }

    private static WritingSystem NewVernacularWs(string code, bool isDisabled = false)
    {
        return new WritingSystem
        {
            Id = Guid.NewGuid(),
            Type = WritingSystemType.Vernacular,
            WsId = code,
            Name = code,
            Abbreviation = code,
            Font = "Arial",
            IsDisabled = isDisabled,
        };
    }

    [Fact]
    public async Task CreateDisabledWritingSystem_IsInFullListButNotCurrentList()
    {
        await Api.CreateWritingSystem(NewVernacularWs("es", isDisabled: true));

        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.VernacularWritingSystems.Should().Contain(ws => ws.Id == "es");
        container.CurrentVernacularWritingSystems.Should().NotContain(ws => ws.Id == "es");
    }

    [Fact]
    public async Task DisablingWritingSystem_TogglesCurrentListMembership()
    {
        var es = await Api.CreateWritingSystem(NewVernacularWs("es"));
        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.CurrentVernacularWritingSystems.Should().Contain(ws => ws.Id == "es");

        var disabled = es.Copy();
        disabled.IsDisabled = true;
        await Api.UpdateWritingSystem(es, disabled);
        container.VernacularWritingSystems.Should().Contain(ws => ws.Id == "es");
        container.CurrentVernacularWritingSystems.Should().NotContain(ws => ws.Id == "es");

        var reenabled = disabled.Copy();
        reenabled.IsDisabled = false;
        await Api.UpdateWritingSystem(disabled, reenabled);
        container.CurrentVernacularWritingSystems.Should().Contain(ws => ws.Id == "es");
    }

    [Fact]
    public async Task MoveDisabledWritingSystem_DoesNotEnableIt()
    {
        await Api.CreateWritingSystem(NewVernacularWs("es", isDisabled: true));
        await Api.CreateWritingSystem(NewVernacularWs("fr"));

        await Api.MoveWritingSystem("es", WritingSystemType.Vernacular, new(null, "en"));

        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.CurrentVernacularWritingSystems.Should().NotContain(ws => ws.Id == "es");
        // enabled writing systems are still reported first, so the report order is unchanged
        var vernacular = (await Api.GetWritingSystems()).Vernacular;
        vernacular.Select(ws => ws.WsId.Code).Should().Equal("en", "fr", "es");
        (await Api.GetWritingSystem(default, WritingSystemType.Vernacular))!.WsId.Code.Should().Be("en");
    }

    [Fact]
    public async Task MoveWritingSystem_WithDisabledAnchor_DoesNotThrow()
    {
        await Api.CreateWritingSystem(NewVernacularWs("es", isDisabled: true));
        await Api.CreateWritingSystem(NewVernacularWs("fr"));

        await Api.MoveWritingSystem("fr", WritingSystemType.Vernacular, new("es", null));

        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.CurrentVernacularWritingSystems.Should().Contain(ws => ws.Id == "fr");
        container.CurrentVernacularWritingSystems.Should().NotContain(ws => ws.Id == "es");
        var vernacular = (await Api.GetWritingSystems()).Vernacular;
        vernacular.Select(ws => ws.WsId.Code).Should().Equal("en", "fr", "es");
    }

    [Fact]
    public async Task EnablingWritingSystem_KeepsItsPositionInTheFullList()
    {
        await Api.CreateWritingSystem(NewVernacularWs("es", isDisabled: true));
        await Api.CreateWritingSystem(NewVernacularWs("fr"));
        await Api.MoveWritingSystem("es", WritingSystemType.Vernacular, new(null, "en"));
        var es = (await Api.GetWritingSystem("es", WritingSystemType.Vernacular))!;

        var enabled = es.Copy();
        enabled.IsDisabled = false;
        await Api.UpdateWritingSystem(es, enabled);

        (await Api.GetWritingSystems()).Vernacular.Select(ws => ws.WsId.Code).Should().Equal("es", "en", "fr");
    }

    [Fact]
    public async Task CreateWritingSystem_ThatLiblcmStoresAsAnExistingOne_Throws()
    {
        await Api.CreateWritingSystem(NewVernacularWs("nb"));

        var act = () => Api.CreateWritingSystem(NewVernacularWs("nb-Latn", isDisabled: true));

        await act.Should().ThrowAsync<DuplicateObjectException>();
        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.CurrentVernacularWritingSystems.Count(ws => ws.Id == "nb").Should().Be(1);
    }

    [Fact]
    public async Task CreateWritingSystem_ThatLiblcmStoresUnderAnotherTag_Throws()
    {
        var act = () => Api.CreateWritingSystem(NewVernacularWs("nb-Latn"));

        await act.Should().ThrowAsync<InvalidOperationException>();
        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.VernacularWritingSystems.Should().NotContain(ws => ws.Id == "nb");
    }

    [Fact]
    public async Task WritingTextInATagThatLiblcmStoresAsAnExistingOne_Throws()
    {
        await Api.CreateWritingSystem(NewVernacularWs("nb"));
        var entry = await Api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { ["nb"] = "canonical" } });
        var after = entry.Copy();
        after.LexemeForm["nb-Latn"] = "non-canonical";

        var act = () => Api.UpdateEntry(entry, after);

        (await act.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("'nb-Latn'");
        (await Api.GetEntry(entry.Id))!.LexemeForm["nb"].Should().Be("canonical");
    }

    [Fact]
    public async Task WritingSystemWithoutALanguageName_IsNamedByItsTag()
    {
        // CreateWritingSystem doesn't set a language name, and liblcm has none for a private-use tag
        await BaseApi.CreateWritingSystem(NewVernacularWs("qaa-x-zzz", isDisabled: true));

        (await Api.GetWritingSystem("qaa-x-zzz", WritingSystemType.Vernacular))!.Name.Should().Be("qaa-x-zzz");
    }

    [Fact]
    public async Task UpdateWritingSystem_OfTheOtherType_Throws()
    {
        await Api.CreateWritingSystem(NewVernacularWs("lt"));

        var act = () => BaseApi.UpdateWritingSystem("lt", WritingSystemType.Analysis,
            new UpdateObjectInput<WritingSystem>().Set(ws => ws.IsDisabled, false));

        await act.Should().ThrowAsync<InvalidOperationException>();
        var container = ((FwDataMiniLcmApi)BaseApi).Cache.ServiceLocator.WritingSystems;
        container.AnalysisWritingSystems.Should().NotContain(ws => ws.Id == "lt");
    }
}
