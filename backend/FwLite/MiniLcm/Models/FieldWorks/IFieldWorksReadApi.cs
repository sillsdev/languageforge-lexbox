namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// FLEx lists that MiniLcm has no type or method for, for the dictionary renderer and for keeping
/// a project's data whole. IMiniLcmApi stays as it is: FwDataMiniLcmApi and the CRDT reader implement this next to it.
/// </summary>
public interface IFieldWorksReadApi
{
    /// <summary>Null when it isn't known: CRDT doesn't store these lists.</summary>
    Task<FwWritingSystems?> GetFwWritingSystems();
    /// <summary>Every variant type, nested ones included, each before the types nested under it.</summary>
    IAsyncEnumerable<FwVariantType> GetFwVariantTypes();
    /// <summary>Every lexical relation type, nested ones included, with its relations.</summary>
    IAsyncEnumerable<FwLexicalRelationType> GetLexicalRelationTypes();
    /// <summary>A list's items, each before the ones nested under it. Null when the project has no such list.</summary>
    Task<List<FwPossibility>?> GetPossibilities(FwPossibilityListKind list);
    /// <summary>The same by the list's id, for the list a custom field picks from (<see cref="CustomFieldDefinition.ListId"/>).</summary>
    Task<List<FwPossibility>?> GetPossibilities(Guid listId);
    IAsyncEnumerable<CustomFieldDefinition> GetCustomFieldDefinitions();
    /// <summary>
    /// The settings of every list the lexicon uses: FLEx's own, the ones custom fields pick from, and each reversal
    /// index's parts of speech.
    /// </summary>
    IAsyncEnumerable<FwPossibilityList> GetPossibilityLists();
    /// <summary>For every item of those lists.</summary>
    IAsyncEnumerable<FwPossibilityDetails> GetPossibilityDetails();
    /// <summary>For every part of speech, the reversal indexes' own included.</summary>
    IAsyncEnumerable<FwPartOfSpeechMorphology> GetPartOfSpeechMorphology();
    IAsyncEnumerable<FwFeature> GetFeatures();
    IAsyncEnumerable<FwFeatureType> GetFeatureTypes();
    IAsyncEnumerable<FwEnvironment> GetEnvironments();
    IAsyncEnumerable<FwReversalIndex> GetReversalIndexes();
    /// <summary>The entries of every reversal index, subentries included, in no particular order.</summary>
    IAsyncEnumerable<FwReversalEntry> GetReversalEntries();
    /// <summary>Every folder of picture files, nested ones included.</summary>
    IAsyncEnumerable<FwMediaFolder> GetMediaFolders();
    IAsyncEnumerable<FwMediaFile> GetMediaFiles();
    Task<FwLexicon?> GetLexicon();
}
