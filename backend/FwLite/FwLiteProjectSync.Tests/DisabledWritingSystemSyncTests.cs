using FwLiteProjectSync.Tests.Fixtures;
using SIL.Harmony.Changes;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;
using LcmCrdt.Harmony;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using MiniLcm.Models;

namespace FwLiteProjectSync.Tests;

public class DisabledWritingSystemSyncTests : IClassFixture<SyncFixture>, IAsyncLifetime
{
    private readonly SyncFixture _fixture;
    private readonly CrdtFwdataProjectSyncService _syncService;
    private readonly ProjectSnapshotService _snapshotService;

    public DisabledWritingSystemSyncTests(SyncFixture fixture)
    {
        _fixture = fixture;
        _syncService = _fixture.SyncService;
        _snapshotService = _fixture.Services.GetRequiredService<ProjectSnapshotService>();
    }

    public async Task InitializeAsync()
    {
        if (!ProjectSnapshotService.HasSyncedSuccessfully(_fixture.FwDataApi.Project))
        {
            await _syncService.Import(_fixture.CrdtApi, _fixture.FwDataApi);
        }
        // the fixture is shared between tests, so each test starts from a snapshot matching the current state
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }

    private async Task<ProjectSnapshot> GetSnapshot()
    {
        return await _snapshotService.GetProjectSnapshot(_fixture.FwDataApi.Project)
            ?? throw new InvalidOperationException("Expected snapshot to exist");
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

    private async Task MoveEnglishFirst()
    {
        // other tests in this class expect "en" to be the default
        foreach (IMiniLcmApi api in new IMiniLcmApi[] { _fixture.CrdtApi, _fixture.FwDataApi })
        {
            var first = (await api.GetWritingSystems()).Vernacular[0].WsId;
            if (first.Code != "en") await api.MoveWritingSystem("en", WritingSystemType.Vernacular, new(null, first));
        }
    }

    [Fact]
    public async Task SwappingWhichWritingSystemIsEnabled_Syncs()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("sw", isDisabled: true) with { Type = WritingSystemType.Analysis });
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        // the disable of "en" is diffed before the enable of "sw", and "en" is the only enabled one until then
        var en = await _fixture.FwDataApi.GetWritingSystem("en", WritingSystemType.Analysis);
        var sw = await _fixture.FwDataApi.GetWritingSystem("sw", WritingSystemType.Analysis);
        var swEnabled = sw!.Copy();
        swEnabled.IsDisabled = false;
        await ((IMiniLcmApi)_fixture.FwDataApi).UpdateWritingSystem(sw, swEnabled);
        var enDisabled = en!.Copy();
        enDisabled.IsDisabled = true;
        await ((IMiniLcmApi)_fixture.FwDataApi).UpdateWritingSystem(en, enDisabled);

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.CrdtApi.GetWritingSystem("en", WritingSystemType.Analysis))!.IsDisabled.Should().BeTrue();
        (await _fixture.CrdtApi.GetWritingSystem("sw", WritingSystemType.Analysis))!.IsDisabled.Should().BeFalse();
    }

    [Fact]
    public async Task DisabledFwDataWritingSystem_SyncsToCrdtAsDisabled()
    {
        // the snapshot lacks a writing system that is disabled in FwData
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("de", isDisabled: true));

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        var crdtWs = await _fixture.CrdtApi.GetWritingSystem("de", WritingSystemType.Vernacular);
        crdtWs.Should().NotBeNull();
        crdtWs.IsDisabled.Should().BeTrue();
        var vernacular = (await _fixture.CrdtApi.GetWritingSystems()).Vernacular;
        vernacular.Last().WsId.Should().Be((WritingSystemId)"de", "disabled writing systems are sorted last");
        vernacular.First().IsDisabled.Should().BeFalse();
    }

    [Fact]
    public async Task DisablingInFwData_SyncsToCrdt()
    {
        var pt = await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("pt"));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        (await _fixture.CrdtApi.GetWritingSystem("pt", WritingSystemType.Vernacular))!.IsDisabled.Should().BeFalse();
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        var disabled = pt.Copy();
        disabled.IsDisabled = true;
        await ((IMiniLcmApi)_fixture.FwDataApi).UpdateWritingSystem(pt, disabled);
        (await _fixture.FwDataApi.GetWritingSystem("pt", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.CrdtApi.GetWritingSystem("pt", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();
    }

    [Fact]
    public async Task DisablingInCrdt_SyncsToFwData()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("it"));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        var crdtWs = await _fixture.CrdtApi.GetWritingSystem("it", WritingSystemType.Vernacular);
        crdtWs.Should().NotBeNull();
        var disabled = crdtWs.Copy();
        disabled.IsDisabled = true;
        await _fixture.CrdtApi.UpdateWritingSystem(crdtWs, disabled);

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.FwDataApi.GetWritingSystem("it", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();

        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        var reenabled = disabled.Copy();
        reenabled.IsDisabled = false;
        await _fixture.CrdtApi.UpdateWritingSystem(disabled, reenabled);

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.FwDataApi.GetWritingSystem("it", WritingSystemType.Vernacular))!.IsDisabled.Should().BeFalse();
    }

    [Fact]
    public async Task WritingSystemExistingOnBothSidesButMissingFromSnapshot_SyncsWithoutCrash()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("nl", isDisabled: true));
        await _fixture.CrdtApi.CreateWritingSystem(NewVernacularWs("nl"));

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        // fwdata wins because the fwdata->crdt direction runs first
        (await _fixture.CrdtApi.GetWritingSystem("nl", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();
        (await _fixture.FwDataApi.GetWritingSystem("nl", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();
    }

    [Fact]
    public async Task WritingSystemMissingFromSnapshot_TakesItsPositionFromFwData()
    {
        // a failed sync left "zu" in the CRDT without updating the snapshot, then it was made the default in FwData
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("zu"));
        await _fixture.CrdtApi.CreateWritingSystem(NewVernacularWs("zu"));
        await _fixture.FwDataApi.MoveWritingSystem("zu", WritingSystemType.Vernacular, new(null, "en"));

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        var fwDataDefault = (await _fixture.FwDataApi.GetWritingSystems()).Vernacular.First().WsId;
        var crdtDefault = (await _fixture.CrdtApi.GetWritingSystems()).Vernacular.First().WsId;
        // other tests in this class expect "en" to be the default, also when this one fails
        await _fixture.FwDataApi.MoveWritingSystem("en", WritingSystemType.Vernacular, new(null, "zu"));
        await _fixture.CrdtApi.MoveWritingSystem("en", WritingSystemType.Vernacular, new(null, "zu"));
        fwDataDefault.Should().Be((WritingSystemId)"zu");
        crdtDefault.Should().Be((WritingSystemId)"zu");
    }

    [Fact]
    public async Task DisablingInFwData_KeepsEntryDataOnBothSides()
    {
        var es = await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("es"));
        var entryId = Guid.NewGuid();
        await _fixture.FwDataApi.CreateEntry(new Entry { Id = entryId, LexemeForm = { ["en"] = "apple", ["es"] = "manzana" } });
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        var disabled = es.Copy();
        disabled.IsDisabled = true;
        await ((IMiniLcmApi)_fixture.FwDataApi).UpdateWritingSystem(es, disabled);
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.CrdtApi.GetWritingSystem("es", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();
        (await _fixture.CrdtApi.GetEntry(entryId))!.LexemeForm["es"].Should().Be("manzana");
        (await _fixture.FwDataApi.GetEntry(entryId))!.LexemeForm["es"].Should().Be("manzana");
    }

    [Fact]
    public async Task ReenablingInFwData_SyncsToCrdt()
    {
        var ja = await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("ja", isDisabled: true));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        (await _fixture.CrdtApi.GetWritingSystem("ja", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        var enabled = ja.Copy();
        enabled.IsDisabled = false;
        await ((IMiniLcmApi)_fixture.FwDataApi).UpdateWritingSystem(ja, enabled);
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.CrdtApi.GetWritingSystem("ja", WritingSystemType.Vernacular))!.IsDisabled.Should().BeFalse();
        (await _fixture.FwDataApi.GetWritingSystem("ja", WritingSystemType.Vernacular))!.IsDisabled.Should().BeFalse();
    }

    [Fact]
    public async Task WritingSystemDeletedFromCrdt_IsAddedBackAsDisabledWithANewId()
    {
        // a writing system that is disabled in FLEx and whose CRDT counterpart was deleted with a DeleteChange
        var deleted = await _fixture.CrdtApi.CreateWritingSystem(NewVernacularWs("ko"));
        await _fixture.Services.GetRequiredService<HarmonyChangeWriter>().AddChange(new DeleteChange<WritingSystem>(deleted.Id));
        (await _fixture.CrdtApi.GetWritingSystem("ko", WritingSystemType.Vernacular)).Should().BeNull();
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("ko", isDisabled: true));

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        var crdtWs = await _fixture.CrdtApi.GetWritingSystem("ko", WritingSystemType.Vernacular);
        crdtWs.Should().NotBeNull();
        crdtWs.IsDisabled.Should().BeTrue();
        crdtWs.Id.Should().NotBe(deleted.Id);
        (await _fixture.FwDataApi.GetWritingSystem("ko", WritingSystemType.Vernacular))!.IsDisabled.Should().BeTrue();
    }

    [Fact]
    public async Task WritingSystemDeletedInFwData_IsDeletedFromCrdtAndNotRecreated()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("hi"));
        var entryId = Guid.NewGuid();
        await _fixture.FwDataApi.CreateEntry(new Entry { Id = entryId, LexemeForm = { ["en"] = "water", ["hi"] = "pani" } });
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        (await _fixture.CrdtApi.GetWritingSystem("hi", WritingSystemType.Vernacular)).Should().NotBeNull();

        // what FLEx does when a writing system is deleted: it also deletes the data in it
        var cache = _fixture.FwDataApi.Cache;
        var lcmWs = cache.ServiceLocator.WritingSystems.VernacularWritingSystems.Single(ws => ws.Id == "hi");
        NonUndoableUnitOfWorkHelper.Do(cache.ActionHandlerAccessor, () => WritingSystemServices.DeleteWritingSystem(cache, lcmWs));

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.CrdtApi.GetWritingSystem("hi", WritingSystemType.Vernacular)).Should().BeNull();
        (await _fixture.FwDataApi.GetWritingSystem("hi", WritingSystemType.Vernacular)).Should().BeNull();
        (await _fixture.CrdtApi.GetEntry(entryId))!.LexemeForm.Values.Should().ContainKey("en").And.NotContainKey("hi");

        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        var result = await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        result.CrdtChanges.Should().Be(0);
        result.FwdataChanges.Should().Be(0);
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("sr-Latn")]
    public async Task WritingSystemDeletedInFwData_WithUnsyncedCrdtText_KeepsThatTextHiddenInFwData(string code)
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs(code));
        var existingId = Guid.NewGuid();
        await _fixture.FwDataApi.CreateEntry(new Entry { Id = existingId, LexemeForm = { ["en"] = "milk" } });
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        var cache = _fixture.FwDataApi.Cache;
        var lcmWs = cache.ServiceLocator.WritingSystems.VernacularWritingSystems.Single(ws => ws.Id == code);
        NonUndoableUnitOfWorkHelper.Do(cache.ActionHandlerAccessor, () => WritingSystemServices.DeleteWritingSystem(cache, lcmWs));
        // FLEx only drops the definition when it saves
        cache.ServiceLocator.WritingSystemManager.Save();
        _fixture.FwDataApi.Cache.ServiceLocator.WritingSystemManager.TryGet(code, out _).Should().BeFalse();

        var entryId = Guid.NewGuid();
        var sentence = new RichString([new RichSpan { Text = "fresh ", Ws = "en" }, new RichSpan { Text = "khleb", Ws = code }]);
        var reference = new RichString("ref", code);
        await _fixture.CrdtApi.CreateEntry(new Entry
        {
            Id = entryId,
            LexemeForm = { ["en"] = "bread", [code] = "khleb" },
            Senses = [new Sense { ExampleSentences = [new ExampleSentence { Sentence = { ["en"] = sentence }, Reference = reference }] }]
        });
        var existing = (await _fixture.CrdtApi.GetEntry(existingId))!;
        var edited = existing.Copy();
        edited.LexemeForm[code] = "moloko";
        await _fixture.CrdtApi.UpdateEntry(existing, edited);

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        (await _fixture.FwDataApi.GetEntry(existingId))!.LexemeForm[code].Should().Be("moloko");

        (await _fixture.FwDataApi.GetWritingSystem(code, WritingSystemType.Vernacular)).Should().BeNull();
        var fwdataEntry = await _fixture.FwDataApi.GetEntry(entryId);
        fwdataEntry.Should().NotBeNull();
        fwdataEntry.LexemeForm[code].Should().Be("khleb");
        var fwdataExample = fwdataEntry.Senses.Single().ExampleSentences.Single();
        fwdataExample.Sentence["en"].Should().Be(sentence);
        fwdataExample.Reference.Should().Be(reference);

        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        var result = await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        result.CrdtChanges.Should().Be(0);
        result.FwdataChanges.Should().Be(0);
        (await _fixture.CrdtApi.GetEntry(entryId))!.LexemeForm[code].Should().Be("khleb");
    }

    [Fact]
    public async Task TextInAWritingSystemNotInAnyList_IsKeptOnBothSides()
    {
        // what FLEx lists under View Hidden Writing Systems
        _fixture.FwDataApi.Cache.ServiceLocator.WritingSystemManager.GetOrSet("uk", out _);
        var entryId = Guid.NewGuid();
        await _fixture.FwDataApi.CreateEntry(new Entry { Id = entryId, LexemeForm = { ["en"] = "cat", ["uk"] = "kit" } });

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.FwDataApi.GetEntry(entryId))!.LexemeForm["uk"].Should().Be("kit");
        (await _fixture.CrdtApi.GetEntry(entryId))!.LexemeForm["uk"].Should().Be("kit");
    }

    [Fact]
    public async Task EnablingInCrdt_KeepsItsPositionInFwData()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("co"));
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("fy", isDisabled: true));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        try
        {
            var fy = (await _fixture.CrdtApi.GetWritingSystem("fy", WritingSystemType.Vernacular))!;
            var enabled = fy.Copy();
            enabled.IsDisabled = false;
            await _fixture.CrdtApi.UpdateWritingSystem(fy, enabled);
            var first = (await _fixture.CrdtApi.GetWritingSystems()).Vernacular[0].WsId;
            await _fixture.CrdtApi.MoveWritingSystem("fy", WritingSystemType.Vernacular, new(null, first));
            // moved in right behind fy, so the enable must not put fy back relative to stale neighbours
            await _fixture.CrdtApi.MoveWritingSystem("co", WritingSystemType.Vernacular, new("fy", first));

            await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
            await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
            var result = await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

            result.CrdtChanges.Should().Be(0);
            var crdtOrder = (await _fixture.CrdtApi.GetWritingSystems()).Vernacular.Select(ws => ws.WsId.Code);
            var fwDataOrder = (await _fixture.FwDataApi.GetWritingSystems()).Vernacular.Select(ws => ws.WsId.Code);
            crdtOrder.Take(2).Should().Equal("fy", "co");
            fwDataOrder.Should().Equal(crdtOrder);
        }
        finally
        {
            await MoveEnglishFirst();
        }
    }

    [Fact]
    public async Task EnablingTwoInCrdtAndMovingThemFirst_KeepsThatOrderInFwData()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("gd", isDisabled: true));
        await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("gv", isDisabled: true));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        try
        {
            foreach (var code in new[] { "gv", "gd" })
            {
                var ws = (await _fixture.CrdtApi.GetWritingSystem(code, WritingSystemType.Vernacular))!;
                var enabled = ws.Copy();
                enabled.IsDisabled = false;
                await _fixture.CrdtApi.UpdateWritingSystem(ws, enabled);
                var first = (await _fixture.CrdtApi.GetWritingSystems()).Vernacular[0].WsId;
                await _fixture.CrdtApi.MoveWritingSystem(code, WritingSystemType.Vernacular, new(null, first));
            }

            await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

            var crdtOrder = (await _fixture.CrdtApi.GetWritingSystems()).Vernacular.Select(ws => ws.WsId.Code);
            crdtOrder.Take(2).Should().Equal("gd", "gv");
            (await _fixture.FwDataApi.GetWritingSystems()).Vernacular.Select(ws => ws.WsId.Code).Should().Equal(crdtOrder);
        }
        finally
        {
            await MoveEnglishFirst();
        }
    }

    [Fact]
    public async Task FwDataWithNoCurrentAnalysisWritingSystem_SyncsAndEnablesOneAgain()
    {
        var cache = _fixture.FwDataApi.Cache;
        var enabled = (await _fixture.FwDataApi.GetWritingSystems()).Analysis.Where(ws => !ws.IsDisabled).Select(ws => ws.WsId).ToList();
        await _fixture.FwDataApi.UpdateWritingSystem(enabled[0], WritingSystemType.Analysis,
            new UpdateObjectInput<WritingSystem>().Set(ws => ws.Abbreviation, "Edited"));
        NonUndoableUnitOfWorkHelper.Do(cache.ActionHandlerAccessor,
            () => cache.ServiceLocator.WritingSystems.CurrentAnalysisWritingSystems.Clear());

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.FwDataApi.GetWritingSystems()).Analysis.Should().Contain(ws => !ws.IsDisabled);
        var crdtAnalysis = (await _fixture.CrdtApi.GetWritingSystems()).Analysis;
        crdtAnalysis.Should().Contain(ws => !ws.IsDisabled);
        crdtAnalysis.Single(ws => ws.WsId == enabled[0]).Abbreviation.Should().Be("Edited");
    }

    [Fact]
    public async Task FwDataWithNoCurrentVernacularWritingSystem_KeepsTheDefault()
    {
        await MoveEnglishFirst();
        if (await _fixture.FwDataApi.GetWritingSystem("nl", WritingSystemType.Vernacular) is null)
            await _fixture.FwDataApi.CreateWritingSystem(NewVernacularWs("nl"));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);
        var cache = _fixture.FwDataApi.Cache;
        NonUndoableUnitOfWorkHelper.Do(cache.ActionHandlerAccessor,
            () => cache.ServiceLocator.WritingSystems.CurrentVernacularWritingSystems.Clear());

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        foreach (IMiniLcmApi api in new IMiniLcmApi[] { _fixture.CrdtApi, _fixture.FwDataApi })
        {
            var enabled = (await api.GetWritingSystems()).Vernacular.Where(ws => !ws.IsDisabled).ToArray();
            enabled.Should().HaveCountGreaterThan(0);
            enabled[0].WsId.Code.Should().Be("en");
        }
    }
}
