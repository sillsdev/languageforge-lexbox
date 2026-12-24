using LcmCrdt.Changes;
using LcmCrdt.Harmony;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models.FieldWorks;
using SIL.Harmony.Changes;

namespace LcmCrdt.FieldWorks;

/// <summary>
/// Copies the FLEx data MiniLcm has no place for into the open CRDT project, and reads it back.
/// Not part of the FieldWorks sync: only tests use it so far. See MiniLcm/Models/FieldWorks/README.md.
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
    public async Task<int> CopyFrom<TSource>(TSource source) where TSource : IMiniLcmReadApi, IFieldWorksReadApi
    {
        var wanted = await ReadSource(source);
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var stored = await db.FieldWorksData.ToDictionaryAsync(data => data.Id);

        var changes = new List<IChange>();
        foreach (var data in wanted.Values)
        {
            if (!stored.TryGetValue(data.Id, out var before)) changes.Add(new CreateFieldWorksDataChange(data));
            else if (EditFieldWorksDataChange.Diff(before, data) is { } edit) changes.Add(edit);
        }
        changes.AddRange(stored.Keys.Except(wanted.Keys).Select(id => new DeleteChange<FieldWorksData>(id)));
        if (changes.Count > 0) await harmonyChangeWriter.AddChanges(changes);
        return changes.Count;
    }

    /// <summary>The CRDT project's data as the FLEx API's own classes (FwEntry, FwSense, ...).</summary>
    public FieldWorksCrdtReadApi OpenReader() => new(crdtApi, dbContextFactory);

    private static async Task<Dictionary<Guid, FieldWorksData>> ReadSource<TSource>(TSource source)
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
            result[id] = new FieldWorksData { Id = id, Type = type, ObjectId = objectId, OwnerId = ownerId, Index = index, Data = data };
        }

        void AddList(Guid listId, List<FwPossibility> items)
        {
            Add(FieldWorksDataType.PossibilityList, listId, new StoredPossibilityList { ItemIds = [.. items.Select(i => i.Id)] });
            foreach (var item in items) Add(FieldWorksDataType.Possibility, item.Id, item);
        }

        await foreach (var pos in source.GetPartsOfSpeech())
            Add(FieldWorksDataType.PartOfSpeech, pos.Id, (FwPartOfSpeech)pos, pos.Id);
        await foreach (var domain in source.GetSemanticDomains())
            Add(FieldWorksDataType.SemanticDomain, domain.Id, (FwSemanticDomain)domain, domain.Id);
        var index = 0;
        await foreach (var type in source.GetComplexFormTypes())
            Add(FieldWorksDataType.ComplexFormType, type.Id, (FwComplexFormType)type, type.Id, index++);
        index = 0;
        await foreach (var type in source.GetFwVariantTypes())
            Add(FieldWorksDataType.VariantType, type.Id, type, index: index++);
        index = 0;
        await foreach (var type in source.GetLexicalRelationTypes())
        {
            Add(FieldWorksDataType.LexicalRelationType, type.Id, type, index: index++);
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
