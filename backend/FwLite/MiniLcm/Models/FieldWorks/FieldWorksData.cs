using System.Text.Json;
using System.Text.Json.Nodes;
using UUIDNext;

namespace MiniLcm.Models.FieldWorks;

public enum FieldWorksDataType
{
    Entry,
    Sense,
    ExampleSentence,
    Picture,
    PartOfSpeech,
    SemanticDomain,
    ComplexFormType,
    VariantType,
    LexicalRelationType,
    LexicalRelation,
    Possibility,
    PossibilityList,
    CustomFieldDefinition,
    PossibilityListSettings,
    PossibilityDetails,
    PartOfSpeechMorphology,
    Feature,
    FeatureType,
    Environment,
    ReversalIndex,
    ReversalEntry,
    MediaFolder,
    MediaFile,
    Lexicon,
}

/// <summary>
/// How CRDT stores the FLEx data of one object that MiniLcm's own types don't have: what FwSense adds to Sense, or a
/// whole FwVariantType. It is a separate entity so the MiniLcm types' CRDT format stays as it is.
/// </summary>
public class FieldWorksData : IObjectWithId<FieldWorksData>
{
    private static readonly Guid Namespace = new("5d0f7f0e-3f0b-4c3d-9c55-0b0c8a1f6b1d");

    public Guid Id { get; set; }
    /// <summary>A <see cref="FieldWorksDataType"/>, or one that only a later version knows: reading must not fail on it, or sync would stop.</summary>
    public string Type { get; set; } = "";
    /// <summary>The id of the FLEx object. Not this entity's id, because the MiniLcm object may be an entity with that id.</summary>
    public Guid ObjectId { get; set; }
    /// <summary>The entity this data is deleted with.</summary>
    public Guid? OwnerId { get; set; }
    /// <summary>The object's place in its FLEx list, for the types whose data doesn't say.</summary>
    public int Index { get; set; }
    /// <summary>The Fw class's properties. One that has its default value is left out.</summary>
    public Dictionary<string, JsonElement> Data { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    public static Guid IdFor(FieldWorksDataType type, Guid objectId) => Uuid.NewNameBased(Namespace, $"{type}/{objectId}");

    /// <summary>The owner and every id in the data. Some of those aren't entities, which does no harm.</summary>
    public Guid[] GetReferences()
    {
        var ids = new HashSet<Guid>();
        if (OwnerId is { } ownerId) ids.Add(ownerId);
        foreach (var value in Data.Values) AddIds(value, ids);
        return [.. ids];
    }

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
        if (id == OwnerId || id == ObjectId)
        {
            DeletedAt = time;
            return;
        }
        foreach (var (name, value) in Data.ToArray())
        {
            if (IsId(value, id) || IsObject(JsonSerializer.SerializeToNode(value), id)) Data.Remove(name);
            else if (Contains(value, id)) Data[name] = Without(value, id);
        }
    }

    public FieldWorksData Copy()
    {
        return new FieldWorksData
        {
            Id = Id,
            Type = Type,
            ObjectId = ObjectId,
            OwnerId = OwnerId,
            Index = Index,
            Data = new(Data), // a JsonElement can't change
            DeletedAt = DeletedAt,
        };
    }

    private static bool IsId(JsonElement value, Guid id) =>
        value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var found) && found == id;

    private static bool Contains(JsonElement value, Guid id)
    {
        var ids = new HashSet<Guid>();
        AddIds(value, ids);
        return ids.Contains(id);
    }

    private static void AddIds(JsonElement value, HashSet<Guid> ids)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String when value.TryGetGuid(out var id):
                ids.Add(id);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray()) AddIds(item, ids);
                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject()) AddIds(property.Value, ids);
                break;
        }
    }

    private static JsonElement Without(JsonElement value, Guid id)
    {
        var node = JsonSerializer.SerializeToNode(value);
        Remove(node, id);
        return JsonSerializer.SerializeToElement(node);
    }

    private static void Remove(JsonNode? node, Guid id)
    {
        switch (node)
        {
            case JsonArray array:
                for (var i = array.Count - 1; i >= 0; i--)
                {
                    if (IsId(array[i], id) || IsObject(array[i], id)) array.RemoveAt(i);
                    else Remove(array[i], id);
                }
                break;
            case JsonObject obj:
                foreach (var (name, child) in obj.ToArray())
                {
                    if (IsId(child, id) || IsObject(child, id)) obj.Remove(name);
                    else Remove(child, id);
                }
                break;
        }
    }

    /// <summary>Whether it is the data of the object with the id, and not something that refers to it.</summary>
    private static bool IsObject(JsonNode? node, Guid id) => node is JsonObject obj && IsId(obj["Id"], id);

    private static bool IsId(JsonNode? node, Guid id) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String
        && Guid.TryParseExact(value.GetValue<string>(), "D", out var found) && found == id;
}
