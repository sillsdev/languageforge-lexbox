using System.Text;
using System.Xml;
using System.Xml.Linq;
using SIL.LCModel.Core.Cellar;

namespace FwLiteRoundTrip.Tests.Compare;

public sealed record FieldDiff(string Key, Guid Object, Guid? Entry, string Expected, string Actual);

public sealed class KeyStats(string key)
{
    public string Key { get; } = key;
    public int Diffs { get; set; }
    /// <summary>In-scope original objects with a non-empty value for this key: tells a stale blacklist entry from one that just has no data.</summary>
    public int ObjectsWithData { get; set; }
    public string? IgnoredBy { get; set; }
    public List<FieldDiff> Examples { get; } = [];
}

public sealed class RoundTripComparison
{
    public int OriginalObjectsInScope { get; init; }
    public int RoundTripObjectsInScope { get; init; }
    public Dictionary<string, KeyStats> Keys { get; } = new();
    /// <summary>Original texts that weren't compared because liblcm doesn't load their writing system, by field.</summary>
    public Dictionary<string, int> UnloadedTexts { get; } = new();
    /// <summary>Objects skipped because their class is blacklisted, by class.</summary>
    public Dictionary<string, int> IgnoredClassObjects { get; } = new();

    public IEnumerable<KeyStats> Failures => Keys.Values.Where(k => k.Diffs > 0 && k.IgnoredBy is null).OrderByDescending(k => k.Diffs);
    public IEnumerable<KeyStats> Ignored => Keys.Values.Where(k => k.Diffs > 0 && k.IgnoredBy is not null).OrderByDescending(k => k.Diffs);
}

/// <summary>
/// Compares the lexicon part of two .fwdata files object by object (matched by guid) and field by field.
/// Scope is everything owned, transitively, by <see cref="DefaultRoots"/> of the LangProject or by an
/// unowned object of a <see cref="UnownedRootClasses"/> class (LexEntry has no owner in the model). Containers
/// on the atomic-owning path from LangProject (LexDb, the possibility lists) are paired by position rather
/// than guid, because older projects don't share the template's guids for them.
/// </summary>
/// <param name="unloadedWritingSystems">
/// Writing systems whose <c>AUni</c> alternatives liblcm drops when it opens the original project, because the project
/// doesn't define them. No code using liblcm can see that text, so it's counted instead of compared.
/// </param>
public sealed class FwDataComparer(LcmModelInfo model, Blacklist blacklist, int maxExamples = 20, IReadOnlySet<string>? unloadedWritingSystems = null)
{
    /// <summary>LangProject's fields, or a path to a field of an object it owns.</summary>
    public static readonly string[] DefaultRoots =
    [
        "LexDb", "PartsOfSpeech", "SemanticDomainList", "Pictures", "Status", "AnthroList", "TranslationTags",
        "MsFeatureSystem", "PhonologicalData/Environments",
    ];
    public static readonly string[] UnownedRootClasses = ["LexEntry"];
    /// <summary>The classes whose custom fields are lexicon data, definitions and the lists they pick from included.</summary>
    public static readonly string[] CustomFieldClasses = ["LexEntry", "LexSense", "LexExampleSentence", "MoForm"];
    private const int MaxValueLength = 400;

    public RoundTripComparison Compare(Func<XmlReader> openOriginal, Func<XmlReader> openRoundTrip, IReadOnlyList<string>? roots = null)
    {
        roots ??= DefaultRoots;
        var origIndex = FwDataFile.Index(openOriginal);
        var rtIndex = FwDataFile.Index(openRoundTrip);
        var origCustomFields = CustomFields(openOriginal);
        var rtCustomFields = CustomFields(openRoundTrip);
        var ignoredClassObjects = new Dictionary<string, int>();
        var origScope = Scope(origIndex, roots, ListRoots(origCustomFields), ignoredClassObjects);
        var rtScope = Scope(rtIndex, roots, ListRoots(rtCustomFields), null);
        var aliases = Aliases(origIndex, rtIndex);
        // LangProject is loaded (not compared) so objects in its root fields can be paired.
        var orig = FwDataFile.LoadElements(openOriginal, new HashSet<Guid>(origScope) { origIndex.LangProject });
        var rt = FwDataFile.LoadElements(openRoundTrip, new HashSet<Guid>(rtScope) { rtIndex.LangProject });
        PairUnstableGuids(origIndex, rtIndex, orig, rt, aliases);

        var result = new RoundTripComparison { OriginalObjectsInScope = origScope.Count, RoundTripObjectsInScope = rtScope.Count };
        foreach (var (cls, count) in ignoredClassObjects) result.IgnoredClassObjects[cls] = count;
        Guid Map(Guid g) => aliases.GetValueOrDefault(g, g);

        CompareCustomFields(result, origCustomFields, rtCustomFields, Map);

        var matchedRt = new HashSet<Guid>();
        foreach (var guid in origScope)
        {
            var info = origIndex.Objects[guid];
            var entry = EntryOf(origIndex, guid);
            var rtGuid = Map(guid);
            if (!rt.TryGetValue(rtGuid, out var rtElement))
            {
                // Report only the topmost missing object; its owned objects are missing by implication.
                if (info.Owner is { } owner && origScope.Contains(owner) && !rt.ContainsKey(Map(owner))) continue;
                Record(result, info.Class, "(missing)", guid, entry, "present", "missing", hasData: true);
                continue;
            }
            matchedRt.Add(rtGuid);
            var rtInfo = rtIndex.Objects[rtGuid];
            if (rtInfo.Class != info.Class)
            {
                Record(result, info.Class, "(class)", guid, entry, info.Class, rtInfo.Class, hasData: true);
                continue;
            }

            var expectedOwner = $"{(info.Owner is { } o ? Map(o) : null)}/{origIndex.OwningField.GetValueOrDefault(guid)}";
            var actualOwner = $"{rtInfo.Owner}/{rtIndex.OwningField.GetValueOrDefault(rtGuid)}";
            Record(result, info.Class, "(owner)", guid, entry, expectedOwner, actualOwner, hasData: true);

            var origFields = Fields(orig[guid]);
            var rtFields = Fields(rtElement);
            RemoveUnloadedTexts(result, info.Class, origFields);
            foreach (var field in origFields.Keys.Union(rtFields.Keys))
            {
                var type = model.FieldType(info.Class, field);
                var expected = Normalize(origFields.GetValueOrDefault(field), type, Map, origScope.Contains);
                var actual = Normalize(rtFields.GetValueOrDefault(field), type, g => g, rtScope.Contains);
                Record(result, info.Class, field, guid, entry, expected, actual, hasData: expected.Length > 0);
            }
        }

        foreach (var guid in rtScope)
        {
            if (matchedRt.Contains(guid)) continue;
            var info = rtIndex.Objects[guid];
            if (info.Owner is { } owner && rtScope.Contains(owner) && !matchedRt.Contains(owner)) continue;
            Record(result, info.Class, "(extra)", guid, EntryOf(rtIndex, guid), "absent", "present", hasData: true);
        }
        return result;
    }

    private static Dictionary<string, XElement> CustomFields(Func<XmlReader> open) => FwDataFile.CustomFields(open)
        .Where(f => CustomFieldClasses.Contains((string?)f.Attribute("class")))
        .ToDictionary(f => $"{(string?)f.Attribute("class")} '{(string?)f.Attribute("name")}'");

    private static IEnumerable<Guid> ListRoots(Dictionary<string, XElement> customFields) =>
        customFields.Values.Select(f => (string?)f.Attribute("listRoot")).OfType<string>().Select(Guid.Parse);

    /// <summary>Custom field definitions have no guid: they're matched by class and name, and reported as <c>CustomField.attribute</c>.</summary>
    private void CompareCustomFields(RoundTripComparison result, Dictionary<string, XElement> orig, Dictionary<string, XElement> rt, Func<Guid, Guid> map)
    {
        void Check(string attribute, string expected, string actual) =>
            Record(result, "CustomField", attribute, Guid.Empty, null, expected, actual, hasData: true);
        foreach (var name in orig.Keys.Union(rt.Keys))
        {
            var origField = orig.GetValueOrDefault(name);
            var rtField = rt.GetValueOrDefault(name);
            if (origField is null) Check("(extra)", $"{name} absent", $"{name} present");
            else if (rtField is null) Check("(missing)", $"{name} ({(string?)origField.Attribute("type")}) present", $"{name} missing");
            else
            {
                foreach (var attribute in origField.Attributes().Concat(rtField.Attributes()).Select(a => a.Name.LocalName).Distinct())
                {
                    var expected = (string?)origField.Attribute(attribute);
                    if (attribute == "listRoot" && expected is not null) expected = map(Guid.Parse(expected)).ToString();
                    Check(attribute, $"{name}: {expected}", $"{name}: {(string?)rtField.Attribute(attribute)}");
                }
            }
        }
    }

    private void Record(RoundTripComparison result, string cls, string field, Guid guid, Guid? entry, string expected, string actual, bool hasData)
    {
        var key = $"{cls}.{field}";
        if (!result.Keys.TryGetValue(key, out var stats))
        {
            stats = new KeyStats(key) { IgnoredBy = blacklist.Match(cls, field, model)?.Key };
            result.Keys[key] = stats;
        }
        if (hasData) stats.ObjectsWithData++;
        if (expected == actual) return;
        stats.Diffs++;
        if (stats.Examples.Count < maxExamples)
            stats.Examples.Add(new FieldDiff(key, guid, entry, Truncate(expected), Truncate(actual)));
    }

    private static IEnumerable<Guid> InPath(FwDataIndex index, string path) => path.Split('/')
        .Aggregate((IEnumerable<Guid>)[index.LangProject], (owners, field) => owners.SelectMany(owner => index.OwnedIn(owner, field)));

    private HashSet<Guid> Scope(FwDataIndex index, IReadOnlyList<string> roots, IEnumerable<Guid> extraRoots, Dictionary<string, int>? ignoredClasses)
    {
        var scope = new HashSet<Guid>();
        var queue = new Queue<Guid>(roots.SelectMany(r => InPath(index, r))
            .Concat(index.Objects.Values.Where(o => o.Owner is null && UnownedRootClasses.Contains(o.Class)).Select(o => o.Guid))
            .Concat(extraRoots));
        while (queue.TryDequeue(out var guid))
        {
            if (!index.Objects.TryGetValue(guid, out var info)) continue;
            // Left behind by a picture or recording that was removed: FLEx keeps the file, but nothing shows it.
            if (info.Class == "CmFile" && !index.Referenced.Contains(guid)) continue;
            if (blacklist.IgnoresClass(info.Class, model))
            {
                if (ignoredClasses is not null) ignoredClasses[info.Class] = ignoredClasses.GetValueOrDefault(info.Class) + 1;
                continue;
            }
            if (!scope.Add(guid)) continue;
            if (!index.Owned.TryGetValue(guid, out var fields)) continue;
            foreach (var (field, kids) in fields)
            {
                // An ignored owning field means we don't support what it owns: don't compare those objects.
                if (blacklist.Match(info.Class, field, model) is not null) continue;
                foreach (var kid in kids) queue.Enqueue(kid);
            }
        }
        return scope;
    }

    /// <summary>
    /// The FwData bridge recreates some objects MiniLcm doesn't model one-to-one (lexeme form allomorphs, MSAs,
    /// LexEntryRefs, CmFiles) with new guids. For classes marked <c>Class.(guid)</c> in the blacklist, pair an
    /// unmatched original object with an unmatched round-tripped one when matched owners hold them in the same
    /// field: atomic fields (owning or reference) first, so a sense's MSA reference wins over guessing within
    /// the entry's MSA collection; then owning vectors, in order, per class. Their contents are then compared
    /// like any other object, and a wrong pairing shows up as field diffs.
    /// </summary>
    private void PairUnstableGuids(FwDataIndex origIndex, FwDataIndex rtIndex,
        Dictionary<Guid, XElement> orig, Dictionary<Guid, XElement> rt, Dictionary<Guid, Guid> aliases)
    {
        var matchedRt = new HashSet<Guid>(aliases.Values);
        var pairs = new List<(Guid Orig, Guid Rt)>(aliases.Select(a => (a.Key, a.Value)));
        foreach (var guid in orig.Keys)
        {
            if (aliases.ContainsKey(guid) || !rt.ContainsKey(guid)) continue;
            matchedRt.Add(guid);
            pairs.Add((guid, guid));
        }

        bool Unstable(Guid g, FwDataIndex index) => blacklist.Match(index.Objects[g].Class, "(guid)", model) is not null;
        bool OrigUnmatched(Guid g) => orig.ContainsKey(g) && !aliases.ContainsKey(g) && !rt.ContainsKey(g) && Unstable(g, origIndex);
        bool RtUnmatched(Guid g) => rt.ContainsKey(g) && !matchedRt.Contains(g) && !orig.ContainsKey(g) && Unstable(g, rtIndex);
        void Pair(Guid o, Guid r, List<(Guid, Guid)> added)
        {
            aliases[o] = r;
            matchedRt.Add(r);
            added.Add((o, r));
        }

        foreach (var vectors in new[] { false, true })
        {
            var queue = new List<(Guid Orig, Guid Rt)>(pairs);
            while (queue.Count > 0)
            {
                var added = new List<(Guid, Guid)>();
                foreach (var (o, r) in queue)
                {
                    var origElement = orig.GetValueOrDefault(o);
                    var rtElement = rt.GetValueOrDefault(r);
                    if (origElement is null || rtElement is null) continue;
                    var cls = origIndex.Objects[o].Class;
                    var rtFields = Fields(rtElement);
                    foreach (var field in origElement.Elements())
                    {
                        var name = FwDataFile.FieldName(field);
                        var type = model.FieldType(cls, name);
                        var isAtomic = type is CellarPropertyType.OwningAtomic or CellarPropertyType.ReferenceAtomic;
                        var isVector = type is CellarPropertyType.OwningSequence or CellarPropertyType.OwningCollection;
                        if (vectors ? !isVector : !isAtomic) continue;
                        if (!rtFields.TryGetValue(name, out var rtField)) continue;
                        var origKids = ObjsurGuids(field).Where(OrigUnmatched).ToList();
                        var rtKids = ObjsurGuids(rtField).Where(RtUnmatched).ToList();
                        if (isAtomic)
                        {
                            if (origKids is [var ok] && rtKids is [var rk]) Pair(ok, rk, added);
                            continue;
                        }
                        foreach (var byClass in origKids.GroupBy(k => origIndex.Objects[k].Class))
                        {
                            var candidates = rtKids.Where(k => rtIndex.Objects[k].Class == byClass.Key && !matchedRt.Contains(k));
                            foreach (var (ok, rk) in byClass.Zip(candidates)) Pair(ok, rk, added);
                        }
                    }
                }
                pairs.AddRange(added);
                queue = added;
            }
        }
    }

    private static IEnumerable<Guid> ObjsurGuids(XElement field) =>
        field.Elements("objsur").Select(o => Guid.Parse((string)o.Attribute("guid")!));

    /// <summary>Pairs LangProject and every object reachable from it through atomic owning fields.</summary>
    private Dictionary<Guid, Guid> Aliases(FwDataIndex orig, FwDataIndex rt)
    {
        var aliases = new Dictionary<Guid, Guid>();
        var queue = new Queue<(Guid, Guid)>([(orig.LangProject, rt.LangProject)]);
        while (queue.TryDequeue(out var pair))
        {
            var (o, r) = pair;
            if (aliases.ContainsKey(o)) continue;
            aliases[o] = r;
            if (!orig.Owned.TryGetValue(o, out var fields)) continue;
            var cls = orig.Objects[o].Class;
            foreach (var (field, kids) in fields)
            {
                if (model.FieldType(cls, field) != CellarPropertyType.OwningAtomic) continue;
                var rtKids = rt.OwnedIn(r, field);
                if (kids.Count != 1 || rtKids.Count != 1) continue;
                if (orig.Objects[kids[0]].Class != rt.Objects[rtKids[0]].Class) continue;
                queue.Enqueue((kids[0], rtKids[0]));
            }
        }
        return aliases;
    }

    private static Guid? EntryOf(FwDataIndex index, Guid guid)
    {
        Guid? current = guid;
        while (current is { } g && index.Objects.TryGetValue(g, out var info))
        {
            if (info.Class == "LexEntry") return g;
            current = info.Owner;
        }
        return null;
    }

    private void RemoveUnloadedTexts(RoundTripComparison result, string cls, Dictionary<string, XElement> fields)
    {
        if (unloadedWritingSystems is not { Count: > 0 }) return;
        foreach (var (name, field) in fields)
        {
            var unloaded = field.Elements("AUni").Where(a => unloadedWritingSystems.Contains((string?)a.Attribute("ws") ?? "") && a.Value.Length > 0).ToList();
            if (unloaded.Count == 0) continue;
            unloaded.Remove();
            var key = $"{cls}.{name}";
            result.UnloadedTexts[key] = result.UnloadedTexts.GetValueOrDefault(key) + unloaded.Count;
        }
    }

    private static Dictionary<string, XElement> Fields(XElement rt)
    {
        var fields = new Dictionary<string, XElement>();
        foreach (var field in rt.Elements()) fields[FwDataFile.FieldName(field)] = field;
        return fields;
    }

    /// <summary>
    /// Canonical string for a field value. Empty string means "no data" so that a missing element, an empty
    /// element and a default value (False, 0) all compare equal.
    /// </summary>
    internal static string Normalize(XElement? field, CellarPropertyType? type, Func<Guid, Guid> map, Func<Guid, bool> inScope)
    {
        if (field is null) return "";
        var objsurs = field.Elements("objsur").ToList();
        if (objsurs.Count > 0 || IsObjectType(type))
        {
            var guids = objsurs
                .Where(o => (string?)o.Attribute("t") != "o" || inScope(Guid.Parse((string)o.Attribute("guid")!)))
                .Select(o => map(Guid.Parse((string)o.Attribute("guid")!)).ToString());
            if (type is CellarPropertyType.OwningCollection or CellarPropertyType.ReferenceCollection)
                guids = guids.Order(StringComparer.Ordinal);
            return string.Join(", ", guids);
        }

        var children = field.Elements().ToList();
        if (children.Count == 0)
        {
            if (field.Attribute("val") is { } val)
                return val.Value.ToLowerInvariant() is "false" or "0" ? "" : val.Value.ToLowerInvariant() is "true" ? "true" : val.Value;
            return field.Value;
        }

        // liblcm writes a String custom field as <AStr>, older FLEx versions as <Str>.
        if (field.Name.LocalName == "Custom" && children is [{ Name.LocalName: "Str" } old])
            children = [new XElement("AStr", new XAttribute("ws", (string?)old.Elements("Run").FirstOrDefault()?.Attribute("ws") ?? ""), old.Nodes())];

        if (children.All(c => c.Name.LocalName is "AUni" or "AStr"))
        {
            var alternatives = children
                .Where(c => !IsEmptyString(c))
                .Select(c => (Ws: (string?)c.Attribute("ws") ?? "", Value: c.Name.LocalName == "AUni" ? c.Value : Canonical(c)))
                .OrderBy(a => a.Ws, StringComparer.Ordinal)
                .Select(a => $"{a.Ws}: {a.Value}");
            return string.Join(" | ", alternatives);
        }

        if (children is [{ Name.LocalName: "Uni" } uni]) return uni.Value;
        if (children is [{ Name.LocalName: "Str" } str]) return IsEmptyString(str) ? "" : Canonical(str);
        return string.Concat(children.Select(Canonical));
    }

    private static bool IsObjectType(CellarPropertyType? type) =>
        type is CellarPropertyType.OwningAtomic or CellarPropertyType.ReferenceAtomic
            or CellarPropertyType.OwningCollection or CellarPropertyType.ReferenceCollection
            or CellarPropertyType.OwningSequence or CellarPropertyType.ReferenceSequence;

    private static bool IsEmptyString(XElement element) =>
        element.HasElements ? element.Elements("Run").All(run => run.Value.Length == 0) : element.Value.Length == 0;

    /// <summary>
    /// Element rendered with sorted attributes and whitespace-only text dropped. Adjacent runs with the same
    /// properties are one run: the text and its formatting are the same however it's split.
    /// </summary>
    internal static string Canonical(XElement element)
    {
        var sb = new StringBuilder();
        Write(element, sb);
        return sb.ToString();

        static void Write(XElement e, StringBuilder sb)
        {
            sb.Append('<').Append(e.Name.LocalName);
            foreach (var attr in e.Attributes().OrderBy(a => a.Name.LocalName, StringComparer.Ordinal))
                sb.Append(' ').Append(attr.Name.LocalName).Append("=\"").Append(attr.Value).Append('"');
            sb.Append('>');
            foreach (var node in MergeRuns(e))
            {
                switch (node)
                {
                    case XElement child: Write(child, sb); break;
                    case XText text when !string.IsNullOrWhiteSpace(text.Value) || e.Name.LocalName == "Run": sb.Append(text.Value); break;
                }
            }
            sb.Append("</").Append(e.Name.LocalName).Append('>');
        }
    }

    private static IEnumerable<XNode> MergeRuns(XElement parent)
    {
        XElement? run = null;
        foreach (var node in parent.Nodes())
        {
            if (run is not null && node is XText gap && string.IsNullOrWhiteSpace(gap.Value)) continue;
            if (node is XElement { Name.LocalName: "Run", HasElements: false } next)
            {
                if (run is not null && Properties(run) == Properties(next))
                {
                    run = new XElement(run.Name, run.Attributes(), run.Value + next.Value);
                    continue;
                }
                if (run is not null) yield return run;
                run = next;
                continue;
            }
            if (run is not null) yield return run;
            run = null;
            yield return node;
        }
        if (run is not null) yield return run;

        static string Properties(XElement run) => Canonical(new XElement(run.Name, run.Attributes()));
    }

    private static string Truncate(string value) =>
        value.Length <= MaxValueLength ? value : value[..MaxValueLength] + $"… ({value.Length} chars)";
}
