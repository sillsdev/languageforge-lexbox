using Microsoft.EntityFrameworkCore;
using MiniLcm.Models.FieldWorks;

namespace LcmCrdt.FieldWorks;

/// <summary>
/// Reads a CRDT project the way FwDataMiniLcmApi reads a FLEx one: its objects are the Fw classes, put together from the
/// MiniLcm entities and the stored <see cref="FieldWorksData"/>. An object without stored data, such as an entry made in
/// FW Lite, has the defaults.
/// </summary>
public sealed partial class FieldWorksCrdtReadApi(IMiniLcmReadApi api, IDbContextFactory<LcmCrdtDbContext> dbContextFactory)
    : IMiniLcmReadApi, IFieldWorksReadApi
{
    [BeaKona.AutoInterface(IncludeBaseInterfaces = true, MemberMatch = BeaKona.MemberMatchTypes.Any)]
    private readonly IMiniLcmReadApi _api = api;

    private readonly FieldWorksDataSerializer _serializer = new();

    public Task<FwWritingSystems?> GetFwWritingSystems() => Task.FromResult<FwWritingSystems?>(null);

    public async IAsyncEnumerable<PartOfSpeech> GetPartsOfSpeech()
    {
        var stored = await StoredByObjectId(FieldWorksDataType.PartOfSpeech);
        await foreach (var pos in _api.GetPartsOfSpeech())
            yield return _serializer.Extend<FwPartOfSpeech, PartOfSpeech>(pos, stored.GetValueOrDefault(pos.Id));
    }

    public async IAsyncEnumerable<SemanticDomain> GetSemanticDomains()
    {
        var stored = await StoredByObjectId(FieldWorksDataType.SemanticDomain);
        await foreach (var domain in _api.GetSemanticDomains())
            yield return _serializer.Extend<FwSemanticDomain, SemanticDomain>(domain, stored.GetValueOrDefault(domain.Id));
    }

    public async IAsyncEnumerable<ComplexFormType> GetComplexFormTypes()
    {
        var stored = await StoredByObjectId(FieldWorksDataType.ComplexFormType);
        var types = await _api.GetComplexFormTypes().ToListAsync();
        foreach (var type in types.OrderBy(t => stored.GetValueOrDefault(t.Id)?.Index ?? int.MaxValue))
            yield return _serializer.Extend<FwComplexFormType, ComplexFormType>(type, stored.GetValueOrDefault(type.Id));
    }

    public async Task<PartOfSpeech?> GetPartOfSpeech(Guid id) =>
        await _api.GetPartOfSpeech(id) is { } pos
            ? _serializer.Extend<FwPartOfSpeech, PartOfSpeech>(pos, await StoredFor(FieldWorksDataType.PartOfSpeech, id)) : null;

    public async Task<SemanticDomain?> GetSemanticDomain(Guid id) =>
        await _api.GetSemanticDomain(id) is { } domain
            ? _serializer.Extend<FwSemanticDomain, SemanticDomain>(domain, await StoredFor(FieldWorksDataType.SemanticDomain, id)) : null;

    public async Task<ComplexFormType?> GetComplexFormType(Guid id) =>
        await _api.GetComplexFormType(id) is { } type
            ? _serializer.Extend<FwComplexFormType, ComplexFormType>(type, await StoredFor(FieldWorksDataType.ComplexFormType, id)) : null;

    public IAsyncEnumerable<Entry> GetEntries(QueryOptions? options = null) => Extend(_api.GetEntries(options));

    public IAsyncEnumerable<Entry> SearchEntries(string query, QueryOptions? options = null) => Extend(_api.SearchEntries(query, options));

    public async Task<Entry?> GetEntry(Guid id) =>
        await _api.GetEntry(id) is { } entry ? (await Extend([entry]))[0] : null;

    public async Task<Sense?> GetSense(Guid id) => await Extend(await _api.GetSense(id));

    public async Task<Sense?> GetSense(Guid entryId, Guid id) => await Extend(await _api.GetSense(entryId, id));

    public async Task<ExampleSentence?> GetExampleSentence(Guid entryId, Guid senseId, Guid id) =>
        (await GetSense(entryId, senseId))?.ExampleSentences.SingleOrDefault(example => example.Id == id);

    public async Task<Picture?> GetPicture(Guid entryId, Guid senseId, Guid id) =>
        (await GetSense(entryId, senseId))?.Pictures.SingleOrDefault(picture => picture.Id == id);

    public IAsyncEnumerable<FwVariantType> GetFwVariantTypes() => ReadAll<FwVariantType>(FieldWorksDataType.VariantType);

    public async IAsyncEnumerable<FwLexicalRelationType> GetLexicalRelationTypes()
    {
        var relations = (await Stored(FieldWorksDataType.LexicalRelation)).ToLookup(data => data.OwnerId);
        foreach (var data in await Stored(FieldWorksDataType.LexicalRelationType))
        {
            yield return _serializer.Read<FwLexicalRelationType>(data.Data) with
            {
                Relations = [.. relations[data.Id].Select(relation => _serializer.Read<FwLexicalRelation>(relation.Data))]
            };
        }
    }

    public Task<List<FwPossibility>?> GetPossibilities(FwPossibilityListKind list) => GetPossibilities(StoredPossibilityList.IdFor(list));

    public async Task<List<FwPossibility>?> GetPossibilities(Guid listId)
    {
        if (await StoredFor(FieldWorksDataType.PossibilityList, listId) is not { } list) return null;
        var items = await StoredByObjectId(FieldWorksDataType.Possibility);
        return [.. _serializer.Read<StoredPossibilityList>(list.Data).ItemIds
            .Where(items.ContainsKey).Select(id => _serializer.Read<FwPossibility>(items[id].Data))];
    }

    public IAsyncEnumerable<CustomFieldDefinition> GetCustomFieldDefinitions() => ReadAll<CustomFieldDefinition>(FieldWorksDataType.CustomFieldDefinition);
    public IAsyncEnumerable<FwPossibilityList> GetPossibilityLists() => ReadAll<FwPossibilityList>(FieldWorksDataType.PossibilityListSettings);
    public IAsyncEnumerable<FwPossibilityDetails> GetPossibilityDetails() => ReadAll<FwPossibilityDetails>(FieldWorksDataType.PossibilityDetails);
    public IAsyncEnumerable<FwPartOfSpeechMorphology> GetPartOfSpeechMorphology() => ReadAll<FwPartOfSpeechMorphology>(FieldWorksDataType.PartOfSpeechMorphology);
    public IAsyncEnumerable<FwFeature> GetFeatures() => ReadAll<FwFeature>(FieldWorksDataType.Feature);
    public IAsyncEnumerable<FwFeatureType> GetFeatureTypes() => ReadAll<FwFeatureType>(FieldWorksDataType.FeatureType);
    public IAsyncEnumerable<FwEnvironment> GetEnvironments() => ReadAll<FwEnvironment>(FieldWorksDataType.Environment);
    public IAsyncEnumerable<FwReversalIndex> GetReversalIndexes() => ReadAll<FwReversalIndex>(FieldWorksDataType.ReversalIndex);
    public IAsyncEnumerable<FwReversalEntry> GetReversalEntries() => ReadAll<FwReversalEntry>(FieldWorksDataType.ReversalEntry);
    public IAsyncEnumerable<FwMediaFolder> GetMediaFolders() => ReadAll<FwMediaFolder>(FieldWorksDataType.MediaFolder);
    public IAsyncEnumerable<FwMediaFile> GetMediaFiles() => ReadAll<FwMediaFile>(FieldWorksDataType.MediaFile);
    public async Task<FwLexicon?> GetLexicon() => await ReadAll<FwLexicon>(FieldWorksDataType.Lexicon).FirstOrDefaultAsync();

    private async IAsyncEnumerable<T> ReadAll<T>(FieldWorksDataType type) where T : class
    {
        foreach (var data in await Stored(type)) yield return _serializer.Read<T>(data.Data);
    }

    private async IAsyncEnumerable<Entry> Extend(IAsyncEnumerable<Entry> entries)
    {
        await foreach (var chunk in entries.Chunk(500))
        {
            foreach (var entry in await Extend(chunk)) yield return entry;
        }
    }

    private async Task<Entry[]> Extend(Entry[] entries)
    {
        var stored = await LoadFor(entries.SelectMany(entry => entry.Senses), entries.Select(entry => entry.Id));
        return [.. entries.Select(entry =>
        {
            var extended = Extend<FwEntry, Entry>(FieldWorksDataType.Entry, entry.Id, entry, stored);
            extended.Senses = [.. entry.Senses.Select(sense => ExtendSense(sense, stored))];
            return extended;
        })];
    }

    private async Task<Sense?> Extend(Sense? sense) => sense is null ? null : ExtendSense(sense, await LoadFor([sense], []));

    private Sense ExtendSense(Sense sense, Dictionary<Guid, FieldWorksData> stored)
    {
        var extended = Extend<FwSense, Sense>(FieldWorksDataType.Sense, sense.Id, sense, stored);
        extended.ExampleSentences = [.. sense.ExampleSentences.Select(example =>
            Extend<FwExampleSentence, ExampleSentence>(FieldWorksDataType.ExampleSentence, example.Id, example, stored))];
        extended.Pictures = [.. sense.Pictures.Select(picture =>
            Extend<FwPicture, Picture>(FieldWorksDataType.Picture, picture.Id, picture, stored))];
        return extended;
    }

    private T Extend<T, TBase>(FieldWorksDataType type, Guid id, TBase miniLcm, Dictionary<Guid, FieldWorksData> stored)
        where T : class, TBase where TBase : class =>
        _serializer.Extend<T, TBase>(miniLcm, stored.GetValueOrDefault(FieldWorksData.IdFor(type, id)));

    private async Task<Dictionary<Guid, FieldWorksData>> LoadFor(IEnumerable<Sense> senses, IEnumerable<Guid> entryIds)
    {
        await LoadReferences();
        var ids = entryIds.Select(id => FieldWorksData.IdFor(FieldWorksDataType.Entry, id)).ToList();
        foreach (var sense in senses)
        {
            ids.Add(FieldWorksData.IdFor(FieldWorksDataType.Sense, sense.Id));
            ids.AddRange(sense.ExampleSentences.Select(example => FieldWorksData.IdFor(FieldWorksDataType.ExampleSentence, example.Id)));
            ids.AddRange(sense.Pictures.Select(picture => FieldWorksData.IdFor(FieldWorksDataType.Picture, picture.Id)));
        }
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return await db.FieldWorksData.Where(data => ids.Contains(data.Id)).ToDictionaryAsync(data => data.Id);
    }

    /// <summary>What entries and senses refer to by id: publications, list items, and the affix slots parts of speech own.</summary>
    private async Task LoadReferences()
    {
        _serializer.Publications = await _api.GetPublications().ToDictionaryAsync(publication => publication.Id);
        var slots = (await Stored(FieldWorksDataType.PartOfSpeech))
            .SelectMany(data => _serializer.Read<FwPartOfSpeech>(data.Data).AffixSlots);
        _serializer.Possibilities = (await Stored(FieldWorksDataType.Possibility))
            .Select(data => _serializer.Read<FwPossibility>(data.Data)).Concat(slots).ToDictionary(item => item.Id);
    }

    private async Task<List<FieldWorksData>> Stored(FieldWorksDataType type)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var typeName = type.ToString();
        return await db.FieldWorksData.Where(data => data.Type == typeName).OrderBy(data => data.Index).ThenBy(data => data.Id).ToListAsync();
    }

    private async Task<Dictionary<Guid, FieldWorksData>> StoredByObjectId(FieldWorksDataType type) =>
        (await Stored(type)).ToDictionary(data => data.ObjectId);

    private async Task<FieldWorksData?> StoredFor(FieldWorksDataType type, Guid objectId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var id = FieldWorksData.IdFor(type, objectId);
        return await db.FieldWorksData.SingleOrDefaultAsync(data => data.Id == id);
    }
}
