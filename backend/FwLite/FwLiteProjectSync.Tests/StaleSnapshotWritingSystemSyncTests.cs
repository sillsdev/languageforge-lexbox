using FwLiteProjectSync.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using MiniLcm.Models;

namespace FwLiteProjectSync.Tests;

/// <summary>
/// A sync that fails after it changed the CRDT leaves the snapshot behind the CRDT.
/// The next sync diffs that stale snapshot against FwData and must still get through.
/// </summary>
public class StaleSnapshotWritingSystemSyncTests : IClassFixture<SyncFixture>, IAsyncLifetime
{
    private readonly SyncFixture _fixture;
    private readonly CrdtFwdataProjectSyncService _syncService;
    private readonly ProjectSnapshotService _snapshotService;

    public StaleSnapshotWritingSystemSyncTests(SyncFixture fixture)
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

    private static WritingSystem NewWs(string code, WritingSystemType type)
    {
        return new WritingSystem
        {
            Id = Guid.NewGuid(),
            Type = type,
            WsId = code,
            Name = code,
            Abbreviation = code,
            Font = "Arial",
        };
    }

    private async Task SetDisabled(IMiniLcmApi api, WritingSystemId id, WritingSystemType type, bool isDisabled)
    {
        var before = await api.GetWritingSystem(id, type) ?? throw new InvalidOperationException($"No writing system '{id}'");
        var after = before.Copy();
        after.IsDisabled = isDisabled;
        await api.UpdateWritingSystem(before, after);
    }

    [Fact]
    public async Task DisablingTheOnlyWritingSystemTheCrdtStillHasEnabled_EnablesTheOtherFirst()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewWs("pt", WritingSystemType.Analysis));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        // a failed sync disabled "pt" in the CRDT; since then FwData enabled it again and disabled "en"
        await SetDisabled(_fixture.CrdtApi, "pt", WritingSystemType.Analysis, true);
        await SetDisabled(_fixture.FwDataApi, "en", WritingSystemType.Analysis, true);

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        foreach (IMiniLcmApi api in new IMiniLcmApi[] { _fixture.CrdtApi, _fixture.FwDataApi })
        {
            (await api.GetWritingSystem("en", WritingSystemType.Analysis))!.IsDisabled.Should().BeTrue();
            (await api.GetWritingSystem("pt", WritingSystemType.Analysis))!.IsDisabled.Should().BeFalse();
        }
    }

    [Fact]
    public async Task WritingSystemTheCrdtNoLongerHas_IsCreatedAgain()
    {
        await _fixture.FwDataApi.CreateWritingSystem(NewWs("es", WritingSystemType.Vernacular));
        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());
        await _snapshotService.RegenerateProjectSnapshot(_fixture.CrdtApi, _fixture.FwDataApi.Project, keepBackup: false);

        // a failed sync deleted "es" from the CRDT; since then it is back in FwData with another abbreviation
        await _fixture.CrdtApi.DeleteWritingSystem("es", WritingSystemType.Vernacular);
        await _fixture.FwDataApi.UpdateWritingSystem("es", WritingSystemType.Vernacular,
            new UpdateObjectInput<WritingSystem>().Set(ws => ws.Abbreviation, "Spa"));

        await _syncService.Sync(_fixture.CrdtApi, _fixture.FwDataApi, await GetSnapshot());

        (await _fixture.CrdtApi.GetWritingSystem("es", WritingSystemType.Vernacular))!.Abbreviation.Should().Be("Spa");
    }
}
