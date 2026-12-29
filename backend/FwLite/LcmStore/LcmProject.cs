using FwDataMiniLcmBridge.Api;
using LcmCrdt.FieldWorks;
using Microsoft.Extensions.DependencyInjection;
using SIL.LCModel;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>
/// An open LCM project that is kept in a CRDT database. Use <see cref="Cache"/> as with any other project, and save as usual.
/// Dispose it before the database is synced: liblcm can't take in changes from others while the project is open.
/// </summary>
public sealed class LcmProject : IAsyncDisposable
{
    private readonly AsyncServiceScope _scope;
    private readonly CrdtObjectStore _store;

    internal LcmProject(AsyncServiceScope scope, CrdtObjectStore store, LcmCache cache, FwDataMiniLcmApi miniLcm, int changesFromOthers)
    {
        _scope = scope;
        _store = store;
        Cache = cache;
        MiniLcm = miniLcm;
        ChangesFromOthers = changesFromOthers;
    }

    public LcmCache Cache { get; }

    /// <summary>The project as MiniLcm sees it, on top of <see cref="Cache"/>.</summary>
    public FwDataMiniLcmApi MiniLcm { get; }

    /// <summary>
    /// How many changes made in FW Lite were applied when the project was opened. Not those to fields that
    /// liblcm loads straight from what FW Lite saved, such as a gloss.
    /// </summary>
    public int ChangesFromOthers { get; }

    /// <summary>Saves the way FLEx does. It keeps the undo stack, which ActionHandlerAccessor.Commit() clears.</summary>
    public void Save() => Cache.ServiceLocator.GetInstance<IUndoStackManager>().Save();

    /// <summary>
    /// Updates what FW Lite uses to show an entry as FLEx does. It reads the whole project, so do it before a sync and not
    /// after each save.
    /// </summary>
    public async Task<int> UpdateFieldWorksData()
    {
        var data = await FieldWorksDataService.ReadFrom(MiniLcm);
        var changes = 0;
        await _store.WriteOther(async () => changes = await _scope.ServiceProvider.GetRequiredService<FieldWorksDataService>().Store(data));
        return changes;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!Cache.IsDisposed) Cache.Dispose();
        }
        finally
        {
            await _scope.DisposeAsync();
        }
    }
}
