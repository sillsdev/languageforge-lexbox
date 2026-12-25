using System.Text.Json.Serialization;
using UUIDNext;

namespace MiniLcm.Models.Lcm;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LcmFieldKind
{
    Atomic,
    Sequence,
    Collection,
}

/// <summary>Where an object is owned. The owner doesn't list the objects it owns, so moving one is a single change.</summary>
public record LcmOwner(Guid ObjectId, string Field, LcmFieldKind Kind, double Order);

/// <param name="Target">The id of the FLEx object.</param>
/// <param name="Order">Only means something in a sequence.</param>
/// <param name="Occurrence">Tells the items apart when a sequence has the same target more than once.</param>
public record LcmReference(
    Guid Target,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Order = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Occurrence = 0);

public record LcmReferences(LcmFieldKind Kind, List<LcmReference> Items);

/// <summary>
/// Any object of a FLEx project, with everything liblcm stores for it. This is how a project that liblcm opens straight
/// from CRDT keeps the data MiniLcm has no place for. FW Lite only passes it on.
/// See backend/FwLite/LcmStore/README.md.
/// </summary>
public class LcmObject : IObjectWithId<LcmObject>
{
    private static readonly Guid Namespace = new("0b7c6b0e-6c1f-4f0e-8f57-6a6f1f3d5a5e");

    public Guid Id { get; set; }
    /// <summary>The id of the FLEx object. Not this entity's id, because the MiniLcm object may be an entity with that id.</summary>
    public Guid ObjectId { get; set; }
    public string ClassName { get; set; } = "";
    /// <summary>
    /// Used instead of <see cref="DeletedAt"/>, because deleting an entity makes Harmony look through all the others for
    /// references, and liblcm says itself what to delete along with an object. It also lets an undo bring the object back.
    /// </summary>
    public bool IsDeleted { get; set; }
    public Guid? OwnerId { get; set; }
    public string? OwnerField { get; set; }
    public LcmFieldKind OwnerKind { get; set; }
    public double OwnerOrder { get; set; }
    /// <summary>The XML of the fields with one value.</summary>
    [JsonConverter(typeof(LcmTextsConverter))]
    public Dictionary<string, string> Values { get; set; } = [];
    /// <summary>The XML of the multilingual fields, by field and writing system.</summary>
    [JsonConverter(typeof(LcmAlternativesConverter))]
    public Dictionary<string, Dictionary<string, string>> Alternatives { get; set; } = [];
    public Dictionary<string, LcmReferences> References { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    [JsonIgnore]
    public LcmOwner? Owner => OwnerId is { } id ? new(id, OwnerField!, OwnerKind, OwnerOrder) : null;

    public static Guid IdFor(Guid objectId) => Uuid.NewNameBased(Namespace, objectId.ToString());

    /// <summary>
    /// None, on purpose: Harmony would look for each one, and a FLEx object usually refers to objects that are not in the
    /// change's commit. References to an object that isn't there any more are left out when liblcm reads the project.
    /// </summary>
    public Guid[] GetReferences() => [];

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
    }

    public LcmObject Copy()
    {
        return new LcmObject
        {
            Id = Id,
            ObjectId = ObjectId,
            ClassName = ClassName,
            IsDeleted = IsDeleted,
            OwnerId = OwnerId,
            OwnerField = OwnerField,
            OwnerKind = OwnerKind,
            OwnerOrder = OwnerOrder,
            Values = new(Values),
            Alternatives = Alternatives.ToDictionary(field => field.Key, field => new Dictionary<string, string>(field.Value)),
            References = References.ToDictionary(field => field.Key, field => field.Value with { Items = [.. field.Value.Items.Select(item => item with { })] }),
            DeletedAt = DeletedAt,
        };
    }
}
