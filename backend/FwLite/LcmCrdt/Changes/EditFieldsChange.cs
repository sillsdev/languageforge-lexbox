using System.Text.Json;
using System.Text.Json.Serialization;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

/// <summary>Changes parts of an entity that FW Lite itself doesn't edit. See <see cref="FieldEdits"/> for what is in it.</summary>
public class EditFieldsChange<T> : EditChange<T>, IPolyType where T : class
{
    public static string TypeName => "editFields:" + typeof(T).Name;

    [JsonConstructor]
    public EditFieldsChange(Guid entityId, Dictionary<string, JsonElement> fields) : base(entityId)
    {
        Fields = fields;
    }

    /// <summary>
    /// By the name of the property. As JSON and not as typed values, so a client also passes on fields it doesn't know.
    /// </summary>
    public Dictionary<string, JsonElement> Fields { get; init; }

    public override ValueTask ApplyChange(T entity, IChangeContext context)
    {
        FieldEdits.Apply(entity, Fields);
        return ValueTask.CompletedTask;
    }
}
