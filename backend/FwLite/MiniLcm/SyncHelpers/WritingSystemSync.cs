using MiniLcm.Models;
using SystemTextJsonPatch;

namespace MiniLcm.SyncHelpers;

public static class WritingSystemSync
{
    /// <param name="deleteRemoved">
    /// Delete writing systems that are in before but not in after. Only safe when writing to the CRDT:
    /// deleting a writing system in FieldWorks deletes all the data in it.
    /// </param>
    public static async Task<int> Sync(WritingSystems beforeWritingSystems,
        WritingSystems afterWritingSystems,
        IMiniLcmApi api,
        bool deleteRemoved = false)
    {
        return await Sync(beforeWritingSystems.Vernacular, afterWritingSystems.Vernacular, api, deleteRemoved) +
               await Sync(beforeWritingSystems.Analysis, afterWritingSystems.Analysis, api, deleteRemoved);
    }
    public static async Task<int> Sync(WritingSystem[] beforeWritingSystems,
        WritingSystem[] afterWritingSystems,
        IMiniLcmApi api,
        bool deleteRemoved = false)
    {
        var writingSystemsDiffApi = new WritingSystemsDiffApi(api, deleteRemoved);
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

    private class WritingSystemsDiffApi(IMiniLcmApi api, bool deleteRemoved) : IOrderableCollectionDiffApi<WritingSystem, WritingSystemId>
    {
        private readonly List<(WritingSystem Before, WritingSystem After)> _pendingDisables = [];
        private readonly List<WritingSystem> _pendingDeletes = [];
        private readonly HashSet<WritingSystemId> _moved = [];
        private readonly HashSet<WritingSystemId> _enabled = [];

        public async Task<int> Diff(WritingSystem[] beforeWritingSystems, WritingSystem[] afterWritingSystems)
        {
            // before can be a snapshot from before a failed sync, so what the target no longer has counts as new
            var target = await api.GetWritingSystems();
            WritingSystem[] existing = [.. target.Vernacular, .. target.Analysis];
            beforeWritingSystems = [.. beforeWritingSystems.Where(ws => existing.Any(e => e.WsId == ws.WsId && e.Type == ws.Type))];

            WritingSystem[] sortedAfter = [.. afterWritingSystems.OrderBy(ws => ws.Order)];
            var changes = await DiffCollection.DiffOrderable(
                [.. beforeWritingSystems.OrderBy(ws => ws.Order)],
                sortedAfter,
                this
            );
            await MoveEnabledAgain(sortedAfter);
            // Disables and deletes go last, so the target never passes through a state with no enabled
            // writing system of a type, which validation rejects.
            changes += await EnableBeforeDisablingTheLast(afterWritingSystems);
            foreach (var (before, after) in _pendingDisables)
            {
                changes += await Sync(before, after, api);
            }
            _pendingDisables.Clear();
            foreach (var ws in _pendingDeletes)
            {
                await api.DeleteWritingSystem(ws.WsId, ws.Type);
                changes++;
            }
            _pendingDeletes.Clear();
            return changes;
        }

        /// <summary>
        /// The target can have fewer writing systems enabled than before says (a stale snapshot again). When every
        /// one it has enabled is about to be disabled or deleted, the ones after has enabled are enabled first.
        /// </summary>
        private async Task<int> EnableBeforeDisablingTheLast(WritingSystem[] afterWritingSystems)
        {
            WritingSystem[] leaving = [.. _pendingDisables.Select(pending => pending.After), .. _pendingDeletes];
            if (leaving.Length == 0) return 0;
            var writingSystems = await api.GetWritingSystems();
            var target = leaving[0].Type == WritingSystemType.Analysis ? writingSystems.Analysis : writingSystems.Vernacular;
            if (target.Any(ws => !ws.IsDisabled && leaving.All(l => l.WsId != ws.WsId))) return 0;

            if (!afterWritingSystems.Any(after => !after.IsDisabled))
            {
                // liblcm allows an empty current list. Keep the target's enabled ones; the other direction
                // then enables them in FieldWorks.
                for (var i = 0; i < _pendingDisables.Count; i++)
                {
                    var (before, after) = _pendingDisables[i];
                    var keptEnabled = after.Copy();
                    keptEnabled.IsDisabled = false;
                    _pendingDisables[i] = (before, keptEnabled);
                }
                _pendingDeletes.RemoveAll(deleted => target.Any(ws => ws.WsId == deleted.WsId && !ws.IsDisabled));
                return 0;
            }

            var changes = 0;
            foreach (var ws in target.Where(ws => ws.IsDisabled))
            {
                if (!afterWritingSystems.Any(after => after.WsId == ws.WsId && !after.IsDisabled)) continue;
                var enabled = ws.Copy();
                enabled.IsDisabled = false;
                changes += await Sync(ws, enabled, api);
            }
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
                // before didn't have it but the target does, so update and move it instead of failing on a duplicate
                var changes = await Replace(existing, value);
                // without an anchor a move would append, so it keeps its position
                if (between is not { Previous: null, Next: null }) changes += await Move(value, between);
                return changes;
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
            if (deleteRemoved) _pendingDeletes.Add(value);
            return Task.FromResult(0);
        }

        public async Task<int> Move(WritingSystem value, BetweenPosition<WritingSystem> between)
        {
            _moved.Add(value.WsId);
            await MoveWritingSystem(value, between);
            return 1;
        }

        /// <summary>
        /// Moves run before updates, and FieldWorks only moves a writing system within the lists it is in, so a
        /// moved one that was only enabled afterwards is moved again, next to its final neighbours.
        /// </summary>
        private async Task MoveEnabledAgain(WritingSystem[] sortedAfter)
        {
            bool ToMove(WritingSystem ws) => _moved.Contains(ws.WsId) && _enabled.Contains(ws.WsId);
            // right to left, so both anchors are already where they belong
            for (var i = sortedAfter.Length - 1; i >= 0; i--)
            {
                if (!ToMove(sortedAfter[i])) continue;
                var previous = sortedAfter.Take(i).LastOrDefault(ws => !ToMove(ws));
                var next = i + 1 < sortedAfter.Length ? sortedAfter[i + 1] : null;
                if (previous is null && next is null) continue;
                await MoveWritingSystem(sortedAfter[i], new(previous, next));
            }
            _moved.Clear();
            _enabled.Clear();
        }

        private async Task MoveWritingSystem(WritingSystem value, BetweenPosition<WritingSystem> between)
        {
            var betweenWsId = new BetweenPosition<WritingSystemId?>(
                between.Previous is null ? new WritingSystemId?() : between.Previous.WsId,
                between.Next is null ? new WritingSystemId?() : between.Next.WsId
                );
            await api.MoveWritingSystem(value.WsId, value.Type, betweenWsId);
        }

        public async Task<int> Replace(WritingSystem before, WritingSystem after)
        {
            if (after.IsDisabled && !before.IsDisabled)
            {
                _pendingDisables.Add((before, after));
                return 0;
            }
            if (before.IsDisabled && !after.IsDisabled) _enabled.Add(after.WsId);
            return await Sync(before, after, api);
        }
    }
}
