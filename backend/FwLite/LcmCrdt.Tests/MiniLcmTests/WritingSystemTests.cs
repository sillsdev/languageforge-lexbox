using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Tests;

namespace LcmCrdt.Tests.MiniLcmTests;

public class WritingSystemTests : WritingSystemTestsBase
{
    private readonly MiniLcmApiFixture _fixture = new();

    protected override async Task<IMiniLcmApi> NewApi()
    {
        await _fixture.InitializeAsync();
        var api = _fixture.Api;
        return api;
    }

    public override async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _fixture.DisposeAsync();
    }

    private Task<WritingSystem> CreateSpanish()
    {
        return Api.CreateWritingSystem(new()
        {
            Id = Guid.NewGuid(),
            Type = WritingSystemType.Vernacular,
            WsId = "es",
            Name = "Spanish",
            Abbreviation = "Es",
            Font = "Arial"
        });
    }

    [Fact]
    public async Task DeleteWritingSystem_KeepsEntryData()
    {
        await CreateSpanish();
        var entry = await Api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { ["en"] = "apple", ["es"] = "manzana" } });

        await Api.DeleteWritingSystem("es", WritingSystemType.Vernacular);

        (await Api.GetWritingSystem("es", WritingSystemType.Vernacular)).Should().BeNull();
        (await Api.GetEntry(entry.Id))!.LexemeForm["es"].Should().Be("manzana");
    }

    [Fact]
    public async Task DeleteWritingSystem_RemovesItsTextFromTheSearchIndex()
    {
        await CreateSpanish();
        await Api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { ["en"] = "apple", ["es"] = "manzana" } });
        (await Api.SearchEntries("manzana").ToArrayAsync()).Should().ContainSingle();

        await Api.DeleteWritingSystem("es", WritingSystemType.Vernacular);

        (await Api.SearchEntries("manzana").ToArrayAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteWritingSystem_CannotDeleteTheLastEnabledWritingSystem()
    {
        var act = async () => await Api.DeleteWritingSystem("en", WritingSystemType.Vernacular);
        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
        (await Api.GetWritingSystem("en", WritingSystemType.Vernacular)).Should().NotBeNull();
    }

    [Fact]
    public async Task SyncDisablingTheLastEnabledWritingSystem_KeepsItEnabledAndAppliesTheRest()
    {
        var syncApi = TestMiniLcmWrappers.CreateValidationFactory().CreateForSync(_fixture.Api);

        await syncApi.UpdateWritingSystem("en", WritingSystemType.Vernacular, new UpdateObjectInput<WritingSystem>()
            .Set(ws => ws.IsDisabled, true)
            .Set(ws => ws.Abbreviation, "Eng"));

        var en = await Api.GetWritingSystem("en", WritingSystemType.Vernacular);
        en!.IsDisabled.Should().BeFalse();
        en.Abbreviation.Should().Be("Eng");
    }

    [Fact]
    public async Task SyncDeletingTheLastEnabledWritingSystem_IsSkipped()
    {
        var syncApi = TestMiniLcmWrappers.CreateValidationFactory().CreateForSync(_fixture.Api);

        await syncApi.DeleteWritingSystem("en", WritingSystemType.Vernacular);

        (await Api.GetWritingSystem("en", WritingSystemType.Vernacular)).Should().NotBeNull();
    }

    [Fact]
    public async Task GetEntries_SortedByAWritingSystemTheProjectLacks_FallsBackToTheDefault()
    {
        await Api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { ["en"] = "apple" } });

        // never created here, so like a deleted one on a new connection: no collation is registered for it
        var entries = await Api.GetEntries(new QueryOptions(new SortOptions(SortField.Headword, "de"))).ToArrayAsync();

        entries.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateWritingSystem_UsesTheIdPassedInId()
    {
        var id = Guid.NewGuid();
        await _fixture.Api.CreateWritingSystem(new()
        {
            Id = id,
            Type = WritingSystemType.Vernacular,
            WsId = "es",
            Name = "Spanish",
            Abbreviation = "Es",
            Font = "Arial"
        });
        var createdWs = await _fixture.Api.GetWritingSystem("es", WritingSystemType.Vernacular);
        createdWs.Should().NotBeNull();
        createdWs.Id.Should().Be(id);
    }

    [Fact]
    public async Task CreateWritingSystem_HonorsFont()
    {
        var ws = await _fixture.Api.CreateWritingSystem(new()
        {
            Id = Guid.NewGuid(),
            Type = WritingSystemType.Vernacular,
            WsId = "es",
            Name = "Spanish",
            Abbreviation = "Es",
            Font = "Arial"
        });
        ws.Font.Should().Be("Arial");
    }

    private async Task CreateWsWithRules()
    {
        await Api.CreateWritingSystem(new()
        {
            Id = Guid.NewGuid(),
            Type = WritingSystemType.Vernacular,
            WsId = "es",
            Name = "Spanish",
            Abbreviation = "Es",
            Font = "Arial",
            IcuCollationRules = "&z < a",
        });
    }

    [Fact]
    public async Task UpdateWritingSystem_PatchSettingLocaleWithoutClearingRules_Throws()
    {
        await CreateWsWithRules();

        var act = () => Api.UpdateWritingSystem("es", WritingSystemType.Vernacular,
            new UpdateObjectInput<WritingSystem>().Set(ws => ws.SystemCollationLocale, "sv"));

        await act.Should().ThrowAsync<FluentValidation.ValidationException>();
        var ws = await Api.GetWritingSystem("es", WritingSystemType.Vernacular);
        ws!.SystemCollationLocale.Should().BeNull();
    }

    [Fact]
    public async Task UpdateWritingSystem_PatchSwitchingRulesToLocale_Works()
    {
        await CreateWsWithRules();

        await Api.UpdateWritingSystem("es", WritingSystemType.Vernacular,
            new UpdateObjectInput<WritingSystem>()
                .Set(ws => ws.IcuCollationRules, null)
                .Set(ws => ws.SystemCollationLocale, "sv"));

        var ws = await Api.GetWritingSystem("es", WritingSystemType.Vernacular);
        ws!.IcuCollationRules.Should().BeNull();
        ws.SystemCollationLocale.Should().Be("sv");
    }
}
