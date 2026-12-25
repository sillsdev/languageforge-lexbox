using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using UUIDNext;

namespace MiniLcm.Models;

// Design: https://github.com/sillsdev/languageforge-lexbox/issues/1965 (values) and
// https://github.com/sillsdev/languageforge-lexbox/issues/1966 (definitions).

/// <summary>What a custom field holds, and so which case of <see cref="CustomFieldValue"/> its values are.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomFieldType
{
    Unknown,
    /// <summary>Formatted text in one writing system: a <see cref="RichString"/>.</summary>
    SingleLineString,
    /// <summary>Plain text in several writing systems: a <see cref="MultiString"/>.</summary>
    SingleLineMultiString,
    /// <summary>Formatted text in several writing systems: a <see cref="RichMultiString"/>.</summary>
    SingleLineRichMultiString,
    /// <summary>Paragraphs of formatted text. Only the definition is read: there is no value type for it yet.</summary>
    MultiLineText,
    Number,
    Date,
    /// <summary>One item of the list <see cref="CustomFieldDefinition.ListId"/>.</summary>
    SingleItemReference,
    /// <summary>Any number of items of the list <see cref="CustomFieldDefinition.ListId"/>.</summary>
    MultiItemReference,
}

/// <summary>What a custom field is on.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomFieldEntityType
{
    Entry,
    Sense,
    ExampleSentence,
    Allomorph,
    NotebookRecord,
}

/// <summary>Which writing systems a text field shows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomFieldWritingSystem
{
    Unknown,
    FirstAnalysis,
    FirstVernacular,
    AllAnalysis,
    AllVernacular,
    AnalysisThenVernacular,
    VernacularThenAnalysis,
}

/// <summary>
/// Identifies a custom field, and keys its value. Written as "{Name}_{Id}_{Type}" so JSON can be read without the
/// definitions, but only <see cref="Id"/> counts for equality.
/// </summary>
[JsonConverter(typeof(CustomFieldIdJsonConverter))]
public readonly record struct CustomFieldId(Guid Id, string Name, CustomFieldType Type)
{
    private static readonly Guid Namespace = new("0c1b7c6e-6a3c-4a53-9a0e-7f6f0d1b5c1a");

    /// <summary>
    /// The id of a FLEx custom field. FLEx has no guid for one, so this is derived from what makes it unique there: its
    /// name and the kind of object it is on.
    /// </summary>
    public static CustomFieldId FromName(CustomFieldEntityType entityType, string name, CustomFieldType type) =>
        new(Uuid.NewNameBased(Namespace, $"{entityType}/{name}"), name, type);

    public bool Equals(CustomFieldId other) => Id == other.Id;
    public override int GetHashCode() => Id.GetHashCode();
    public override string ToString() => $"{Name}_{Id}_{Type}";

    /// <summary>Reads what <see cref="ToString"/> writes. The name is what's left of the last two parts, so it can contain "_".</summary>
    public static CustomFieldId Parse(string value) =>
        TryParse(value, out var id) ? id : throw new FormatException($"'{value}' is not a custom field id");

    public static bool TryParse(string? value, [NotNullWhen(true)] out CustomFieldId id)
    {
        id = default;
        var typeStart = value?.LastIndexOf('_') ?? -1;
        if (typeStart <= 0) return false;
        var guidStart = value!.LastIndexOf('_', typeStart - 1);
        if (guidStart < 0
            || !Guid.TryParse(value.AsSpan(guidStart + 1, typeStart - guidStart - 1), out var guid)
            || !Enum.TryParse<CustomFieldType>(value.AsSpan(typeStart + 1), out var type)) return false;
        id = new CustomFieldId(guid, value[..guidStart], type);
        return true;
    }
}

public class CustomFieldIdJsonConverter : JsonConverter<CustomFieldId>
{
    public override CustomFieldId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        CustomFieldId.TryParse(reader.GetString(), out var id) ? id : throw new JsonException("Invalid custom field id");

    public override void Write(Utf8JsonWriter writer, CustomFieldId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

/// <summary>A custom field as the project defines it. Only the label and description can change once it exists.</summary>
public record CustomFieldDefinition
{
    public required CustomFieldId Id { get; init; }
    public required CustomFieldEntityType EntityType { get; init; }
    public string Label { get; set; } = "";
    public string Description { get; set; } = "";
    public CustomFieldWritingSystem? WritingSystem { get; init; }
    /// <summary>The list an item reference picks from.</summary>
    public Guid? ListId { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomFieldDatePrecision
{
    Before,
    Exact,
    Approximate,
    After,
}

/// <summary>A date as FLEx lets a user enter one: maybe only a year, maybe approximate, maybe BC. A DateTime can't hold those.</summary>
/// <param name="Year">0 when only the day or month is known.</param>
/// <param name="Month">0 when it isn't known.</param>
/// <param name="Day">0 when it isn't known.</param>
/// <param name="IsBc">The year is counted before Christ.</param>
public record CustomFieldDate(int Year, int Month = 0, int Day = 0, CustomFieldDatePrecision Precision = CustomFieldDatePrecision.Exact, bool IsBc = false);

/// <summary>A custom field's value. Which case it is follows from the field's <see cref="CustomFieldType"/>.</summary>
public union CustomFieldValue(RichString, MultiString, RichMultiString, decimal, CustomFieldDate, Guid, Guid[]);

/// <summary>An object's custom field values. A field with no value has no key.</summary>
[JsonConverter(typeof(CustomFieldsJsonConverter))]
public class CustomFields : Dictionary<CustomFieldId, CustomFieldValue>
{
    public CustomFields Copy()
    {
        var copy = new CustomFields();
        foreach (var (id, value) in this)
        {
            copy.Add(id, value.Value switch
            {
                RichString text => new(text.Copy()),
                MultiString text => new(text.Copy()),
                RichMultiString text => new(text.Copy()),
                CustomFieldDate date => new(date with { }),
                Guid[] ids => new([.. ids]),
                _ => value,
            });
        }
        return copy;
    }
}

/// <summary>
/// Writes each value under its field's id, and reads it back as the type that id names. The value's JSON alone wouldn't
/// tell: an item reference and unformatted text are both strings, and plain and formatted multi-strings are both objects.
/// </summary>
public class CustomFieldsJsonConverter : JsonConverter<CustomFields>
{
    public override CustomFields Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Expected custom fields to be an object");
        var fields = new CustomFields();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (!CustomFieldId.TryParse(reader.GetString(), out var id)) throw new JsonException("Invalid custom field id");
            reader.Read();
            fields[id] = id.Type switch
            {
                CustomFieldType.SingleLineString => Read<RichString>(ref reader, options),
                CustomFieldType.SingleLineMultiString => Read<MultiString>(ref reader, options),
                CustomFieldType.SingleLineRichMultiString => Read<RichMultiString>(ref reader, options),
                CustomFieldType.Number => Read<decimal>(ref reader, options),
                CustomFieldType.Date => Read<CustomFieldDate>(ref reader, options),
                CustomFieldType.SingleItemReference => Read<Guid>(ref reader, options),
                CustomFieldType.MultiItemReference => Read<Guid[]>(ref reader, options),
                _ => throw new JsonException($"Custom field type {id.Type} has no value type"),
            };
        }
        return fields;
    }

    private static T Read<T>(ref Utf8JsonReader reader, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<T>(ref reader, options) ?? throw new JsonException("A custom field value can't be null");

    public override void Write(Utf8JsonWriter writer, CustomFields value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var (id, field) in value)
        {
            writer.WritePropertyName(id.ToString());
            JsonSerializer.Serialize(writer, field.Value, field.Value!.GetType(), options);
        }
        writer.WriteEndObject();
    }
}
