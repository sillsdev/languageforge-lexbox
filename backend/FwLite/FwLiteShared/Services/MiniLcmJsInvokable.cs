using FwLiteShared.Sync;
using LcmCrdt;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MiniLcm;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.Wrappers;
using Reinforced.Typings.Attributes;

namespace FwLiteShared.Services;

public class MiniLcmJsInvokable(
    IMiniLcmApi api,
    IBackgroundSyncService backgroundSyncService,
    IProjectIdentifier project,
    ILogger<MiniLcmJsInvokable> logger,
    MiniLcmApiNotifyWrapperFactory notificationWrapperFactory,
    MiniLcmApiUserFacingWrappers userFacingWrappers
    ) : IDisposable
{
    private readonly IMiniLcmApi _wrappedApi = userFacingWrappers.Apply(api, project, notificationWrapperFactory);

    public record MiniLcmFeatures(bool? History, bool? Write, bool? OpenWithFlex, bool? Feedback, bool? Sync, bool? Audio, bool? CustomViews, bool? Comments, bool? CommentWrite, bool? FieldWorksSync, bool? Plugins);
    private bool SupportsSync => project.DataFormat == ProjectDataFormat.Harmony && api is CrdtMiniLcmApi;
    [JSInvokable]
    public MiniLcmFeatures SupportedFeatures()
    {
        var isCrdtProject = project.DataFormat == ProjectDataFormat.Harmony;
        var isFwDataProject = project.DataFormat == ProjectDataFormat.FwData;
        return new(History: isCrdtProject, Write: CanWrite, OpenWithFlex: isFwDataProject, Feedback: true, Sync: SupportsSync, Audio: true, CustomViews: isCrdtProject, Comments: isCrdtProject, CommentWrite: CanComment, FieldWorksSync: CanSyncFieldWorks, Plugins: isCrdtProject);
    }

    // Not CrdtProject.Data: that's a snapshot from when the project was opened, and a sync can update the role afterwards.
    private bool CanWrite => api is not CrdtMiniLcmApi crdtApi || !crdtApi.ProjectData.IsReadonly;
    private bool CanComment => api is CrdtMiniLcmApi crdtApi && crdtApi.ProjectData.CanComment;
    private bool CanSyncFieldWorks => api is CrdtMiniLcmApi crdtApi && crdtApi.ProjectData.CanSyncFieldWorks;

    //todo move info notify wrapper factory
    private void OnDataChanged()
    {
        // Do *not* check wrappedApi here
        if (api is IMiniLcmSaveApi saveApi)
        {
            saveApi.Save();
        }
        if (SupportsSync)
        {
            backgroundSyncService.TriggerSync(project);
        }
    }

    [JSInvokable]
    public Task<WritingSystems> GetWritingSystems()
    {
        return _wrappedApi.GetWritingSystems();
    }

    [JSInvokable]
    public ValueTask<PartOfSpeech[]> GetPartsOfSpeech()
    {
        return _wrappedApi.GetPartsOfSpeech().ToArrayAsync();
    }

    [JSInvokable]
    public ValueTask<Publication[]> GetPublications()
    {
        return _wrappedApi.GetPublications().ToArrayAsync();
    }

    [JSInvokable]
    public Task<SemanticDomain[]> GetSemanticDomains()
    {
        return Task.Run(async () => await _wrappedApi.GetSemanticDomains().ToArrayAsync());
    }

    [JSInvokable]
    public ValueTask<ComplexFormType[]> GetComplexFormTypes()
    {
        return _wrappedApi.GetComplexFormTypes().ToArrayAsync();
    }

    [JSInvokable]
    public ValueTask<CustomView[]> GetCustomViews()
    {
        return _wrappedApi.GetCustomViews().ToArrayAsync();
    }

    [JSInvokable]
    public Task<CustomView?> GetCustomView(Guid id)
    {
        return _wrappedApi.GetCustomView(id);
    }

    [JSInvokable]
    public Task<ComplexFormType?> GetComplexFormType(Guid id)
    {
        return _wrappedApi.GetComplexFormType(id);
    }

    [JSInvokable]
    public async ValueTask<MorphType[]> GetMorphTypes()
    {
        return ApplyEmptyMorphTypeFallback(await _wrappedApi.GetMorphTypes().ToArrayAsync());
    }

    /// <summary>
    /// Temporary UI stopgap after #2350 removed migrate-time morph-type seeding for blank CRDT projects.
    /// </summary>
    internal static MorphType[] ApplyEmptyMorphTypeFallback(MorphType[] morphTypes)
    {
        if (morphTypes.Length != 0) return morphTypes;
        return [.. CanonicalMorphTypes.All.Values.Select(mt => mt.Copy())];
    }

    [JSInvokable]
    public Task<int> CountEntries(string? query, FilterQueryOptions? options)
    {
        return Task.Run(() => _wrappedApi.CountEntries(query, options));
    }

    // PROTOTYPE: the "other fields" search runs in the background (BackgroundQueryGate): any other entry read
    // stops it. Null tells the viewer that happened; it asks again if it still wants the answer.
    [JSInvokable]
    public Task<int?> CountOtherFields(string query, FilterQueryOptions? options)
    {
        var background = (options ?? FilterQueryOptions.Default) with { SearchFields = ExtraSearchFields.AllOnly };
        return Task.Run(async () =>
        {
            try { return (int?)await _wrappedApi.CountEntries(query, background); }
            catch (OperationCanceledException) { return null; }
        });
    }

    [JSInvokable]
    public Task<Entry[]?> SearchOtherFields(string query, QueryOptions? options = null)
    {
        var background = (options ?? QueryOptions.Default) with { SearchFields = ExtraSearchFields.AllOnly };
        return Task.Run(async () =>
        {
            try { return (Entry[]?)await _wrappedApi.SearchEntries(query, background).ToArrayAsync(); }
            catch (OperationCanceledException) { return null; }
        });
    }

    [JSInvokable]
    public Task<int> GetEntryIndex(Guid id, string? query, IndexQueryOptions? options)
    {
        return Task.Run(async () =>
        {
            try { return await _wrappedApi.GetEntryIndex(id, query, options); }
            // PROTOTYPE: an index in the "other fields" section that a newer read stopped; the viewer treats -1 as "not found"
            catch (OperationCanceledException) { return -1; }
        });
    }

    [JSInvokable]
    public Task<Entry[]> GetEntries(QueryOptions? options = null)
    {
        return Task.Run(async () => await _wrappedApi.GetEntries(options).ToArrayAsync());
    }

    [JSInvokable]
    public Task<Entry[]> SearchEntries(string query, QueryOptions? options = null)
    {
        return Task.Run(async () => await _wrappedApi.SearchEntries(query, options).ToArrayAsync());
    }

    [JSInvokable]
    public Task<Entry?> GetEntry(Guid id)
    {
        return Task.Run(async () => await _wrappedApi.GetEntry(id));
    }

    [JSInvokable]
    public Task<Sense?> GetSense(Guid entryId, Guid id)
    {
        return _wrappedApi.GetSense(entryId, id);
    }

    [JSInvokable]
    public Task<PartOfSpeech?> GetPartOfSpeech(Guid id)
    {
        return _wrappedApi.GetPartOfSpeech(id);
    }

    [JSInvokable]
    public Task<SemanticDomain?> GetSemanticDomain(Guid id)
    {
        return _wrappedApi.GetSemanticDomain(id);
    }

    [JSInvokable]
    public Task<ExampleSentence?> GetExampleSentence(Guid entryId, Guid senseId, Guid id)
    {
        return _wrappedApi.GetExampleSentence(entryId, senseId, id);
    }

    [JSInvokable]
    public Task<WritingSystem> CreateWritingSystem(WritingSystemType type, WritingSystem writingSystem)
    {
        return _wrappedApi.CreateWritingSystem(writingSystem);
    }

    [JSInvokable]
    public async Task<WritingSystem> UpdateWritingSystem(WritingSystem before, WritingSystem after)
    {
        var updatedWritingSystem = await _wrappedApi.UpdateWritingSystem(before, after);
        OnDataChanged();
        return updatedWritingSystem;
    }

    [JSInvokable]
    public async Task<PartOfSpeech> CreatePartOfSpeech(PartOfSpeech partOfSpeech)
    {
        var createdPartOfSpeech = await _wrappedApi.CreatePartOfSpeech(partOfSpeech);
        OnDataChanged();
        return createdPartOfSpeech;
    }

    [JSInvokable]
    public async Task<PartOfSpeech> UpdatePartOfSpeech(PartOfSpeech before, PartOfSpeech after)
    {
        var updatedPartOfSpeech = await _wrappedApi.UpdatePartOfSpeech(before, after);
        OnDataChanged();
        return updatedPartOfSpeech;
    }

    [JSInvokable]
    public async Task DeletePartOfSpeech(Guid id)
    {
        await _wrappedApi.DeletePartOfSpeech(id);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<SemanticDomain> CreateSemanticDomain(SemanticDomain semanticDomain)
    {
        var createdSemanticDomain = await _wrappedApi.CreateSemanticDomain(semanticDomain);
        OnDataChanged();
        return createdSemanticDomain;
    }

    [JSInvokable]
    public async Task<SemanticDomain> UpdateSemanticDomain(SemanticDomain before, SemanticDomain after)
    {
        var updatedSemanticDomain = await _wrappedApi.UpdateSemanticDomain(before, after);
        OnDataChanged();
        return updatedSemanticDomain;
    }

    [JSInvokable]
    public async Task DeleteSemanticDomain(Guid id)
    {
        await _wrappedApi.DeleteSemanticDomain(id);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<ComplexFormType> CreateComplexFormType(ComplexFormType complexFormType)
    {
        var createdComplexFormType = await _wrappedApi.CreateComplexFormType(complexFormType);
        OnDataChanged();
        return createdComplexFormType;
    }

    [JSInvokable]
    public async Task<ComplexFormType> UpdateComplexFormType(ComplexFormType before, ComplexFormType after)
    {
        var updatedComplexFormType = await _wrappedApi.UpdateComplexFormType(before, after);
        OnDataChanged();
        return updatedComplexFormType;
    }

    [JSInvokable]
    public async Task DeleteComplexFormType(Guid id)
    {
        await _wrappedApi.DeleteComplexFormType(id);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<CustomView> CreateCustomView(CustomView customView)
    {
        var createdCustomView = await _wrappedApi.CreateCustomView(customView);
        OnDataChanged();
        return createdCustomView;
    }

    [JSInvokable]
    public async Task<CustomView> UpdateCustomView(CustomView customView)
    {
        var updatedCustomView = await _wrappedApi.UpdateCustomView(customView);
        OnDataChanged();
        return updatedCustomView;
    }

    [JSInvokable]
    public async Task DeleteCustomView(Guid id)
    {
        await _wrappedApi.DeleteCustomView(id);
        OnDataChanged();
    }

    [JSInvokable]
    public ValueTask<Plugin[]> GetPlugins()
    {
        return _wrappedApi.GetPlugins().ToArrayAsync();
    }

    [JSInvokable]
    [TsFunction(Type = "Promise<IPlugin | null>")]
    public Task<Plugin?> GetPlugin(Guid id)
    {
        return _wrappedApi.GetPlugin(id);
    }

    [JSInvokable]
    public async Task<Plugin> CreatePlugin(Plugin plugin)
    {
        var createdPlugin = await _wrappedApi.CreatePlugin(plugin);
        OnDataChanged();
        return createdPlugin;
    }

    [JSInvokable]
    public async Task<Plugin> UpdatePlugin(Plugin plugin)
    {
        var updatedPlugin = await _wrappedApi.UpdatePlugin(plugin);
        OnDataChanged();
        return updatedPlugin;
    }

    [JSInvokable]
    public async Task DeletePlugin(Guid id)
    {
        await _wrappedApi.DeletePlugin(id);
        OnDataChanged();
    }

    [JSInvokable]
    public ValueTask<CommentThread[]> GetCommentThreads(SubjectType subjectType, Guid subjectId, bool includeComments = false)
    {
        return _wrappedApi.GetCommentThreads(subjectType, subjectId, includeComments).ToArrayAsync();
    }

    [JSInvokable]
    public Task<CommentThread?> GetCommentThread(Guid id)
    {
        return _wrappedApi.GetCommentThread(id);
    }

    [JSInvokable]
    public ValueTask<UserComment[]> GetUserComments(Guid threadId)
    {
        return _wrappedApi.GetUserComments(threadId).ToArrayAsync();
    }

    [JSInvokable]
    public Task<UserComment?> GetUserComment(Guid id)
    {
        return _wrappedApi.GetUserComment(id);
    }

    [JSInvokable]
    public ValueTask<UserComment[]> GetUnreadComments(Guid? threadId = null)
    {
        return _wrappedApi.GetUnreadComments(threadId).ToArrayAsync();
    }

    [JSInvokable]
    public ValueTask<UserComment[]> GetUnreadCommentsForSubject(SubjectType subjectType, Guid subjectId)
    {
        return _wrappedApi.GetUnreadCommentsForSubject(subjectType, subjectId).ToArrayAsync();
    }

    [JSInvokable]
    public Task<int> CountUnreadComments(Guid? threadId = null)
    {
        return _wrappedApi.CountUnreadComments(threadId);
    }

    [JSInvokable]
    public async Task<CommentThread> CreateCommentThread(CommentThread thread, UserComment firstComment)
    {
        var createdThread = await _wrappedApi.CreateCommentThread(thread, firstComment);
        OnDataChanged();
        return createdThread;
    }

    [JSInvokable]
    public async Task<UserComment> AddUserComment(Guid threadId, UserComment comment)
    {
        var createdComment = await _wrappedApi.AddUserComment(threadId, comment);
        OnDataChanged();
        return createdComment;
    }

    [JSInvokable]
    public async Task<UserComment> EditUserComment(Guid commentId, string text)
    {
        var updatedComment = await _wrappedApi.EditUserComment(commentId, text);
        OnDataChanged();
        return updatedComment;
    }

    [JSInvokable]
    public async Task<CommentThread> SetCommentThreadStatus(Guid threadId, ThreadStatus status)
    {
        var updatedThread = await _wrappedApi.SetCommentThreadStatus(threadId, status);
        OnDataChanged();
        return updatedThread;
    }

    [JSInvokable]
    public async Task DeleteUserComment(Guid commentId)
    {
        await _wrappedApi.DeleteUserComment(commentId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task DeleteCommentThread(Guid threadId)
    {
        await _wrappedApi.DeleteCommentThread(threadId);
        OnDataChanged();
    }

    [JSInvokable]
    public Task MarkCommentRead(Guid commentId)
    {
        return _wrappedApi.MarkCommentRead(commentId);
    }

    [JSInvokable]
    public Task MarkCommentThreadUnread(Guid threadId)
    {
        return _wrappedApi.MarkCommentThreadUnread(threadId);
    }

    [JSInvokable]
    public Task MarkCommentThreadRead(Guid threadId)
    {
        return _wrappedApi.MarkCommentThreadRead(threadId);
    }

    [JSInvokable]
    public Task MarkAllCommentsRead()
    {
        return _wrappedApi.MarkAllCommentsRead();
    }

    [JSInvokable]
    public async Task<Entry> CreateEntry(Entry entry, CreateEntryOptions options)
    {
        var createdEntry = await Task.Run(async () => await _wrappedApi.CreateEntry(entry, options));
        OnDataChanged();
        return createdEntry;
    }

    [JSInvokable]
    public async Task<Entry> UpdateEntry(Entry before, Entry after)
    {
        var result = await Task.Run(async () => await _wrappedApi.UpdateEntry(before, after));
        OnDataChanged();
        return result;
    }

    [JSInvokable]
    public async Task DeleteEntry(Guid id)
    {
        await Task.Run(async () => await _wrappedApi.DeleteEntry(id));
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<ComplexFormComponent> CreateComplexFormComponent(ComplexFormComponent complexFormComponent)
    {
        var createdComplexFormComponent = await _wrappedApi.CreateComplexFormComponent(complexFormComponent);
        OnDataChanged();
        return createdComplexFormComponent;
    }

    [JSInvokable]
    public async Task DeleteComplexFormComponent(ComplexFormComponent complexFormComponent)
    {
        await _wrappedApi.DeleteComplexFormComponent(complexFormComponent);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task AddComplexFormType(Guid entryId, Guid complexFormTypeId)
    {
        await _wrappedApi.AddComplexFormType(entryId, complexFormTypeId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task RemoveComplexFormType(Guid entryId, Guid complexFormTypeId)
    {
        await _wrappedApi.RemoveComplexFormType(entryId, complexFormTypeId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<Sense> CreateSense(Guid entryId, Sense sense)
    {
        var createdSense = await _wrappedApi.CreateSense(entryId, sense);
        OnDataChanged();
        return createdSense;
    }

    [JSInvokable]
    public async Task<Sense> UpdateSense(Guid entryId, Sense before, Sense after)
    {
        var updatedSense = await _wrappedApi.UpdateSense(entryId, before, after);
        OnDataChanged();
        return updatedSense;
    }

    [JSInvokable]
    public async Task DeleteSense(Guid entryId, Guid senseId)
    {
        await _wrappedApi.DeleteSense(entryId, senseId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task AddSemanticDomainToSense(Guid senseId, SemanticDomain semanticDomain)
    {
        await _wrappedApi.AddSemanticDomainToSense(senseId, semanticDomain);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task RemoveSemanticDomainFromSense(Guid senseId, Guid semanticDomainId)
    {
        await _wrappedApi.RemoveSemanticDomainFromSense(senseId, semanticDomainId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<ExampleSentence> CreateExampleSentence(Guid entryId, Guid senseId, ExampleSentence exampleSentence)
    {
        var createdExampleSentence = await _wrappedApi.CreateExampleSentence(entryId, senseId, exampleSentence);
        OnDataChanged();
        return createdExampleSentence;
    }

    [JSInvokable]
    public async Task<ExampleSentence> UpdateExampleSentence(Guid entryId, Guid senseId, ExampleSentence before, ExampleSentence after)
    {
        var updatedExampleSentence = await _wrappedApi.UpdateExampleSentence(entryId, senseId, before, after);
        OnDataChanged();
        return updatedExampleSentence;
    }

    [JSInvokable]
    public async Task DeleteExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId)
    {
        await _wrappedApi.DeleteExampleSentence(entryId, senseId, exampleSentenceId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<Picture> CreatePicture(Guid entryId, Guid senseId, Picture picture)
    {
        var createdPicture = await _wrappedApi.CreatePicture(entryId, senseId, picture);
        OnDataChanged();
        return createdPicture;
    }

    [JSInvokable]
    public async Task<Picture> UpdatePicture(Guid entryId, Guid senseId, Picture before, Picture after)
    {
        var updatedPicture = await _wrappedApi.UpdatePicture(entryId, senseId, before, after);
        OnDataChanged();
        return updatedPicture;
    }

    [JSInvokable]
    // previousPictureId and nextPictureId represent the target position, where the picture should end up after being moved
    public async Task MovePicture(Guid entryId, Guid senseId, Guid pictureId, Guid? previousPictureId = null, Guid? nextPictureId = null)
    {
        await _wrappedApi.MovePicture(entryId, senseId, pictureId, new MiniLcm.SyncHelpers.BetweenPosition(previousPictureId, nextPictureId));
        OnDataChanged();
    }

    [JSInvokable]
    public async Task DeletePicture(Guid entryId, Guid senseId, Guid pictureId)
    {
        await _wrappedApi.DeletePicture(entryId, senseId, pictureId);
        OnDataChanged();
    }

    [JSInvokable]
    public async Task<ReadFileResponseJs> GetFileStream(string mediaUri, bool downloadIfMissing)
    {
        var result = await _wrappedApi.GetFileStream(new MediaUri(mediaUri), downloadIfMissing);
        var stream = result.Stream is null ? null : new DotNetStreamReference(result.Stream);
        return new ReadFileResponseJs(stream, result.FileName, result.Result, result.ErrorMessage);
    }

    public record ReadFileResponseJs(
        DotNetStreamReference? Stream,
        string? FileName,
        ReadFileResult Result,
        string? ErrorMessage);
    public const int TenMbFileLimit = 10 * 1024 * 1024;

    [JSInvokable]
    public Task<UploadFileResponse> SaveFile(IJSStreamReference streamReference, LcmFileMetadata metadata)
    {
        if (streamReference.Length > TenMbFileLimit)
            return Task.FromResult(new UploadFileResponse(UploadFileResult.TooBig));

        return Task.Run(async () =>
        {
            await using var stream = await streamReference.OpenReadStreamAsync(TenMbFileLimit);
            var result = await _wrappedApi.SaveFile(stream, metadata);
            try
            {
                await streamReference.DisposeAsync();
            }
            catch (Exception e)
            {
                logger.LogError(e, "Error disposing stream reference");
            }
            return result;
        });
    }

    public void Dispose()
    {
        _wrappedApi.Dispose();
        // Note we do *not* call .Dispose() on the api handed to us in the constructor param: that's the job of the DI container,
        // or for FwData projects of ProjectServicesProvider.OpenFwDataProject
    }
}
