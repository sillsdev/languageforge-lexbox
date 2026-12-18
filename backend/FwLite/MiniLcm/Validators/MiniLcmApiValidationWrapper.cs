using FluentValidation;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.SyncHelpers;
using MiniLcm.Wrappers;

namespace MiniLcm.Validators;

public class MiniLcmApiValidationWrapperFactory(MiniLcmValidators validators) : IMiniLcmWrapperFactory
{
    public IMiniLcmApi Create(IMiniLcmApi api, IProjectIdentifier _unused) => Create(api);

    public IMiniLcmApi Create(IMiniLcmApi api)
    {
        return new MiniLcmApiValidationWrapper(api, validators);
    }
}

public partial class MiniLcmApiValidationWrapper(
    IMiniLcmApi api,
    MiniLcmValidators validators) : IMiniLcmApi
{
    private readonly IMiniLcmApi _api = api;

    // BeaKona.AutoInterface only forwards IMiniLcmReadApi methods.
    // IMiniLcmWriteApi methods are NOT auto-forwarded, ensuring compile-time
    // enforcement that all write methods are manually implemented below.
    [BeaKona.AutoInterface]
    private IMiniLcmReadApi ReadApi => _api;

    #region WritingSystem

    public async Task<WritingSystem> CreateWritingSystem(WritingSystem writingSystem, BetweenPosition<WritingSystemId?>? between = null)
    {
        await validators.ValidateAndThrow(writingSystem);
        return await _api.CreateWritingSystem(writingSystem, between);
    }

    public async Task<WritingSystem> UpdateWritingSystem(WritingSystemId id, WritingSystemType type, UpdateObjectInput<WritingSystem> update)
    {
        await validators.ValidateAndThrow(update);
        // The patch alone can't show cross-field rules (e.g. collation rules vs. locale), so validate the patched result
        var current = await ReadApi.GetWritingSystem(id, type);
        if (current is not null)
        {
            var patched = current.Copy();
            update.Apply(patched);
            await validators.ValidateAndThrow(patched);
        }
        return await _api.UpdateWritingSystem(id, type, update);
    }

    public async Task<WritingSystem> UpdateWritingSystem(WritingSystem before, WritingSystem after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdateWritingSystem(before, after, api ?? this);
    }

    public Task MoveWritingSystem(WritingSystemId id, WritingSystemType type, BetweenPosition<WritingSystemId?> between)
    {
        return _api.MoveWritingSystem(id, type, between);
    }

    #endregion

    #region PartOfSpeech

    public async Task<PartOfSpeech> CreatePartOfSpeech(PartOfSpeech partOfSpeech)
    {
        await validators.ValidateAndThrow(partOfSpeech);
        return await _api.CreatePartOfSpeech(partOfSpeech);
    }

    public Task<PartOfSpeech> UpdatePartOfSpeech(Guid id, UpdateObjectInput<PartOfSpeech> update)
    {
        return _api.UpdatePartOfSpeech(id, update);
    }

    public Task SubmitUpdatePartOfSpeech(Guid id, UpdateObjectInput<PartOfSpeech> update)
    {
        return _api.SubmitUpdatePartOfSpeech(id, update);
    }

    public async Task<PartOfSpeech> UpdatePartOfSpeech(PartOfSpeech before, PartOfSpeech after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdatePartOfSpeech(before, after, api ?? this);
    }

    public Task DeletePartOfSpeech(Guid id)
    {
        return _api.DeletePartOfSpeech(id);
    }

    #endregion

    #region Publication

    public async Task<Publication> CreatePublication(Publication pub)
    {
        await validators.ValidateAndThrow(pub);
        if (pub.IsMain && await GetExistingMain() is not null)
            throw new ValidationException("Cannot create a second main publication. A main publication already exists.");
        return await _api.CreatePublication(pub);
    }

    public async Task<Publication> UpdatePublication(Guid id, UpdateObjectInput<Publication> update)
    {
        await validators.ValidateAndThrow(update);
        if (update.TryGetPropertyChange<Publication, bool>(nameof(Publication.IsMain), out var isMain) && isMain)
            await ThrowIfAnotherMainExists(id);
        return await _api.UpdatePublication(id, update);
    }

    public async Task SubmitUpdatePublication(Guid id, UpdateObjectInput<Publication> update)
    {
        await validators.ValidateAndThrow(update);
        if (update.TryGetPropertyChange<Publication, bool>(nameof(Publication.IsMain), out var isMain) && isMain)
            await ThrowIfAnotherMainExists(id);
        await _api.SubmitUpdatePublication(id, update);
    }

    public async Task<Publication> UpdatePublication(Publication before, Publication after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        // This overload bypasses PublicationUpdateValidator, so enforce the single-main invariant here too.
        if (after.IsMain && !before.IsMain)
            await ThrowIfAnotherMainExists(after.Id);
        if (before.IsMain && !after.IsMain)
            throw new ValidationException("Cannot turn off the IsMain flag on a publication; the main publication is fixed.");
        return await _api.UpdatePublication(before, after, api ?? this);
    }

    public Task DeletePublication(Guid id)
    {
        return _api.DeletePublication(id);
    }

    private async Task ThrowIfAnotherMainExists(Guid id)
    {
        if (await GetExistingMain() is { } main && main.Id != id)
            throw new ValidationException("Cannot set IsMain on this publication. Another publication is already the main publication.");
    }

    private async Task<Publication?> GetExistingMain()
    {
        await foreach (var publication in _api.GetPublications())
        {
            if (publication.IsMain) return publication;
        }
        return null;
    }

    #endregion

    #region SemanticDomain

    public async Task<SemanticDomain> CreateSemanticDomain(SemanticDomain semanticDomain)
    {
        await validators.ValidateAndThrow(semanticDomain);
        return await _api.CreateSemanticDomain(semanticDomain);
    }

    public Task<SemanticDomain> UpdateSemanticDomain(Guid id, UpdateObjectInput<SemanticDomain> update)
    {
        return _api.UpdateSemanticDomain(id, update);
    }

    public Task SubmitUpdateSemanticDomain(Guid id, UpdateObjectInput<SemanticDomain> update)
    {
        return _api.SubmitUpdateSemanticDomain(id, update);
    }

    public async Task<SemanticDomain> UpdateSemanticDomain(SemanticDomain before, SemanticDomain after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdateSemanticDomain(before, after, api ?? this);
    }

    public Task DeleteSemanticDomain(Guid id)
    {
        return _api.DeleteSemanticDomain(id);
    }

    #endregion

    #region ComplexFormType

    public async Task<ComplexFormType> CreateComplexFormType(ComplexFormType complexFormType)
    {
        await validators.ValidateAndThrow(complexFormType);
        return await _api.CreateComplexFormType(complexFormType);
    }

    public Task<ComplexFormType> UpdateComplexFormType(Guid id, UpdateObjectInput<ComplexFormType> update)
    {
        return _api.UpdateComplexFormType(id, update);
    }

    public Task SubmitUpdateComplexFormType(Guid id, UpdateObjectInput<ComplexFormType> update)
    {
        return _api.SubmitUpdateComplexFormType(id, update);
    }

    public async Task<ComplexFormType> UpdateComplexFormType(ComplexFormType before, ComplexFormType after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdateComplexFormType(before, after, api ?? this);
    }

    public Task DeleteComplexFormType(Guid id)
    {
        return _api.DeleteComplexFormType(id);
    }

    #endregion

    #region MorphType

    public async Task<MorphType> CreateMorphType(MorphType morphType)
    {
        await validators.ValidateAndThrow(morphType);
        return await _api.CreateMorphType(morphType);
    }

    public async Task<MorphType> UpdateMorphType(Guid id, UpdateObjectInput<MorphType> update)
    {
        await validators.ValidateAndThrow(update);
        return await _api.UpdateMorphType(id, update);
    }

    public async Task<MorphType> UpdateMorphType(MorphType before, MorphType after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdateMorphType(before, after, api ?? this);
    }

    #endregion

    #region Entry

    public async Task<Entry> CreateEntry(Entry entry, CreateEntryOptions? options = null)
    {
        await validators.ValidateAndThrow(entry);
        await ThrowIfComponentSenseNotInEntry(entry, [..entry.Components, ..entry.ComplexForms]);
        return await _api.CreateEntry(entry, options);
    }

    public Task<Entry> UpdateEntry(Guid id, UpdateObjectInput<Entry> update)
    {
        return _api.UpdateEntry(id, update);
    }

    public Task SubmitUpdateEntry(Guid id, UpdateObjectInput<Entry> update)
    {
        return _api.SubmitUpdateEntry(id, update);
    }

    public async Task<Entry> UpdateEntry(Entry before, Entry after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        // Only new links: an existing one may point at a sense that has since moved to another entry.
        var existing = before.Components.Concat(before.ComplexForms).Select(ComponentKey).ToHashSet();
        await ThrowIfComponentSenseNotInEntry(after,
            after.Components.Concat(after.ComplexForms).Where(c => !existing.Contains(ComponentKey(c))));
        return await _api.UpdateEntry(before, after, api ?? this);
    }

    private static (Guid, Guid, Guid?) ComponentKey(ComplexFormComponent c) =>
        (c.ComplexFormEntryId, c.ComponentEntryId, c.ComponentSenseId);

    private async Task ThrowIfComponentSenseNotInEntry(Entry entry, IEnumerable<ComplexFormComponent> components)
    {
        foreach (var component in components)
        {
            if (component.ComponentSenseId is not { } senseId) continue;
            var componentEntryId = component.ComponentEntryId == Guid.Empty ? entry.Id : component.ComponentEntryId;
            var senseEntryId = entry.Senses.Any(s => s.Id == senseId)
                ? entry.Id
                : (await ReadApi.GetSense(senseId))?.EntryId;
            ThrowIfSenseEntryMismatch(senseId, senseEntryId, componentEntryId);
        }
    }

    private static void ThrowIfSenseEntryMismatch(Guid senseId, Guid? senseEntryId, Guid componentEntryId)
    {
        if (senseEntryId is not null && senseEntryId != componentEntryId)
            throw new ValidationException(
                $"Component sense {senseId} belongs to entry {senseEntryId}, not to component entry {componentEntryId}");
    }

    public Task DeleteEntry(Guid id)
    {
        return _api.DeleteEntry(id);
    }

    public async Task<ComplexFormComponent> CreateComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent>? position = null)
    {
        if (complexFormComponent.ComponentSenseId is { } senseId)
            ThrowIfSenseEntryMismatch(senseId, (await ReadApi.GetSense(senseId))?.EntryId, complexFormComponent.ComponentEntryId);
        return await _api.CreateComplexFormComponent(complexFormComponent, position);
    }

    public Task SubmitCreateComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent>? position = null)
    {
        return _api.SubmitCreateComplexFormComponent(complexFormComponent, position);
    }

    public Task MoveComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent> between)
    {
        return _api.MoveComplexFormComponent(complexFormComponent, between);
    }

    public Task SubmitMoveComplexFormComponent(ComplexFormComponent complexFormComponent, BetweenPosition<ComplexFormComponent> between)
    {
        return _api.SubmitMoveComplexFormComponent(complexFormComponent, between);
    }

    public Task SubmitMoveSense(Guid entryId, Guid senseId, BetweenPosition position, MoveKind kind = MoveKind.Reorder)
    {
        return _api.SubmitMoveSense(entryId, senseId, position, kind);
    }

    public Task SubmitMoveExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, BetweenPosition position, MoveKind kind = MoveKind.Reorder)
    {
        return _api.SubmitMoveExampleSentence(entryId, senseId, exampleSentenceId, position, kind);
    }

    public Task DeleteComplexFormComponent(ComplexFormComponent complexFormComponent)
    {
        return _api.DeleteComplexFormComponent(complexFormComponent);
    }

    public Task AddComplexFormType(Guid entryId, Guid complexFormTypeId)
    {
        return _api.AddComplexFormType(entryId, complexFormTypeId);
    }

    public Task RemoveComplexFormType(Guid entryId, Guid complexFormTypeId)
    {
        return _api.RemoveComplexFormType(entryId, complexFormTypeId);
    }

    public Task AddPublication(Guid entryId, Guid publicationId)
    {
        return _api.AddPublication(entryId, publicationId);
    }

    public Task RemovePublication(Guid entryId, Guid publicationId)
    {
        return _api.RemovePublication(entryId, publicationId);
    }

    #endregion

    #region Sense

    public async Task<Sense> CreateSense(Guid entryId, Sense sense, BetweenPosition? between = null)
    {
        await validators.ValidateAndThrow(sense);
        return await _api.CreateSense(entryId, sense, between);
    }

    public async Task SubmitCreateSense(Guid entryId, Sense sense, BetweenPosition? position = null)
    {
        await validators.ValidateAndThrow(sense);
        await _api.SubmitCreateSense(entryId, sense, position);
    }

    public Task<Sense> UpdateSense(Guid entryId, Guid senseId, UpdateObjectInput<Sense> update)
    {
        return _api.UpdateSense(entryId, senseId, update);
    }

    public Task SubmitUpdateSense(Guid entryId, Guid senseId, UpdateObjectInput<Sense> update)
    {
        return _api.SubmitUpdateSense(entryId, senseId, update);
    }

    public async Task<Sense> UpdateSense(Guid entryId, Sense before, Sense after, IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdateSense(entryId, before, after, api ?? this);
    }

    public Task MoveSense(Guid entryId, Guid senseId, BetweenPosition position, MoveKind kind = MoveKind.Reorder)
    {
        return _api.MoveSense(entryId, senseId, position, kind);
    }

    public Task DeleteSense(Guid entryId, Guid senseId)
    {
        return _api.DeleteSense(entryId, senseId);
    }

    public async Task AddSemanticDomainToSense(Guid senseId, SemanticDomain semanticDomain)
    {
        await validators.ValidateAndThrow(semanticDomain);
        await _api.AddSemanticDomainToSense(senseId, semanticDomain);
    }

    public Task RemoveSemanticDomainFromSense(Guid senseId, Guid semanticDomainId)
    {
        return _api.RemoveSemanticDomainFromSense(senseId, semanticDomainId);
    }

    public Task SetSensePartOfSpeech(Guid senseId, Guid? partOfSpeechId)
    {
        return _api.SetSensePartOfSpeech(senseId, partOfSpeechId);
    }

    #endregion

    #region ExampleSentence

    public async Task<ExampleSentence> CreateExampleSentence(Guid entryId,
        Guid senseId,
        ExampleSentence exampleSentence,
        BetweenPosition? between = null)
    {
        await validators.ValidateAndThrow(exampleSentence);
        return await _api.CreateExampleSentence(entryId, senseId, exampleSentence, between);
    }

    public async Task SubmitCreateExampleSentence(Guid entryId, Guid senseId, ExampleSentence exampleSentence, BetweenPosition? position = null)
    {
        await validators.ValidateAndThrow(exampleSentence);
        await _api.SubmitCreateExampleSentence(entryId, senseId, exampleSentence, position);
    }

    public Task<ExampleSentence> UpdateExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, UpdateObjectInput<ExampleSentence> update)
    {
        return _api.UpdateExampleSentence(entryId, senseId, exampleSentenceId, update);
    }

    public Task SubmitUpdateExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, UpdateObjectInput<ExampleSentence> update)
    {
        return _api.SubmitUpdateExampleSentence(entryId, senseId, exampleSentenceId, update);
    }

    public async Task<ExampleSentence> UpdateExampleSentence(Guid entryId,
        Guid senseId,
        ExampleSentence before,
        ExampleSentence after,
        IMiniLcmApi? api = null)
    {
        await validators.ValidateAndThrow(after);
        return await _api.UpdateExampleSentence(entryId, senseId, before, after, api ?? this);
    }

    public Task MoveExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId, BetweenPosition position, MoveKind kind = MoveKind.Reorder)
    {
        return _api.MoveExampleSentence(entryId, senseId, exampleSentenceId, position, kind);
    }

    public Task DeleteExampleSentence(Guid entryId, Guid senseId, Guid exampleSentenceId)
    {
        return _api.DeleteExampleSentence(entryId, senseId, exampleSentenceId);
    }

    public async Task AddTranslation(Guid entryId, Guid senseId, Guid exampleSentenceId, Translation translation)
    {
        await validators.ValidateAndThrow(translation);
        await _api.AddTranslation(entryId, senseId, exampleSentenceId, translation);
    }

    public Task RemoveTranslation(Guid entryId, Guid senseId, Guid exampleSentenceId, Guid translationId)
    {
        return _api.RemoveTranslation(entryId, senseId, exampleSentenceId, translationId);
    }

    public Task UpdateTranslation(Guid entryId, Guid senseId, Guid exampleSentenceId, Guid translationId, UpdateObjectInput<Translation> update)
    {
        return _api.UpdateTranslation(entryId, senseId, exampleSentenceId, translationId, update);
    }

    #endregion

    #region Picture

    public Task<Picture> CreatePicture(Guid entryId, Guid senseId, Picture picture, BetweenPosition? position = null)
    {
        return _api.CreatePicture(entryId, senseId, picture, position);
    }

    public async Task SubmitCreatePicture(Guid entryId, Guid senseId, Picture picture, BetweenPosition? position = null)
    {
        await _api.SubmitCreatePicture(entryId, senseId, picture, position);
    }

    public async Task<Picture> UpdatePicture(Guid entryId, Guid senseId, Guid pictureId, UpdateObjectInput<Picture> update)
    {
        await validators.ValidateAndThrow(update);
        return await _api.UpdatePicture(entryId, senseId, pictureId, update);
    }

    public async Task SubmitUpdatePicture(Guid entryId, Guid senseId, Guid pictureId, UpdateObjectInput<Picture> update)
    {
        await validators.ValidateAndThrow(update);
        await _api.SubmitUpdatePicture(entryId, senseId, pictureId, update);
    }

    public Task<Picture> UpdatePicture(Guid entryId, Guid senseId, Picture before, Picture after, IMiniLcmApi? api = null)
    {
        return _api.UpdatePicture(entryId, senseId, before, after, api ?? this);
    }

    public async Task MovePicture(Guid entryId, Guid senseId, Guid pictureId, BetweenPosition position, MoveKind kind = MoveKind.Reorder)
    {
        await _api.MovePicture(entryId, senseId, pictureId, position, kind);
    }

    public async Task SubmitMovePicture(Guid entryId, Guid senseId, Guid pictureId, BetweenPosition position, MoveKind kind = MoveKind.Reorder)
    {
        await _api.SubmitMovePicture(entryId, senseId, pictureId, position, kind);
    }

    public Task DeletePicture(Guid entryId, Guid senseId, Guid pictureId)
    {
        return _api.DeletePicture(entryId, senseId, pictureId);
    }

    #endregion

    #region Bulk Import

    // Bulk import forwards to the inner api, which preserves source data (including empty FLEx values)
    // by not routing through the validating single-entry CreateEntry.
    public Task BulkImportSemanticDomains(IAsyncEnumerable<SemanticDomain> semanticDomains)
    {
        return _api.BulkImportSemanticDomains(semanticDomains);
    }

    public Task BulkCreateEntries(IAsyncEnumerable<Entry> entries)
    {
        return _api.BulkCreateEntries(entries);
    }

    #endregion

    #region CustomView

    public Task<CustomView> CreateCustomView(CustomView customView)
    {
        return _api.CreateCustomView(customView);
    }

    public Task<CustomView> UpdateCustomView(CustomView customView)
    {
        return _api.UpdateCustomView(customView);
    }

    public Task DeleteCustomView(Guid id)
    {
        return _api.DeleteCustomView(id);
    }

    #endregion

    #region Plugin

    public async Task<Plugin> CreatePlugin(Plugin plugin)
    {
        await validators.ValidateAndThrow(plugin);
        return await _api.CreatePlugin(plugin);
    }

    public async Task<Plugin> UpdatePlugin(Plugin plugin)
    {
        await validators.ValidateAndThrow(plugin);
        return await _api.UpdatePlugin(plugin);
    }

    public Task DeletePlugin(Guid id)
    {
        return _api.DeletePlugin(id);
    }

    #endregion

    #region Comments

    public Task<CommentThread> CreateCommentThread(CommentThread thread, UserComment firstComment)
    {
        return _api.CreateCommentThread(thread, firstComment);
    }

    public Task<UserComment> AddUserComment(Guid threadId, UserComment comment)
    {
        return _api.AddUserComment(threadId, comment);
    }

    public Task<UserComment> EditUserComment(Guid commentId, string text)
    {
        return _api.EditUserComment(commentId, text);
    }

    public Task<CommentThread> SetCommentThreadStatus(Guid threadId, ThreadStatus status)
    {
        return _api.SetCommentThreadStatus(threadId, status);
    }

    public Task DeleteUserComment(Guid commentId)
    {
        return _api.DeleteUserComment(commentId);
    }

    public Task DeleteCommentThread(Guid threadId)
    {
        return _api.DeleteCommentThread(threadId);
    }

    public Task MarkCommentRead(Guid commentId)
    {
        return _api.MarkCommentRead(commentId);
    }

    public Task MarkCommentThreadUnread(Guid threadId)
    {
        return _api.MarkCommentThreadUnread(threadId);
    }

    public Task MarkCommentThreadRead(Guid threadId)
    {
        return _api.MarkCommentThreadRead(threadId);
    }

    public Task MarkAllCommentsRead()
    {
        return _api.MarkAllCommentsRead();
    }

    #endregion

    #region File Operations

    public async Task<UploadFileResponse> SaveFile(Stream stream, LcmFileMetadata metadata)
    {
        await validators.ValidateAndThrow(metadata);
        return await _api.SaveFile(stream, metadata);
    }

    public Task DeleteFile(MediaUri mediaUri)
    {
        return _api.DeleteFile(mediaUri);
    }

    #endregion

    void IDisposable.Dispose()
    {
    }
}
