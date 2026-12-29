using LcmCrdt.Changes;
using LcmCrdt.Harmony;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models.FieldWorks;
using SIL.Harmony.Changes;

namespace LcmCrdt.FieldWorks;

/// <summary>
/// Copies the FLEx data MiniLcm has no place for into the open CRDT project, and reads it back.
/// The import and the FieldWorks sync call it last. See MiniLcm/Models/FieldWorks/README.md.
/// </summary>
public class FieldWorksDataService(
    IDbContextFactory<LcmCrdtDbContext> dbContextFactory,
    HarmonyChangeWriter harmonyChangeWriter,
    IMiniLcmApi crdtApi)
{
    /// <summary>
    /// Makes the stored data the same as the source's. The MiniLcm part must have been imported or synced first.
    /// </summary>
    /// <returns>The number of changes made.</returns>
    public async Task<int> CopyFrom<TSource>(TSource source) where TSource : IMiniLcmReadApi, IFieldWorksReadApi =>
        await Store(await ReadFrom(source));

    /// <summary>The two halves of <see cref="CopyFrom"/>, for when the source can't stay open until the MiniLcm part is done.</summary>
    public async Task<int> Store(IReadOnlyDictionary<Guid, FieldWorksData> wanted)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var stored = await db.FieldWorksData.ToDictionaryAsync(data => data.Id);

        var changes = new List<IChange>();
        foreach (var data in wanted.Values)
        {
            if (!stored.TryGetValue(data.Id, out var before)) changes.Add(new CreateFieldWorksDataChange(data));
            else if (EditFieldWorksDataChange.Diff(before, data) is { } edit) changes.Add(edit);
        }
        changes.AddRange(stored.Keys.Except(wanted.Keys).Select(id => new DeleteChange<FieldWorksData>(id)));
        // Harmony keeps everything of one call in memory. What is written when this fails halfway stays, and the next copy adds the rest.
        foreach (var batch in changes.Chunk(1000)) await harmonyChangeWriter.AddChanges(batch);
        return changes.Count;
    }

    /// <summary>The CRDT project's data as the FLEx API's own classes (FwEntry, FwSense, ...).</summary>
    public FieldWorksCrdtReadApi OpenReader() => new(crdtApi, dbContextFactory);

    /// <inheritdoc cref="Store"/>
    public static async Task<IReadOnlyDictionary<Guid, FieldWorksData>> ReadFrom<TSource>(TSource source)
        where TSource : IMiniLcmReadApi, IFieldWorksReadApi
    {
        var serializer = new FieldWorksDataSerializer();
        var result = new Dictionary<Guid, FieldWorksData>();

        void Add<T>(FieldWorksDataType type, Guid objectId, T value, Guid? ownerId = null, int index = 0) where T : class
        {
            var data = serializer.Write(value);
            // Without data there's nothing to store, unless the object exists only here.
            if (data.Count == 0 && index == 0 && ownerId is not null) return;
            var id = FieldWorksData.IdFor(type, objectId);
            result[id] = new FieldWorksData { Id = id, Type = type.ToString(), ObjectId = objectId, OwnerId = ownerId, Index = index, Data = data };
        }

        // What a list item's details are deleted with: the item's entity, or its own data when CRDT has no entity for it.
        var itemOwners = new Dictionary<Guid, Guid>();

        void AddItem<T>(FieldWorksDataType type, Guid id, T item, int index = 0) where T : class
        {
            Add(type, id, item, index: index);
            itemOwners[id] = FieldWorksData.IdFor(type, id);
        }

        void AddEntityItem<T>(FieldWorksDataType type, Guid id, T item, int index = 0) where T : class
        {
            Add(type, id, item, id, index);
            itemOwners[id] = id;
        }

        void AddList(Guid listId, List<FwPossibility> items)
        {
            Add(FieldWorksDataType.PossibilityList, listId, new StoredPossibilityList { ItemIds = [.. items.Select(i => i.Id)] });
            foreach (var item in items) AddItem(FieldWorksDataType.Possibility, item.Id, item);
        }

        await foreach (var pos in source.GetPartsOfSpeech())
            AddEntityItem(FieldWorksDataType.PartOfSpeech, pos.Id, (FwPartOfSpeech)pos);
        await foreach (var domain in source.GetSemanticDomains())
            AddEntityItem(FieldWorksDataType.SemanticDomain, domain.Id, (FwSemanticDomain)domain);
        await foreach (var morphType in source.GetMorphTypes()) itemOwners[morphType.Id] = morphType.Id;
        await foreach (var publication in source.GetPublications()) itemOwners[publication.Id] = publication.Id;
        var index = 0;
        await foreach (var type in source.GetComplexFormTypes())
            AddEntityItem(FieldWorksDataType.ComplexFormType, type.Id, (FwComplexFormType)type, index++);
        index = 0;
        await foreach (var type in source.GetFwVariantTypes())
            AddItem(FieldWorksDataType.VariantType, type.Id, type, index++);
        index = 0;
        await foreach (var type in source.GetLexicalRelationTypes())
        {
            AddItem(FieldWorksDataType.LexicalRelationType, type.Id, type, index++);
            var typeDataId = FieldWorksData.IdFor(FieldWorksDataType.LexicalRelationType, type.Id);
            foreach (var relation in type.Relations)
                Add(FieldWorksDataType.LexicalRelation, relation.Id, relation, typeDataId);
        }
        foreach (var kind in Enum.GetValues<FwPossibilityListKind>())
        {
            if (await source.GetPossibilities(kind) is { } items) AddList(StoredPossibilityList.IdFor(kind), items);
        }
        index = 0;
        await foreach (var definition in source.GetCustomFieldDefinitions())
        {
            Add(FieldWorksDataType.CustomFieldDefinition, definition.Id.Id, definition, index: index++);
            if (definition.ListId is { } listId && await source.GetPossibilities(listId) is { } items) AddList(listId, items);
        }

        await foreach (var reversalIndex in source.GetReversalIndexes())
        {
            Add(FieldWorksDataType.ReversalIndex, reversalIndex.Id, reversalIndex);
            if (reversalIndex.PartsOfSpeechListId is { } listId && await source.GetPossibilities(listId) is { } items) AddList(listId, items);
        }
        await foreach (var entry in source.GetReversalEntries())
        {
            var ownerId = entry.ParentId is { } parentId
                ? FieldWorksData.IdFor(FieldWorksDataType.ReversalEntry, parentId)
                : FieldWorksData.IdFor(FieldWorksDataType.ReversalIndex, entry.ReversalIndexId);
            Add(FieldWorksDataType.ReversalEntry, entry.Id, entry, ownerId);
        }

        // After every list: these belong to the lists' items.
        index = 0;
        await foreach (var list in source.GetPossibilityLists())
            Add(FieldWorksDataType.PossibilityListSettings, list.Id, list, index: index++);
        await foreach (var details in source.GetPossibilityDetails())
            Add(FieldWorksDataType.PossibilityDetails, details.Id, details, Owner(details.Id));
        await foreach (var morphology in source.GetPartOfSpeechMorphology())
            Add(FieldWorksDataType.PartOfSpeechMorphology, morphology.Id, morphology, Owner(morphology.Id));

        await foreach (var feature in source.GetFeatures()) Add(FieldWorksDataType.Feature, feature.Id, feature);
        await foreach (var type in source.GetFeatureTypes()) Add(FieldWorksDataType.FeatureType, type.Id, type);
        index = 0;
        await foreach (var environment in source.GetEnvironments())
            Add(FieldWorksDataType.Environment, environment.Id, environment, index: index++);

        await foreach (var folder in source.GetMediaFolders()) Add(FieldWorksDataType.MediaFolder, folder.Id, folder);
        await foreach (var file in source.GetMediaFiles())
            Add(FieldWorksDataType.MediaFile, file.Id, file, FieldWorksData.IdFor(FieldWorksDataType.MediaFolder, file.FolderId));
        if (await source.GetLexicon() is { } lexicon) Add(FieldWorksDataType.Lexicon, lexicon.Id, lexicon);

        await foreach (var entry in source.GetAllEntries())
        {
            Add(FieldWorksDataType.Entry, entry.Id, (FwEntry)entry, entry.Id);
            foreach (var sense in entry.Senses)
            {
                Add(FieldWorksDataType.Sense, sense.Id, (FwSense)sense, sense.Id);
                foreach (var example in sense.ExampleSentences)
                    Add(FieldWorksDataType.ExampleSentence, example.Id, (FwExampleSentence)example, example.Id);
                // A picture isn't an entity of its own.
                foreach (var picture in sense.Pictures)
                    Add(FieldWorksDataType.Picture, picture.Id, (FwPicture)picture, sense.Id);
            }
        }
        return result;

        Guid? Owner(Guid itemId) => itemOwners.TryGetValue(itemId, out var ownerId) ? ownerId : null;
    }
}

/// <summary>A FLEx list. Its items are stored one by one, because a custom field can pick from one of FLEx's own lists.</summary>
internal sealed record StoredPossibilityList
{
    public Guid[] ItemIds { get; init; } = [];

    /// <summary>FLEx's own lists don't have the same ids in every project, so they get one from their kind.</summary>
    public static Guid IdFor(FwPossibilityListKind kind) =>
        FieldWorksData.IdFor(FieldWorksDataType.PossibilityList, new Guid((int)kind + 1, 0, 0, new byte[8]));
}
