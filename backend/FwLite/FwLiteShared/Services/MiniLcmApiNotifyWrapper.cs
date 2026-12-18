using FwLiteShared.Events;
using LexCore.Utils;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.SyncHelpers;
using MiniLcm.Wrappers;

namespace FwLiteShared.Services;

public class MiniLcmApiNotifyWrapperFactory(ProjectEventBus bus) : IMiniLcmWrapperFactory
{
    public IMiniLcmApi Create(IMiniLcmApi api, IProjectIdentifier project)
    {
        return new MiniLcmApiNotifyWrapper(api, bus, project);
    }
}

public partial class MiniLcmApiNotifyWrapper(
    IMiniLcmApi api,
    ProjectEventBus bus,
    IProjectIdentifier project) : IMiniLcmApi
{
    [BeaKona.AutoInterface(IncludeBaseInterfaces = true, MemberMatch = BeaKona.MemberMatchTypes.Any)]
    private readonly IMiniLcmApi _api = api;

    private PendingChangeNotifications? _pendingChanges;

    // Merges notifications into one event until disposed, including those from calls back into this wrapper (the
    // `api ?? this` passed down by the Update methods).
    private IAsyncDisposable BeginTrackingChanges()
    {
        if (_pendingChanges is not null) return Defer.NoopAsync;
        return _pendingChanges = new PendingChangeNotifications(this);
    }

    private record PendingChangeNotifications(MiniLcmApiNotifyWrapper Wrapper): IAsyncDisposable
    {
        public HashSet<Guid> ChangedEntryIds { get; init; } = [];
        public HashSet<Guid> DeletedEntryIds { get; init; } = [];

        public ValueTask DisposeAsync()
        {
            Wrapper._pendingChanges = null;
            Wrapper.PublishChanges([.. ChangedEntryIds.Except(DeletedEntryIds)], [.. DeletedEntryIds]);
            return ValueTask.CompletedTask;
        }
    }

    public void NotifyEntryChanged(Guid entryId) => NotifyEntriesChanged(entryId);

    public void NotifyEntriesChanged(params ReadOnlySpan<Guid> entryIds)
    {
        if (_pendingChanges is not null)
        {
            foreach (var entryId in entryIds) _pendingChanges.ChangedEntryIds.Add(entryId);
            return;
        }
        // the published event owns a heap array; the span only saves the allocation while buffering
        PublishChanges(entryIds.ToArray(), []);
    }

    public void NotifyEntryDeleted(Guid entryId)
    {
        if (_pendingChanges is not null)
        {
            _pendingChanges.DeletedEntryIds.Add(entryId);
            return;
        }
        PublishChanges([], [entryId]);
    }

    private void PublishChanges(Guid[] changedEntryIds, Guid[] deletedEntryIds)
    {
        if (changedEntryIds.Length == 0 && deletedEntryIds.Length == 0) return;
        bus.PublishEntriesChanged(project, changedEntryIds, deletedEntryIds);
    }

    // ********** Overrides go here **********

    async Task<Entry> IMiniLcmWriteApi.CreateEntry(Entry entry, CreateEntryOptions? options)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.CreateEntry(entry, options);
        // Links created with the entry change the entries at their other ends too.
        NotifyEntriesChanged([
            result.Id,
            .. result.Components.Select(c => c.ComponentEntryId),
            .. result.ComplexForms.Select(c => c.ComplexFormEntryId),
        ]);
        return result;
    }

    async Task<Entry> IMiniLcmWriteApi.UpdateEntry(Entry before, Entry after, IMiniLcmApi? api)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.UpdateEntry(before, after, api ?? this);
        NotifyEntryChanged(result.Id);
        return result;
    }

    async Task<Sense> IMiniLcmWriteApi.CreateSense(Guid entryId, Sense sense, BetweenPosition? position)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.CreateSense(entryId, sense, position);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task<Sense> IMiniLcmWriteApi.UpdateSense(Guid entryId, Sense before, Sense after, IMiniLcmApi? api)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.UpdateSense(entryId, before, after, api ?? this);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task<ExampleSentence> IMiniLcmWriteApi.CreateExampleSentence(Guid entryId, Guid senseId, ExampleSentence exampleSentence, BetweenPosition? position)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.CreateExampleSentence(entryId, senseId, exampleSentence, position);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task<ExampleSentence> IMiniLcmWriteApi.UpdateExampleSentence(Guid entryId, Guid senseId, ExampleSentence before, ExampleSentence after, IMiniLcmApi? api)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.UpdateExampleSentence(entryId, senseId, before, after, api ?? this);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task<Picture> IMiniLcmWriteApi.CreatePicture(Guid entryId, Guid senseId, Picture picture, BetweenPosition? position)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.CreatePicture(entryId, senseId, picture, position);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task<Picture> IMiniLcmWriteApi.UpdatePicture(Guid entryId, Guid senseId, Guid pictureId, UpdateObjectInput<Picture> update)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.UpdatePicture(entryId, senseId, pictureId, update);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task<Picture> IMiniLcmWriteApi.UpdatePicture(Guid entryId, Guid senseId, Picture before, Picture after, IMiniLcmApi? api)
    {
        await using var _ = BeginTrackingChanges();
        var result = await _api.UpdatePicture(entryId, senseId, before, after, api ?? this);
        NotifyEntryChanged(entryId);
        return result;
    }

    async Task IMiniLcmWriteApi.MovePicture(Guid entryId, Guid senseId, Guid pictureId, BetweenPosition position, MoveKind kind)
    {
        await _api.MovePicture(entryId, senseId, pictureId, position, kind);
        NotifyEntryChanged(entryId);
    }

    async Task IMiniLcmWriteApi.DeletePicture(Guid entryId, Guid senseId, Guid pictureId)
    {
        await _api.DeletePicture(entryId, senseId, pictureId);
        NotifyEntryChanged(entryId);
    }

    async Task<ComplexFormComponent> IMiniLcmWriteApi.CreateComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent>? position)
    {
        var result = await _api.CreateComplexFormComponent(complexFormComponent, position);
        NotifyEntriesChanged(result.ComplexFormEntryId, result.ComponentEntryId);
        return result;
    }

    async Task IMiniLcmWriteApi.SubmitCreateComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent>? position)
    {
        await _api.SubmitCreateComplexFormComponent(complexFormComponent, position);
        NotifyEntriesChanged(complexFormComponent.ComplexFormEntryId, complexFormComponent.ComponentEntryId);
    }

    async Task IMiniLcmWriteApi.DeleteComplexFormComponent(ComplexFormComponent complexFormComponent)
    {
        await _api.DeleteComplexFormComponent(complexFormComponent);
        NotifyEntriesChanged(complexFormComponent.ComplexFormEntryId, complexFormComponent.ComponentEntryId);
    }

    // Deleting an entry or sense also deletes the complex-form links to it, which changes the entries at their other
    // ends: read those links first, as they are gone afterwards.
    async Task IMiniLcmWriteApi.DeleteEntry(Guid id)
    {
        await using var _ = BeginTrackingChanges();
        var entry = await _api.GetEntry(id);
        await _api.DeleteEntry(id);
        if (entry is not null)
        {
            NotifyEntriesChanged([
                .. entry.Components.Select(c => c.ComponentEntryId),
                .. entry.ComplexForms.Select(c => c.ComplexFormEntryId),
            ]);
        }
        NotifyEntryDeleted(id);
    }

    async Task IMiniLcmWriteApi.DeleteSense(Guid entryId, Guid senseId)
    {
        await using var _ = BeginTrackingChanges();
        var entry = await _api.GetEntry(entryId);
        await _api.DeleteSense(entryId, senseId);
        NotifyEntriesChanged([
            entryId,
            .. (entry?.ComplexForms ?? []).Where(c => c.ComponentSenseId == senseId).Select(c => c.ComplexFormEntryId),
        ]);
    }

    async Task IMiniLcmWriteApi.DeleteExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId)
    {
        await _api.DeleteExampleSentence(entryId, senseId, exampleSentenceId);
        NotifyEntryChanged(entryId);
    }

    private void NotifyCommentsChanged() => bus.PublishCommentsChanged(project);

    async Task<CommentThread> IMiniLcmWriteApi.CreateCommentThread(CommentThread thread, UserComment firstComment)
    {
        var result = await _api.CreateCommentThread(thread, firstComment);
        NotifyCommentsChanged();
        return result;
    }

    async Task<UserComment> IMiniLcmWriteApi.AddUserComment(Guid threadId, UserComment comment)
    {
        var result = await _api.AddUserComment(threadId, comment);
        NotifyCommentsChanged();
        return result;
    }

    async Task<UserComment> IMiniLcmWriteApi.EditUserComment(Guid commentId, string text)
    {
        var result = await _api.EditUserComment(commentId, text);
        NotifyCommentsChanged();
        return result;
    }

    async Task<CommentThread> IMiniLcmWriteApi.SetCommentThreadStatus(Guid threadId, ThreadStatus status)
    {
        var result = await _api.SetCommentThreadStatus(threadId, status);
        NotifyCommentsChanged();
        return result;
    }

    async Task IMiniLcmWriteApi.DeleteUserComment(Guid commentId)
    {
        await _api.DeleteUserComment(commentId);
        NotifyCommentsChanged();
    }

    async Task IMiniLcmWriteApi.DeleteCommentThread(Guid threadId)
    {
        await _api.DeleteCommentThread(threadId);
        NotifyCommentsChanged();
    }

    // Read-status writes stay silent on purpose: marking a thread read shouldn't refresh the entry list.
    Task IMiniLcmWriteApi.MarkCommentRead(Guid commentId) => _api.MarkCommentRead(commentId);
    Task IMiniLcmWriteApi.MarkCommentThreadUnread(Guid threadId) => _api.MarkCommentThreadUnread(threadId);
    Task IMiniLcmWriteApi.MarkCommentThreadRead(Guid threadId) => _api.MarkCommentThreadRead(threadId);
    Task IMiniLcmWriteApi.MarkAllCommentsRead() => _api.MarkAllCommentsRead();

    void IDisposable.Dispose()
    {
    }
}
