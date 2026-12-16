using System.Text.Json;

namespace MiniLcm.DictionaryRendering;

/// <summary>One run of text in one writing system, with the character style FLEx stored on it.</summary>
public sealed record Run(string Text, string Ws, string? Style = null, string? ObjData = null);

/// <summary>A string as FLEx stores it: a sequence of runs.</summary>
public sealed class Text(IReadOnlyList<Run> runs)
{
    public static readonly Text Empty = new([]);
    public IReadOnlyList<Run> Runs { get; } = runs;
    public string Plain => string.Concat(Runs.Select(r => r.Text));
    public bool IsEmpty => Runs.All(r => r.Text.Length == 0);
    public static Text Of(string text, string ws) => new([new Run(text, ws)]);
    public int Length => Runs.Sum(r => r.Text.Length);
}

/// <summary>A field with one string per writing system, as stored.</summary>
public sealed class MultiText(IReadOnlyDictionary<string, Text> alternatives)
{
    public static readonly MultiText None = new(new Dictionary<string, Text>());
    public IReadOnlyDictionary<string, Text> Alternatives { get; } = alternatives;
    public Text Get(string ws) => Alternatives.TryGetValue(ws, out var text) ? text : Text.Empty;
}

/// <summary>A per-writing-system string that is worked out, not stored: a headword with its homograph number, for example.</summary>
public sealed class ComputedMultiText(Func<string, Text> get)
{
    public Text Get(string ws) => get(ws);
}

/// <summary>The target of a reference that may be an entry or a sense.</summary>
public sealed record SenseOrEntry(LexObject Item);

public sealed class LexObject
{
    public required Guid Guid { get; init; }
    public required string Class { get; init; }
    public Guid? Owner { get; init; }
    public string? OwnerField { get; init; }
    public JsonElement Fields { get; init; }
    public override string ToString() => $"{Class} {Guid}";
}

/// <summary>A field of the model. Virtual: liblcm works it out and does not store it.</summary>
public sealed record FieldDefinition(string Kind, string? Class, bool Custom, bool Virtual)
{
    public bool IsVector => Kind is "OwningCollection" or "OwningSequence" or "ReferenceCollection" or "ReferenceSequence";
    public bool IsAtomic => Kind is "OwningAtomic" or "ReferenceAtomic";
}

public sealed class ClassDefinition
{
    public string? Base { get; set; }
    public Dictionary<string, FieldDefinition> Fields { get; set; } = [];
}

/// <summary>
/// The raw lexical data of a project: every object with its stored fields under their liblcm names, and the
/// model's class and field list to read them by. No liblcm. An application with its own store would put
/// the same shape behind this class.
/// </summary>
public sealed class Lexicon
{
    private readonly Dictionary<Guid, LexObject> _objects = [];
    private readonly Dictionary<string, List<LexObject>> _byClass = [];
    private readonly Dictionary<string, ClassDefinition> _schema;
    private readonly Dictionary<(string, string), FieldDefinition?> _fieldCache = [];
    private readonly Dictionary<string, ILookup<Guid, LexObject>> _referrers = [];

    public Lexicon(Dictionary<string, ClassDefinition> schema, IEnumerable<LexObject> objects)
    {
        _schema = schema;
        foreach (var obj in objects)
        {
            _objects[obj.Guid] = obj;
            if (!_byClass.TryGetValue(obj.Class, out var list))
                _byClass[obj.Class] = list = [];
            list.Add(obj);
        }
    }

    public static Lexicon Load(string jsonLinesPath, Dictionary<string, ClassDefinition> schema)
    {
        var objects = new List<LexObject>();
        foreach (var line in File.ReadLines(jsonLinesPath))
        {
            if (line.Length == 0)
                continue;
            var json = JsonDocument.Parse(line).RootElement;
            objects.Add(new LexObject
            {
                Guid = json.GetProperty("guid").GetGuid(),
                Class = json.GetProperty("class").GetString()!,
                Owner = json.TryGetProperty("owner", out var owner) ? owner.GetGuid() : null,
                OwnerField = json.TryGetProperty("ownerField", out var ownerField) ? ownerField.GetString() : null,
                Fields = json.GetProperty("fields"),
            });
        }
        return new Lexicon(schema, objects);
    }

    public LexObject? Get(Guid guid) => _objects.GetValueOrDefault(guid);
    public LexObject? Owner(LexObject obj) => obj.Owner is { } owner ? Get(owner) : null;
    public IReadOnlyList<LexObject> All(string className) => _byClass.TryGetValue(className, out var list) ? list : [];

    /// <summary>True when the object's class is the named class or derives from it.</summary>
    public bool IsA(LexObject? obj, string className)
    {
        for (var name = obj?.Class; name != null; name = _schema.GetValueOrDefault(name)?.Base)
        {
            if (name == className)
                return true;
        }
        return false;
    }

    public FieldDefinition? Field(string className, string field)
    {
        if (_fieldCache.TryGetValue((className, field), out var cached))
            return cached;
        FieldDefinition? found = null;
        for (var name = className; name != null && found == null; name = _schema.GetValueOrDefault(name)?.Base)
            _schema.GetValueOrDefault(name)?.Fields.TryGetValue(field, out found);
        return _fieldCache[(className, field)] = found;
    }

    /// <summary>The field as the named class itself declares it, not looking at the classes it derives from.</summary>
    public FieldDefinition? ExactField(string className, string field) =>
        _schema.GetValueOrDefault(className)?.Fields.GetValueOrDefault(field);

    public string? BaseOf(string className) => _schema.GetValueOrDefault(className)?.Base;

    /// <summary>
    /// A stored field's value: a <see cref="LexObject"/>, a list of them, a <see cref="MultiText"/>, a <see cref="Text"/>,
    /// a string, an int, a bool or a DateTime. Null when the class has no such stored field.
    /// </summary>
    public object? Value(LexObject obj, string field, out bool known)
    {
        var definition = Field(obj.Class, field);
        known = definition != null;
        if (definition == null || definition.Virtual)
            return null;
        var has = obj.Fields.TryGetProperty(field, out var json);
        switch (definition.Kind)
        {
            case "OwningAtomic":
            case "ReferenceAtomic":
                return has ? Get(json.GetGuid()) : null;
            case "OwningCollection":
            case "OwningSequence":
            case "ReferenceCollection":
            case "ReferenceSequence":
                return has ? json.EnumerateArray().Select(g => Get(g.GetGuid())).Where(o => o != null).Select(o => o!).ToList() : new List<LexObject>();
            case "MultiString":
            case "MultiUnicode":
                return has ? new MultiText(json.EnumerateObject().ToDictionary(p => p.Name, p => ReadText(p.Value))) : MultiText.None;
            case "String":
                return has ? ReadText(json) : null;
            case "Unicode":
            case "GenDate":
                return has ? json.GetString() : null;
            case "Integer":
                return has ? json.GetInt32() : 0;
            case "Boolean":
                return has && json.GetBoolean();
            case "Time":
                return has ? json.GetDateTime() : null;
            case "Guid":
                return has ? json.GetGuid() : null;
            default:
                return null;
        }
    }

    public LexObject? Obj(LexObject? obj, string field) => obj == null ? null : Value(obj, field, out _) as LexObject;
    public List<LexObject> Objs(LexObject? obj, string field) => obj == null ? [] : Value(obj, field, out _) as List<LexObject> ?? [];
    public MultiText Multi(LexObject? obj, string field) => obj == null ? MultiText.None : Value(obj, field, out _) as MultiText ?? MultiText.None;
    public int Int(LexObject? obj, string field) => obj != null && Value(obj, field, out _) is int number ? number : 0;
    public string? Str(LexObject? obj, string field) => obj == null ? null : Value(obj, field, out _) as string;
    public Text Txt(LexObject? obj, string field) => obj == null ? Text.Empty : Value(obj, field, out _) as Text ?? Text.Empty;
    public IEnumerable<LexObject> Everything => _objects.Values;

    /// <summary>Every object of a class whose reference field holds the target. An index built on first use.</summary>
    public IEnumerable<LexObject> Referrers(LexObject target, string className, string field)
    {
        var key = className + "." + field;
        if (!_referrers.TryGetValue(key, out var index))
        {
            index = All(className)
                .SelectMany(source => Objs(source, field).Select(t => t.Guid).Distinct().Select(t => (t, source)))
                .ToLookup(pair => pair.t, pair => pair.source);
            _referrers[key] = index;
        }
        return index[target.Guid];
    }

    private static Text ReadText(JsonElement json) => new(json.EnumerateArray().Select(run => new Run(
        run.GetProperty("text").GetString() ?? "",
        run.GetProperty("ws").GetString() ?? "",
        run.TryGetProperty("style", out var style) ? style.GetString() : null,
        run.TryGetProperty("objData", out var objData) ? objData.GetString() : null)).ToList());
}

/// <summary>Builds a string run by run the way liblcm's string builder does: a run with the same properties as the one before joins it.</summary>
public sealed class TextBuilder
{
    private readonly List<Run> _runs = [];

    public TextBuilder Append(string? text, string ws, string? style = null)
    {
        if (string.IsNullOrEmpty(text))
            return this;
        if (_runs.Count > 0 && _runs[^1] is var last && last.Ws == ws && last.Style == style && last.ObjData == null)
            _runs[^1] = last with { Text = last.Text + text };
        else
            _runs.Add(new Run(text, ws, style));
        return this;
    }

    public TextBuilder Append(Text text)
    {
        foreach (var run in text.Runs)
        {
            if (run.ObjData != null && run.Text.Length > 0)
                _runs.Add(run);
            else
                Append(run.Text, run.Ws, run.Style);
        }
        return this;
    }

    public Text ToText() => new(_runs.ToList());
}
