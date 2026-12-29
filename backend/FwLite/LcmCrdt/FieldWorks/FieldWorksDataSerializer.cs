using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using MiniLcm.Models.FieldWorks;

namespace LcmCrdt.FieldWorks;

/// <summary>
/// Turns Fw objects into <see cref="FieldWorksData.Data"/> and back. A Fw subclass of a MiniLcm type is written without
/// the properties MiniLcm has, since those are stored already. Publications and list items an object refers to are
/// written as ids; reading looks them up in <see cref="Publications"/> and <see cref="Possibilities"/> and drops the
/// ones that are gone.
/// </summary>
public sealed class FieldWorksDataSerializer
{
    private readonly Dictionary<Type, JsonSerializerOptions> _options = [];
    public Dictionary<Guid, Publication> Publications { get; set; } = [];
    public Dictionary<Guid, FwPossibility> Possibilities { get; set; } = [];

    public Dictionary<string, JsonElement> Write<T>(T value) where T : class =>
        JsonSerializer.SerializeToElement(value, OptionsFor(typeof(T))).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());

    public T Read<T>(Dictionary<string, JsonElement> data) where T : class =>
        JsonSerializer.SerializeToElement(data).Deserialize<T>(OptionsFor(typeof(T)))!;

    /// <summary>The MiniLcm object as its Fw subclass, with what's stored for it.</summary>
    public T Extend<T, TBase>(TBase miniLcm, FieldWorksData? stored) where T : class, TBase where TBase : class
    {
        var result = Read<T>(stored?.Data ?? []);
        foreach (var property in typeof(TBase).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property is { CanRead: true, SetMethod.IsPublic: true }) property.SetValue(result, property.GetValue(miniLcm));
        }
        return result;
    }

    private JsonSerializerOptions OptionsFor(Type root)
    {
        if (_options.TryGetValue(root, out var options)) return options;
        options = new JsonSerializerOptions
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { info => Trim(info, root) } }
        };
        // These two own the possibilities; everything else refers to them.
        if (root != typeof(FwPossibility) && root != typeof(FwPartOfSpeech))
            AddReferences(options, () => Possibilities, p => p.Id);
        AddReferences(options, () => Publications, p => p.Id);
        return _options[root] = options;
    }

    private static void AddReferences<T>(JsonSerializerOptions options, Func<Dictionary<Guid, T>> lookup, Func<T, Guid> id) where T : class
    {
        options.Converters.Add(new ReferenceConverter<T>(lookup, id));
        options.Converters.Add(new ReferenceListConverter<T>(lookup, id));
    }

    private static void Trim(JsonTypeInfo info, Type root)
    {
        if (info.Kind != JsonTypeInfoKind.Object) return;
        // MiniLcm has a VariantType too, but CRDT doesn't store those.
        var baseIsStored = root.BaseType?.Namespace == typeof(Entry).Namespace && root != typeof(FwVariantType);
        for (var i = info.Properties.Count - 1; i >= 0; i--)
        {
            var property = info.Properties[i];
            var isBaseProperty = baseIsStored && (property.AttributeProvider as MemberInfo)?.DeclaringType != root;
            // Each relation is stored by itself.
            var isRelations = root == typeof(FwLexicalRelationType) && property.Name == nameof(FwLexicalRelationType.Relations);
            if (info.Type == root && (isBaseProperty || isRelations))
                info.Properties.RemoveAt(i);
            // The default of a nullable property is null: a 0 in it is data.
            else if (!property.IsRequired && Nullable.GetUnderlyingType(property.PropertyType) is not null)
                property.ShouldSerialize = (_, value) => value is not null;
            else if (!property.IsRequired)
            {
                var defaultValue = property.AssociatedParameter is { HasDefaultValue: true } parameter ? parameter.DefaultValue : null;
                // Reading gives a left out property the default of its constructor parameter.
                property.ShouldSerialize = defaultValue is null || IsDefault(defaultValue)
                    ? (_, value) => !IsDefault(value)
                    : (_, value) => !defaultValue.Equals(value);
            }
            // The object that a required id refers to can be deleted, which takes the id out of the data.
            if (property.IsRequired && property.PropertyType == typeof(Guid))
            {
                property.ShouldSerialize = (_, _) => true;
                property.IsRequired = false;
            }
        }
    }

    private static bool IsDefault(object? value) => value switch
    {
        null => true,
        string text => text.Length == 0,
        ICollection collection => collection.Count == 0,
        ValueType => value.Equals(Activator.CreateInstance(value.GetType())),
        _ => false,
    };

    private sealed class ReferenceConverter<T>(Func<Dictionary<Guid, T>> lookup, Func<T, Guid> id) : JsonConverter<T> where T : class
    {
        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            lookup().GetValueOrDefault(reader.GetGuid());

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(id(value));
    }

    private sealed class ReferenceListConverter<T>(Func<Dictionary<Guid, T>> lookup, Func<T, Guid> id) : JsonConverter<List<T>> where T : class
    {
        public override List<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var ids = JsonSerializer.Deserialize<Guid[]>(ref reader, options) ?? [];
            return [.. ids.Select(i => lookup().GetValueOrDefault(i)).OfType<T>()];
        }

        public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var item in value) writer.WriteStringValue(id(item));
            writer.WriteEndArray();
        }
    }
}
