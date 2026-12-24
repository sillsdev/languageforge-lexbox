namespace MiniLcm.Models.FieldWorks;

/// <summary>
/// FLEx lists that MiniLcm has no type or method for, which the dictionary renderer needs whole. Only
/// FwDataMiniLcmApi implements it: IMiniLcmApi stays as it is until it's decided how CRDT stores these.
/// </summary>
public interface IFieldWorksReadApi
{
    /// <summary>Every variant type, nested ones included, each before the types nested under it.</summary>
    IAsyncEnumerable<FwVariantType> GetFwVariantTypes();
    /// <summary>Every lexical relation type, nested ones included, with its relations.</summary>
    IAsyncEnumerable<FwLexicalRelationType> GetLexicalRelationTypes();
    /// <summary>A list's items, each before the ones nested under it. Null when the project has no such list.</summary>
    Task<List<FwPossibility>?> GetPossibilities(FwPossibilityListKind list);
    /// <summary>The same by the list's id, for the list a custom field picks from (<see cref="CustomFieldDefinition.ListId"/>).</summary>
    Task<List<FwPossibility>?> GetPossibilities(Guid listId);
    IAsyncEnumerable<CustomFieldDefinition> GetCustomFieldDefinitions();
}
