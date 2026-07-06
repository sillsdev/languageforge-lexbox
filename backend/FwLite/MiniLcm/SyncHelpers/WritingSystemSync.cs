using MiniLcm.Models;
using SystemTextJsonPatch;

namespace MiniLcm.SyncHelpers;

public static class WritingSystemSync
{
    public static async Task<int> Sync(WritingSystems beforeWritingSystems,
        WritingSystems afterWritingSystems,
        IMiniLcmApi api)
    {
        return await Sync(beforeWritingSystems.Vernacular, afterWritingSystems.Vernacular, api) +
               await Sync(beforeWritingSystems.Analysis, afterWritingSystems.Analysis, api);
    }
    public static async Task<int> Sync(WritingSystem[] beforeWritingSystems,
        WritingSystem[] afterWritingSystems,
        IMiniLcmApi api)
    {
        var writingSystemsDiffApi = new WritingSystemsDiffApi(api);
        return await writingSystemsDiffApi.Diff(beforeWritingSystems, afterWritingSystems);
    }

    public static async Task<int> Sync(WritingSystem beforeWs, WritingSystem afterWs, IMiniLcmApi api)
    {
        var updateObjectInput = WritingSystemDiffToUpdate(beforeWs, afterWs);
        if (updateObjectInput is not null) await api.UpdateWritingSystem(afterWs.WsId, afterWs.Type, updateObjectInput);
        return updateObjectInput is null ? 0 : 1;
    }

    public static UpdateObjectInput<WritingSystem>? WritingSystemDiffToUpdate(WritingSystem beforeWritingSystem, WritingSystem afterWritingSystem)
    {
        JsonPatchDocument<WritingSystem> patchDocument = new();
        if (beforeWritingSystem.WsId != afterWritingSystem.WsId)
        {
            // TODO: Throw? Or silently ignore?
            throw new InvalidOperationException($"Tried to change immutable WsId from {beforeWritingSystem.WsId} to {afterWritingSystem.WsId}");
        }
        patchDocument.Operations.AddRange(SimpleStringDiff.GetStringDiff<WritingSystem>(nameof(WritingSystem.Name),
            beforeWritingSystem.Name,
            afterWritingSystem.Name));
        patchDocument.Operations.AddRange(SimpleStringDiff.GetStringDiff<WritingSystem>(nameof(WritingSystem.Abbreviation),
            beforeWritingSystem.Abbreviation,
            afterWritingSystem.Abbreviation));
        patchDocument.Operations.AddRange(SimpleStringDiff.GetStringDiff<WritingSystem>(nameof(WritingSystem.Font),
            beforeWritingSystem.Font,
            afterWritingSystem.Font));
        patchDocument.Operations.AddRange(SimpleStringDiff.GetStringDiff<WritingSystem>(nameof(WritingSystem.IcuCollationRules),
            beforeWritingSystem.IcuCollationRules,
            afterWritingSystem.IcuCollationRules));
        patchDocument.Operations.AddRange(SimpleStringDiff.GetStringDiff<WritingSystem>(nameof(WritingSystem.SystemCollationLocale),
            beforeWritingSystem.SystemCollationLocale,
            afterWritingSystem.SystemCollationLocale));
        if (beforeWritingSystem.IsDisabled != afterWritingSystem.IsDisabled)
            patchDocument.Replace(ws => ws.IsDisabled, afterWritingSystem.IsDisabled);
        // TODO: Exemplars, Order, and do we need DeletedAt?
        if (patchDocument.Operations.Count == 0) return null;
        return new UpdateObjectInput<WritingSystem>(patchDocument);
    }

    private class WritingSystemsDiffApi(IMiniLcmApi api) : IOrderableCollectionDiffApi<WritingSystem, WritingSystemId>
    {
        private readonly List<(WritingSystem Before, WritingSystem After)> _pendingDisables = [];

        public async Task<int> Diff(WritingSystem[] beforeWritingSystems, WritingSystem[] afterWritingSystems)
        {
            var changes = await DiffCollection.DiffOrderable(
                [.. beforeWritingSystems.OrderBy(ws => ws.Order)],
                [.. afterWritingSystems.OrderBy(ws => ws.Order)],
                this
            );
            // Disables are applied last (after adds and enables), so that e.g. swapping which writing
            // system is enabled never passes through an intermediate state with no enabled writing
            // system of a type, which would be rejected by validation.
            foreach (var (before, after) in _pendingDisables)
            {
                changes += await Sync(before, after, api);
            }
            _pendingDisables.Clear();
            return changes;
        }

        public WritingSystemId GetId(WritingSystem value)
        {
            return value.WsId;
        }

        public async Task<int> Add(WritingSystem value, BetweenPosition<WritingSystem> between)
        {
            var existing = await api.GetWritingSystem(value.WsId, value.Type);
            if (existing is not null)
            {
                // The diff's before-side didn't know about this writing system (e.g. a legacy snapshot
                // from before disabled writing systems were synced), but it already exists here.
                // Creating would throw DuplicateObjectException, so converge by updating instead.
                return await Replace(existing, value);
            }
            var betweenWsId = new BetweenPosition<WritingSystemId?>(
                between.Previous is null ? new WritingSystemId?() : between.Previous.WsId,
                between.Next is null ? new WritingSystemId?() : between.Next.WsId
                );
            await api.CreateWritingSystem(value, betweenWsId);
            return 1;
        }

        public Task<int> Remove(WritingSystem value)
        {
            // await api.DeleteWritingSystem(beforeWs.Id); // Deleting writing systems is dangerous as it causes cascading data deletion. Needs careful thought.
            // TODO: should we throw an exception?
            return Task.FromResult(0);
        }

        public async Task<int> Move(WritingSystem value, BetweenPosition<WritingSystem> between)
        {
            var betweenWsId = new BetweenPosition<WritingSystemId?>(
                between.Previous is null ? new WritingSystemId?() : between.Previous.WsId,
                between.Next is null ? new WritingSystemId?() : between.Next.WsId
                );
            await api.MoveWritingSystem(value.WsId, value.Type, betweenWsId);
            return 1;
        }

        public Task<int> Replace(WritingSystem before, WritingSystem after)
        {
            if (after.IsDisabled && !before.IsDisabled)
            {
                _pendingDisables.Add((before, after));
                return Task.FromResult(0);
            }
            return Sync(before, after, api);
        }
    }
}
