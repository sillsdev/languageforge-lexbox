using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using MiniLcm.Models.Lcm;

namespace LcmCrdt.Changes;

/// <summary>
/// Finds and applies the difference between two versions of an object, down to one writing system of a text or one item of a
/// list, so two people's changes to different parts of an object are both kept. In JSON, by property:
/// <list type="bullet">
/// <item>texts in several writing systems, custom fields and <see cref="LcmDetails"/>: an object with what changed in them, null for what is gone</item>
/// <item>lists: <c>{"Set": [...], "Removed": [...]}</c></item>
/// <item>anything else: the new value, null for none</item>
/// </list>
/// </summary>
public static class FieldEdits
{
    private static readonly ConcurrentDictionary<Type, Dictionary<string, PropertyInfo>> Properties = new();

    private sealed record ListEdit<T>(List<T>? Set, List<T>? Removed);

    /// <returns>Null when they are the same.</returns>
    public static JsonElement? Diff<T>(T? before, T? after) => Diff(typeof(T), before, after);

    /// <summary>The object that <see cref="Diff{T}"/> gave <paramref name="edit"/> for, with null for before.</summary>
    public static T? Create<T>(JsonElement? edit) where T : LcmDetails => edit is { } value ? (T?)Apply(typeof(T), null, value) : null;

    /// <summary>Changes the entity's own properties. Values are replaced and not changed, because other copies can share them.</summary>
    public static void Apply(object entity, IReadOnlyDictionary<string, JsonElement> edits)
    {
        var properties = GetProperties(entity.GetType());
        foreach (var (name, edit) in edits)
        {
            // From a newer client. This is replayed after the upgrade.
            if (!properties.TryGetValue(name, out var property)) continue;
            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            property.SetValue(entity, Apply(type, property.GetValue(entity), edit));
        }
    }

    private static Dictionary<string, PropertyInfo> GetProperties(Type type) => Properties.GetOrAdd(type,
        t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p is { CanRead: true, CanWrite: true }).ToDictionary(p => p.Name));

    private static JsonElement? Diff(Type type, object? before, object? after)
    {
        if (ReferenceEquals(before, after)) return null;
        if (type == typeof(MultiString)) return DiffTexts(((MultiString?)before)?.Values, ((MultiString?)after)?.Values);
        if (type == typeof(RichMultiString)) return DiffTexts((RichMultiString?)before, (RichMultiString?)after);
        if (type == typeof(List<Guid>)) return DiffLists((List<Guid>?)before, (List<Guid>?)after, id => id);
        if (type == typeof(List<LcmReference>)) return DiffLists((List<LcmReference>?)before, (List<LcmReference>?)after, Key);
        if (type == typeof(CustomFields)) return DiffCustomFields((CustomFields?)before ?? [], (CustomFields?)after ?? []);
        if (type.IsSubclassOf(typeof(LcmDetails)))
        {
            return ToObject(GetProperties(type).Values.Select(property => (property.Name, Edit: Diff(
                Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType,
                before is null ? null : property.GetValue(before),
                after is null ? null : property.GetValue(after)))));
        }

        if (after is null) return JsonSerializer.SerializeToElement<object?>(null);
        var newValue = JsonSerializer.SerializeToElement(after, type);
        return before is not null && JsonElement.DeepEquals(JsonSerializer.SerializeToElement(before, type), newValue) ? null : newValue;
    }

    private static object? Apply(Type type, object? current, JsonElement edit)
    {
        if (edit.ValueKind == JsonValueKind.Null) return null;
        if (type == typeof(MultiString))
        {
            var texts = ApplyTexts(((MultiString?)current)?.Values, edit);
            return texts.Count == 0 ? null : new MultiString(texts);
        }
        if (type == typeof(RichMultiString))
        {
            var texts = ApplyTexts((RichMultiString?)current, edit);
            return texts.Count == 0 ? null : new RichMultiString(texts);
        }
        if (type == typeof(List<Guid>)) return ApplyList((List<Guid>?)current, edit, id => id);
        if (type == typeof(List<LcmReference>)) return ApplyList((List<LcmReference>?)current, edit, Key);
        if (type == typeof(CustomFields)) return ApplyCustomFields((CustomFields?)current, edit);
        if (type.IsSubclassOf(typeof(LcmDetails)))
        {
            var details = ((LcmDetails?)current)?.ShallowCopy() ?? Activator.CreateInstance(type)!;
            Apply(details, edit.EnumerateObject().ToDictionary(p => p.Name, p => p.Value));
            return details;
        }
        return edit.Deserialize(type);
    }

    private static JsonElement? ToObject(IEnumerable<(string Name, JsonElement? Edit)> edits)
    {
        var changed = edits.Where(edit => edit.Edit is not null).ToDictionary(edit => edit.Name, edit => edit.Edit);
        return changed.Count == 0 ? null : JsonSerializer.SerializeToElement(changed);
    }

    private static (Guid, int) Key(LcmReference reference) => (reference.Target, reference.Occurrence);

    private static JsonElement? DiffTexts<T>(IDictionary<WritingSystemId, T>? before, IDictionary<WritingSystemId, T>? after) where T : class
    {
        var edits = new Dictionary<string, T?>();
        foreach (var (ws, text) in after ?? Enumerable.Empty<KeyValuePair<WritingSystemId, T>>())
        {
            if (before is null || !before.TryGetValue(ws, out var old) || !text.Equals(old)) edits.Add(ws, text);
        }
        foreach (var ws in before?.Keys ?? Enumerable.Empty<WritingSystemId>())
        {
            if (after is null || !after.ContainsKey(ws)) edits.Add(ws, null);
        }
        return edits.Count == 0 ? null : JsonSerializer.SerializeToElement(edits);
    }

    private static Dictionary<WritingSystemId, T> ApplyTexts<T>(IDictionary<WritingSystemId, T>? current, JsonElement edit) where T : class
    {
        var texts = current is null ? new Dictionary<WritingSystemId, T>() : new Dictionary<WritingSystemId, T>(current);
        foreach (var property in edit.EnumerateObject())
        {
            if (property.Value.Deserialize<T>() is { } text) texts[property.Name] = text;
            else texts.Remove(property.Name);
        }
        return texts;
    }

    private static JsonElement? DiffLists<T, TKey>(List<T>? before, List<T>? after, Func<T, TKey> getKey) where TKey : notnull
    {
        var old = (before ?? []).ToDictionary(getKey);
        var set = (after ?? []).Where(item => !old.TryGetValue(getKey(item), out var oldItem) || !Equals(item, oldItem)).ToList();
        var removed = old.ExceptBy((after ?? []).Select(getKey), item => item.Key).Select(item => item.Value).ToList();
        if (set.Count == 0 && removed.Count == 0) return null;
        return JsonSerializer.SerializeToElement(new ListEdit<T>(set.Count == 0 ? null : set, removed.Count == 0 ? null : removed), WithoutNulls);
    }

    private static readonly JsonSerializerOptions WithoutNulls = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static List<T>? ApplyList<T, TKey>(List<T>? current, JsonElement edit, Func<T, TKey> getKey)
    {
        var change = edit.Deserialize<ListEdit<T>>()!;
        var replaced = (change.Removed ?? []).Concat(change.Set ?? []).Select(getKey).ToHashSet();
        List<T> items = [.. (current ?? []).Where(item => !replaced.Contains(getKey(item))), .. change.Set ?? []];
        return items.Count == 0 ? null : items;
    }

    private static JsonElement? DiffCustomFields(CustomFields before, CustomFields after) =>
        ToObject(after.Keys.Union(before.Keys).Select(id => (id.ToString(), after.ContainsKey(id)
            ? Diff(ValueType(id.Type), ValueOf(before, id), ValueOf(after, id))
            : JsonSerializer.SerializeToElement<object?>(null))));

    private static CustomFields? ApplyCustomFields(CustomFields? current, JsonElement edit)
    {
        var fields = new CustomFields();
        foreach (var (id, value) in current ?? []) fields[id] = value;
        foreach (var property in edit.EnumerateObject())
        {
            var id = CustomFieldId.Parse(property.Name);
            var value = Apply(ValueType(id.Type), ValueOf(fields, id), property.Value);
            // Also when it gets another value, because the old key can have another type
            fields.Remove(id);
            if (value is not null) fields[id] = ToCustomFieldValue(value);
        }
        return fields.Count == 0 ? null : fields;
    }

    /// <summary>None if it has a value of another type. A field that is deleted and added again can have another type.</summary>
    private static object? ValueOf(CustomFields fields, CustomFieldId id) =>
        fields.TryGetValue(id, out var value) && ValueType(id.Type).IsInstanceOfType(value.Value) ? value.Value : null;

    private static Type ValueType(CustomFieldType type) => type switch
    {
        CustomFieldType.SingleLineString => typeof(RichString),
        CustomFieldType.SingleLineMultiString => typeof(MultiString),
        CustomFieldType.SingleLineRichMultiString => typeof(RichMultiString),
        CustomFieldType.Number => typeof(decimal),
        CustomFieldType.Date => typeof(CustomFieldDate),
        CustomFieldType.SingleItemReference => typeof(Guid),
        CustomFieldType.MultiItemReference => typeof(Guid[]),
        _ => throw new NotSupportedException($"Custom field type {type} has no value type"),
    };

    private static CustomFieldValue ToCustomFieldValue(object value) => value switch
    {
        RichString text => new(text),
        MultiString texts => new(texts),
        RichMultiString texts => new(texts),
        decimal number => new(number),
        CustomFieldDate date => new(date),
        Guid id => new(id),
        Guid[] ids => new(ids),
        _ => throw new NotSupportedException($"{value.GetType().Name} can't be the value of a custom field"),
    };
}
