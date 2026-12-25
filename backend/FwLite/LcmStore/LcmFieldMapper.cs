using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using MiniLcm.Models.Lcm;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Infrastructure;

namespace LcmStore;

/// <summary>
/// Converts between an object as liblcm stores it and the properties that say with <see cref="LcmFieldAttribute"/> which field
/// they hold. A field without a property is not reported here: <see cref="SenseStore"/> compares the result.
/// </summary>
internal sealed class LcmFieldMapper(LcmTexts texts)
{
    private static readonly ConcurrentDictionary<Type, List<(string Field, PropertyInfo Property, Type Type)>> Properties = new();

    /// <summary>The custom fields of senses, by name.</summary>
    public IReadOnlyDictionary<string, LcmCustomField> CustomFields { get; set; } = new Dictionary<string, LcmCustomField>();

    /// <param name="before">The current version, to keep the order of the items in a list if possible.</param>
    /// <param name="owned">The objects that <paramref name="source"/> owns, directly or not, for those that a property holds too.</param>
    public T Read<T>(StoredObject source, T? before, IReadOnlyDictionary<Guid, StoredObject> owned) where T : LcmDetails, new()
    {
        var details = new T();
        var fields = source.Fields.ToLookup(field => field.Name);
        foreach (var (name, property, type) in GetProperties(typeof(T)))
        {
            if (fields[name].Any()) property.SetValue(details, Read(type, [.. fields[name]], before is null ? null : property.GetValue(before), owned));
        }
        return details;
    }

    /// <summary>Adds the fields to <paramref name="fields"/>, and the objects a property holds to <paramref name="owned"/>.</summary>
    public void Write(LcmDetails details, Guid objectId, List<StoredField> fields, List<StoredObject> owned)
    {
        foreach (var (name, property, _) in GetProperties(details.GetType()))
        {
            if (property.GetValue(details) is { } value) Write(name, value, objectId, fields, owned);
        }
    }

    private static List<(string Field, PropertyInfo Property, Type Type)> GetProperties(Type type) => Properties.GetOrAdd(type, t =>
    [
        .. t.GetProperties().Select(property => (property.GetCustomAttribute<LcmFieldAttribute>()?.Name, property)).Where(p => p.Name is not null)
            .Select(p => (p.Name!, p.property, Nullable.GetUnderlyingType(p.property.PropertyType) ?? p.property.PropertyType))
    ]);

    private object? Read(Type type, StoredField[] fields, object? before, IReadOnlyDictionary<Guid, StoredObject> owned)
    {
        if (type == typeof(MultiString)) return ReadTexts(fields);
        if (type == typeof(RichMultiString)) return ReadRichTexts(fields);
        var field = fields.Single();
        if (type == typeof(RichString)) return ReadRichString(LcmXml.Parse(field.Xml));
        if (type == typeof(string)) return LcmXml.Parse(field.Xml).Element("Uni") is { } uni ? LcmTexts.ToText(uni) : null;
        if (type == typeof(Guid)) return field.Targets.Single();
        // Sorted, so the same list is always written the same way
        if (type == typeof(List<Guid>)) return field.Targets.Order().ToList();
        if (type == typeof(List<LcmReference>)) return ReadSequence(field.Targets, (List<LcmReference>?)before);
        if (type == typeof(FwFeatureStructure)) return ReadFeatures(owned[field.Targets.Single()], owned);
        throw new NotSupportedException($"No field can be a {type.Name}");
    }

    private void Write(string name, object value, Guid objectId, List<StoredField> fields, List<StoredObject> owned)
    {
        switch (value)
        {
            case MultiString multi: WriteTexts(name, multi, fields); break;
            case RichMultiString multi: WriteRichTexts(name, multi, fields); break;
            case RichString text: fields.Add(StoredField.Value(name, ToXml(name, texts.ToXml(text)))); break;
            case string text: fields.Add(StoredField.Value(name, ToXml(name, LcmTexts.ToXml(text)))); break;
            case Guid id: fields.Add(StoredField.Objects(name, StoredFieldKind.ReferenceAtomic, [id])); break;
            case List<Guid> ids: fields.Add(StoredField.Objects(name, StoredFieldKind.ReferenceCollection, ids)); break;
            case List<LcmReference> items:
                fields.Add(StoredField.Objects(name, StoredFieldKind.ReferenceSequence,
                    [.. items.OrderBy(item => item.Order).ThenBy(item => item.Target).ThenBy(item => item.Occurrence).Select(item => item.Target)]));
                break;
            case FwFeatureStructure features:
                fields.Add(StoredField.Objects(name, StoredFieldKind.OwningAtomic, [features.Id]));
                WriteFeatures(features, objectId, owned);
                break;
            default: throw new NotSupportedException($"No field can be a {value.GetType().Name}");
        }
    }

    public MultiString? ReadTexts(IEnumerable<StoredField> fields)
    {
        var result = new MultiString();
        foreach (var field in fields)
        {
            if (LcmTexts.ToText(LcmXml.Parse(field.Xml)) is { } text) result.Values.Add(field.Alt, text);
        }
        return result.Values.Count == 0 ? null : result;
    }

    public RichMultiString? ReadRichTexts(IEnumerable<StoredField> fields)
    {
        var result = new RichMultiString();
        foreach (var field in fields)
        {
            if (texts.ToRichString(LcmXml.Parse(field.Xml)) is { } text) result.Add(field.Alt, text);
        }
        return result.Count == 0 ? null : result;
    }

    public static void WriteTexts(string name, MultiString multi, List<StoredField> fields) =>
        fields.AddRange(multi.Values.Select(text => StoredField.MultiAlt(name, text.Key.Code, ToString(LcmTexts.ToXml(text.Value, text.Key.Code)))));

    public void WriteRichTexts(string name, RichMultiString multi, List<StoredField> fields) =>
        fields.AddRange(multi.Select(text => StoredField.MultiAlt(name, text.Key.Code, ToString(texts.ToXml(text.Value, text.Key.Code)))));

    private RichString? ReadRichString(XElement field) => (field.Element("Str") ?? field.Element("AStr")) is { } str ? texts.ToRichString(str) : null;

    private static List<LcmReference> ReadSequence(IReadOnlyList<Guid> targets, List<LcmReference>? before)
    {
        var old = (before ?? []).ToDictionary(item => (item.Target, item.Occurrence), item => item.Order);
        var occurrences = new Dictionary<Guid, int>();
        var keys = targets.Select(target =>
        {
            var occurrence = occurrences.GetValueOrDefault(target);
            occurrences[target] = occurrence + 1;
            return (target, occurrence);
        }).ToList();
        var orders = Ordering.Assign([.. keys.Select(key => old.TryGetValue(key, out var order) ? order : (double?)null)]);
        return [.. keys.Zip(orders, (key, order) => new LcmReference(key.target, order, key.occurrence))];
    }

    private static string ToXml(string name, params object[] content) => ToString(name.StartsWith(StoredField.CustomPrefix)
        ? new XElement("Custom", new XAttribute("name", name[StoredField.CustomPrefix.Length..]), content)
        : new XElement(name, content));

    private static string ToString(XElement element) => element.ToString(SaveOptions.DisableFormatting);

    private static XAttribute Val(object value) => new("val", Convert.ToString(value, CultureInfo.InvariantCulture)!);

    #region Custom fields

    public CustomFields? ReadCustomFields(StoredObject source)
    {
        var result = new CustomFields();
        foreach (var group in source.Fields.Where(field => !field.IsOwning && field.Name.StartsWith(StoredField.CustomPrefix)).GroupBy(field => field.Name))
        {
            var name = group.Key[StoredField.CustomPrefix.Length..];
            if (!CustomFields.TryGetValue(name, out var definition)) throw new InvalidDataException($"The custom field '{name}' has no definition");
            var type = ToFieldType(definition.Type) ?? throw new NotSupportedException($"A custom field of a sense can't be a {definition.Type} yet");
            var value = ReadCustomField(definition.Type, [.. group]);
            if (value.Value is not null) result[CustomFieldId.FromName(CustomFieldEntityType.Sense, name, type)] = value;
        }
        return result.Count == 0 ? null : result;
    }

    private static CustomFieldType? ToFieldType(string lcmType) => lcmType switch
    {
        nameof(CellarPropertyType.String) => CustomFieldType.SingleLineString,
        nameof(CellarPropertyType.MultiUnicode) => CustomFieldType.SingleLineMultiString,
        nameof(CellarPropertyType.MultiString) => CustomFieldType.SingleLineRichMultiString,
        nameof(CellarPropertyType.Integer) => CustomFieldType.Number,
        nameof(CellarPropertyType.GenDate) => CustomFieldType.Date,
        "RA" => CustomFieldType.SingleItemReference,
        "RC" or "RS" => CustomFieldType.MultiItemReference,
        _ => null,
    };

    private CustomFieldValue ReadCustomField(string type, StoredField[] fields)
    {
        switch (type)
        {
            case nameof(CellarPropertyType.String):
                return ReadRichString(LcmXml.Parse(fields.Single().Xml)) is { } text ? new CustomFieldValue(text) : default;
            case nameof(CellarPropertyType.MultiUnicode):
                return ReadTexts(fields) is { } multi ? new CustomFieldValue(multi) : default;
            case nameof(CellarPropertyType.MultiString):
                return ReadRichTexts(fields) is { } rich ? new CustomFieldValue(rich) : default;
            case nameof(CellarPropertyType.Integer):
                var number = LcmXml.Parse(fields.Single().Xml).Attribute("val")?.Value ?? "0";
                return number == "0" ? default : new CustomFieldValue(decimal.Parse(number, CultureInfo.InvariantCulture));
            case nameof(CellarPropertyType.GenDate):
                var date = GenDate.LoadFromString(LcmXml.Parse(fields.Single().Xml).Attribute("val")?.Value);
                return date.IsEmpty ? default
                    : new CustomFieldValue(new CustomFieldDate(date.Year, date.Month, date.Day, (CustomFieldDatePrecision)date.Precision, !date.IsAD));
            case "RA": return new CustomFieldValue(fields.Single().Targets.Single());
            case "RC": return new CustomFieldValue(fields.Single().Targets.Order().ToArray());
            default: return new CustomFieldValue(fields.Single().Targets.ToArray());
        }
    }

    public void WriteCustomFields(CustomFields customFields, List<StoredField> fields)
    {
        foreach (var (id, value) in customFields)
        {
            // Someone can have deleted the definition, and made another one with the same name
            if (!CustomFields.TryGetValue(id.Name, out var definition) || ToFieldType(definition.Type) != id.Type) continue;
            var name = StoredField.CustomPrefix + id.Name;
            switch (value.Value)
            {
                // liblcm writes a custom text with the writing system of its start, unlike one of its own
                case RichString text: fields.Add(StoredField.Value(name, ToXml(name, texts.ToXml(text, text.Spans[0].Ws.Code)))); break;
                case MultiString multi: WriteTexts(name, multi, fields); break;
                case RichMultiString multi: WriteRichTexts(name, multi, fields); break;
                case decimal number: fields.Add(StoredField.Value(name, ToXml(name, Val(number)))); break;
                case CustomFieldDate date: fields.Add(StoredField.Value(name, ToXml(name, Val(ToString(date))))); break;
                case Guid target: fields.Add(StoredField.Objects(name, StoredFieldKind.ReferenceAtomic, [target])); break;
                case Guid[] targets:
                    var kind = definition.Type == "RS" ? StoredFieldKind.ReferenceSequence : StoredFieldKind.ReferenceCollection;
                    fields.Add(StoredField.Objects(name, kind, targets));
                    break;
            }
        }
    }

    // Like ReadWriteServices.WriteGenDateAttribute in liblcm
    private static string ToString(CustomFieldDate date) =>
        string.Create(CultureInfo.InvariantCulture, $"{(date.IsBc ? "-" : "")}{date.Year:0000}{date.Month:00}{date.Day:00}{(int)date.Precision}");

    #endregion

    #region Features

    private static FwFeatureStructure ReadFeatures(StoredObject source, IReadOnlyDictionary<Guid, StoredObject> owned) => new()
    {
        Id = source.Id,
        TypeId = Targets(source, "Type").Cast<Guid?>().SingleOrDefault(),
        Values = [.. Targets(source, "FeatureSpecs").Order().Select(id => ReadFeatureValue(owned[id], owned))],
        Alternatives = [.. Targets(source, "FeatureDisjunctions").Order().Select(id => ReadAlternatives(owned[id], owned))],
    };

    private static FwFeatureAlternatives ReadAlternatives(StoredObject source, IReadOnlyDictionary<Guid, StoredObject> owned) => new()
    {
        Id = source.Id,
        Structures = [.. Targets(source, "Contents").Order().Select(id => ReadFeatures(owned[id], owned))],
    };

    private static FwFeatureValue ReadFeatureValue(StoredObject source, IReadOnlyDictionary<Guid, StoredObject> owned)
    {
        var kind = ValueClasses.Single(c => c.Value == source.ClassName).Key;
        var values = Targets(source, "Value");
        var complex = kind == FwFeatureValueKind.Complex && values.Count > 0 ? owned[values[0]] : null;
        var text = new MultiString();
        foreach (var field in source.Fields.Where(field => field is { Name: "Value", Kind: StoredFieldKind.MultiAlt }))
        {
            if (LcmTexts.ToText(LcmXml.Parse(field.Xml)) is { } value) text.Values.Add(field.Alt, value);
        }
        return new FwFeatureValue
        {
            Id = source.Id,
            Kind = kind,
            FeatureId = Targets(source, "Feature").Cast<Guid?>().SingleOrDefault(),
            RefNumber = Number(source, "RefNumber"),
            ValueState = Number(source, "ValueState"),
            SymbolIds = kind is FwFeatureValueKind.Closed or FwFeatureValueKind.Negated or FwFeatureValueKind.AnyOf ? [.. values.Order()] : [],
            Structure = complex?.ClassName == FsFeatStrucTags.kClassName ? ReadFeatures(complex, owned) : null,
            Alternatives = complex?.ClassName == FsFeatStrucDisjTags.kClassName ? ReadAlternatives(complex, owned) : null,
            Text = text,
            SharedValueId = kind == FwFeatureValueKind.Shared ? values.Cast<Guid?>().SingleOrDefault() : null,
        };
    }

    private static readonly Dictionary<FwFeatureValueKind, string> ValueClasses = new()
    {
        [FwFeatureValueKind.Closed] = FsClosedValueTags.kClassName,
        [FwFeatureValueKind.Complex] = FsComplexValueTags.kClassName,
        [FwFeatureValueKind.Open] = FsOpenValueTags.kClassName,
        [FwFeatureValueKind.Negated] = FsNegatedValueTags.kClassName,
        [FwFeatureValueKind.AnyOf] = FsDisjunctiveValueTags.kClassName,
        [FwFeatureValueKind.Shared] = FsSharedValueTags.kClassName,
    };

    private static void WriteFeatures(FwFeatureStructure features, Guid ownerId, List<StoredObject> owned)
    {
        var fields = new List<StoredField>();
        AddTargets(fields, "Type", StoredFieldKind.ReferenceAtomic, features.TypeId is { } type ? [type] : []);
        AddTargets(fields, "FeatureSpecs", StoredFieldKind.OwningCollection, [.. features.Values.Select(value => value.Id)]);
        AddTargets(fields, "FeatureDisjunctions", StoredFieldKind.OwningCollection, [.. features.Alternatives.Select(value => value.Id)]);
        owned.Add(new StoredObject(features.Id, FsFeatStrucTags.kClassName, ownerId, fields));
        foreach (var alternatives in features.Alternatives) WriteAlternatives(alternatives, features.Id, owned);
        foreach (var value in features.Values) WriteFeatureValue(value, features.Id, owned);
    }

    private static void WriteAlternatives(FwFeatureAlternatives alternatives, Guid ownerId, List<StoredObject> owned)
    {
        var fields = new List<StoredField>();
        AddTargets(fields, "Contents", StoredFieldKind.OwningCollection, [.. alternatives.Structures.Select(s => s.Id)]);
        owned.Add(new StoredObject(alternatives.Id, FsFeatStrucDisjTags.kClassName, ownerId, fields));
        foreach (var structure in alternatives.Structures) WriteFeatures(structure, alternatives.Id, owned);
    }

    private static void WriteFeatureValue(FwFeatureValue value, Guid ownerId, List<StoredObject> owned)
    {
        List<StoredField> fields =
        [
            StoredField.Value("RefNumber", ToXml("RefNumber", Val(value.RefNumber))),
            StoredField.Value("ValueState", ToXml("ValueState", Val(value.ValueState))),
        ];
        AddTargets(fields, "Feature", StoredFieldKind.ReferenceAtomic, value.FeatureId is { } feature ? [feature] : []);
        switch (value.Kind)
        {
            case FwFeatureValueKind.Open: WriteTexts("Value", value.Text, fields); break;
            case FwFeatureValueKind.AnyOf: AddTargets(fields, "Value", StoredFieldKind.ReferenceCollection, value.SymbolIds); break;
            case FwFeatureValueKind.Shared: AddTargets(fields, "Value", StoredFieldKind.ReferenceAtomic, value.SharedValueId is { } shared ? [shared] : []); break;
            case FwFeatureValueKind.Complex:
                if ((value.Structure?.Id ?? value.Alternatives?.Id) is { } id) AddTargets(fields, "Value", StoredFieldKind.OwningAtomic, [id]);
                break;
            default: AddTargets(fields, "Value", StoredFieldKind.ReferenceAtomic, value.SymbolIds); break;
        }
        owned.Add(new StoredObject(value.Id, ValueClasses[value.Kind], ownerId, fields));
        if (value.Structure is not null) WriteFeatures(value.Structure, value.Id, owned);
        else if (value.Alternatives is not null) WriteAlternatives(value.Alternatives, value.Id, owned);
    }

    private static void AddTargets(List<StoredField> fields, string name, StoredFieldKind kind, IReadOnlyList<Guid> targets)
    {
        if (targets.Count > 0) fields.Add(StoredField.Objects(name, kind, targets));
    }

    private static IReadOnlyList<Guid> Targets(StoredObject source, string field) => source.Fields.FirstOrDefault(f => f.Name == field)?.Targets ?? [];

    private static int Number(StoredObject source, string field) =>
        source.Fields.FirstOrDefault(f => f.Name == field) is { } number ? int.Parse(LcmXml.Parse(number.Xml).Attribute("val")!.Value, CultureInfo.InvariantCulture) : 0;

    #endregion
}
