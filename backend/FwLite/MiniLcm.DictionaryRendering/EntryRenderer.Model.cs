using System.Globalization;

namespace MiniLcm.DictionaryRendering;

// The part of the renderer that stands in for liblcm: reading a field the way FLEx's generator does (through the
// publication's filter when the model lists the field), and working out the fields liblcm computes.
public sealed partial class EntryRenderer
{
    private const int Variant = 0, ComplexForm = 1;
    private const string Questions = "???";
    private static readonly Guid MorphStem = new("d7f713e8-e8cf-11d3-9764-00c04f186933");
    private enum HeadwordVariant { Main, CrossRef }

    /// <summary>A list read through the model whose items are of different classes. FLEx neither filters nor sorts one.</summary>
    private sealed class MixedList : List<LexObject>
    {
        public MixedList(IEnumerable<LexObject> items) : base(items) { }
    }

    // ---- the publication: what it leaves out, and the homograph numbers that follow from that ----

    private void BuildPublication()
    {
        if (_publication != null)
        {
            var needle = _publication.Guid.ToString();
            foreach (var obj in _lex.Everything)
            {
                if (!obj.Fields.GetRawText().Contains(needle, StringComparison.OrdinalIgnoreCase) || !RefersTo(obj, _publication))
                    continue;
                var isEntry = _lex.IsA(obj, "LexEntry");
                if (!isEntry || _lex.Objs(obj, "DoNotPublishIn").Contains(_publication))
                {
                    _excluded.Add(obj.Guid);
                    if (isEntry)
                    {
                        foreach (var sense in _lex.Objs(obj, "Senses"))
                            ExcludeSense(sense);
                    }
                    if (_lex.IsA(obj, "LexSense"))
                        ExcludeSense(obj);
                }
                else
                {
                    _excludeAsMain.Add(obj.Guid);
                }
            }
        }

        // As FLEx does it, quirks included: entries that share a homograph number are forced in by moving the ones
        // above them up, in the order the entries are met.
        var groups = new Dictionary<string, SortedList<int, LexObject>>();
        foreach (var entry in _lex.All("LexEntry"))
        {
            if (_excluded.Contains(entry.Guid))
                continue;
            var key = HomographForm(entry) + HomographMorphOrder(MorphTypes(entry).FirstOrDefault());
            if (!groups.TryGetValue(key, out var group))
                groups[key] = group = [];
            var number = _lex.Int(entry, "HomographNumber");
            if (group.ContainsKey(number))
            {
                foreach (var fixKey in group.Keys.Reverse().ToArray())
                {
                    var above = group[fixKey];
                    if (_lex.Int(above, "HomographNumber") <= number)
                    {
                        group[fixKey + 1] = entry;
                        break;
                    }
                    group[fixKey + 1] = above;
                }
            }
            else
            {
                group.Add(number, entry);
            }
        }
        foreach (var group in groups.Values)
        {
            if (group.Values.Count(e => !_excludeAsMain.Contains(e.Guid)) <= 1)
            {
                foreach (var entry in group.Values)
                    _homographs[entry.Guid] = 0;
                continue;
            }
            var index = 1;
            foreach (var entry in group.Values)
                _homographs[entry.Guid] = _excludeAsMain.Contains(entry.Guid) ? 0 : index++;
        }
    }

    private bool RefersTo(LexObject obj, LexObject target)
    {
        foreach (var property in obj.Fields.EnumerateObject())
        {
            var definition = _lex.Field(obj.Class, property.Name);
            if (definition == null || !definition.Kind.StartsWith("Reference", StringComparison.Ordinal))
                continue;
            if (definition.IsAtomic ? _lex.Obj(obj, property.Name) == target : _lex.Objs(obj, property.Name).Contains(target))
                return true;
        }
        return false;
    }

    private void ExcludeSense(LexObject sense)
    {
        _excluded.Add(sense.Guid);
        foreach (var subsense in _lex.Objs(sense, "Senses"))
            ExcludeSense(subsense);
    }

    /// <summary>True when the publication shows this entry as an entry of its own.</summary>
    public bool IsPublished(LexObject entry) => !_excluded.Contains(entry.Guid) && !_excludeAsMain.Contains(entry.Guid);

    private bool IsExcluded(LexObject item)
    {
        if (_lex.IsA(item, "LexEntryRef"))
        {
            if (item.Owner is { } owner && _excluded.Contains(owner))
                return true;
            return !PrimarySensesOrEntries(item).Any(target => !_excluded.Contains(target.Item.Guid));
        }
        return _excluded.Contains(item.Guid);
    }

    private bool IsPublishableLexRef(LexObject reference)
    {
        var targets = _lex.Objs(reference, "Targets");
        var publishable = targets.Where(t => !_excluded.Contains(t.Guid)).ToList();
        if (publishable.Count == targets.Count)
            return true;
        if (publishable.Count < 2)
            return false;
        return MappingType(reference) is not (3 or 8 or 13) || !_excluded.Contains(targets[0].Guid);
    }

    private bool IsPublishableLexEntryRef(LexObject source, LexObject entryRef)
    {
        var owner = _lex.Owner(entryRef);
        if (owner == null || !_lex.IsA(owner, "LexEntry") || owner == source)
            return _lex.Objs(entryRef, "ComponentLexemes").Any(c => !_excluded.Contains(c.Guid));
        return _publication == null || !_lex.Objs(owner, "DoNotPublishIn").Contains(_publication);
    }

    /// <summary>What the publication's filter does to a list the model lists, by the class the field points to.</summary>
    private List<LexObject> FilterForPublication(LexObject owner, string ownerClass, string field, FieldDefinition definition, List<LexObject> items)
    {
        if (items.Count == 0)
            return items;
        if (definition.Class is "LexEntry" or "LexSense" or "LexExampleSentence"
            || (ownerClass == "LexEntryRef" && field is "ComponentLexemes" or "PrimaryLexemes")
            || (ownerClass == "LexReference" && field == "Targets")
            || (ownerClass == "LexEntry" && field == "PrimaryComponentLexemes"))
            return items.Where(item => !_excluded.Contains(item.Guid)).ToList();
        if (definition.Class == "LexReference")
            return items.Where(IsPublishableLexRef).ToList();
        if (definition.Class == "LexEntryRef")
            return items.Where(item => IsPublishableLexEntryRef(owner, item)).ToList();
        if (ownerClass == "LexEntry" && field == "PicturesOfSenses")
            return items.Where(picture => _lex.Owner(picture) is { } sense && _lex.IsA(sense, "LexSense") && !_excluded.Contains(sense.Guid)).ToList();
        return items;
    }

    // ---- reading a field as FLEx's generator does ----

    private static string PlainFieldName(string name) =>
        name.Length > 2 && name[^2..] is "OA" or "OS" or "OC" or "RA" or "RS" or "RC" ? name[..^2] : name;

    /// <summary>
    /// The read FLEx makes through the model's field list: only for a field the object's own class declares, and
    /// then through the publication's filter. False when the class declares no such field.
    /// </summary>
    private bool TryModelField(object fieldOwner, bool filtered, string fieldName, out object? value, string? ownerClassName = null)
    {
        value = null;
        LexObject obj;
        string className;
        if (fieldOwner is SenseOrEntry senseOrEntry)
        {
            obj = senseOrEntry.Item;
            var isSense = _lex.IsA(obj, "LexSense");
            if (fieldName == "HeadWordRef" && isSense)
                fieldName = "MLOwnerOutlineName";
            else if (fieldName == "EntryRefsOS" && isSense)
                obj = EntryOf(obj)!;
            className = _lex.IsA(obj, "LexEntry") ? "LexEntry" : "LexSense";
        }
        else if (fieldOwner is LexObject lexObject)
        {
            obj = lexObject;
            className = ownerClassName ?? obj.Class;
        }
        else
        {
            return false;
        }

        var definition = _lex.ExactField(className, fieldName);
        if (definition == null && className == "SenseOrEntry")
        {
            className = _lex.ExactField("LexSense", fieldName) != null ? "LexSense" : "LexEntry";
            definition = _lex.ExactField(className, fieldName);
        }
        if (definition == null)
            return false;
        if (!_lex.IsA(obj, className))
            return fieldOwner is not SenseOrEntry; // FLEx would read a field the object does not have; nothing comes of it

        if (definition.IsVector)
        {
            List<LexObject> items;
            if (definition.Virtual)
            {
                if (Computed(obj, fieldName, out var known) is not IEnumerable<LexObject> computed)
                {
                    if (!known)
                        Unsupported(obj.Class + "." + fieldName);
                    return true;
                }
                items = computed.ToList();
            }
            else
            {
                items = _lex.Objs(obj, fieldName);
            }
            if (filtered)
                items = FilterForPublication(obj, className, fieldName, definition, items);
            value = items.Count > 1 && items.Any(item => item.Class != items[0].Class) ? new MixedList(items) : items;
            return true;
        }

        switch (definition.Kind)
        {
            case "OwningAtomic":
            case "ReferenceAtomic":
                value = definition.Virtual ? Computed(obj, fieldName, out _) as LexObject : _lex.Obj(obj, fieldName);
                break;
            case "MultiString":
            case "MultiUnicode":
                if (filtered && className == "LexEntry" && fieldName is "MLHeadWord" or "HeadWordRef")
                {
                    var variant = fieldName == "MLHeadWord" ? HeadwordVariant.Main : HeadwordVariant.CrossRef;
                    value = new ComputedMultiText(ws => _homographs.TryGetValue(obj.Guid, out var number)
                        ? HeadWord(obj, ws, number, "", variant)
                        : Text.Empty);
                }
                else if (filtered && className == "LexSense" && fieldName == "MLOwnerOutlineName")
                {
                    value = new ComputedMultiText(ws => OwnerOutlineNameInPublication(obj, ws));
                }
                else if (definition.Virtual)
                {
                    value = Computed(obj, fieldName, out var known);
                    if (!known)
                        Unsupported(obj.Class + "." + fieldName);
                }
                else
                {
                    value = _lex.Multi(obj, fieldName);
                }
                break;
            case "String":
                if (definition.Virtual)
                {
                    value = filtered && className == "LexEntry" && fieldName == "HeadWord" && _homographs.TryGetValue(obj.Guid, out var number)
                        ? HeadWord(obj, _p.DefaultVernacular, number, Questions, HeadwordVariant.Main)
                        : Computed(obj, fieldName, out _);
                }
                else
                {
                    value = _lex.Txt(obj, fieldName);
                }
                break;
            case "Integer":
                value = filtered && className == "LexEntry" && fieldName == "HomographNumber" && _homographs.TryGetValue(obj.Guid, out var homograph)
                    ? homograph
                    : definition.Virtual ? Computed(obj, fieldName, out _) : _lex.Int(obj, fieldName);
                break;
            case "Time":
            case "GenDate":
                value = definition.Virtual ? null : _lex.Value(obj, fieldName, out _);
                break;
            // FLEx's read through the model has no case for the other kinds (plain text, yes/no): nothing is generated.
        }
        return true;
    }

    /// <summary>The read FLEx makes by the property's name on the object, with nothing filtered.</summary>
    private bool TryProperty(object owner, string name, out object? value)
    {
        value = null;
        if (owner is SenseOrEntry senseOrEntry)
        {
            var item = senseOrEntry.Item;
            var isEntry = _lex.IsA(item, "LexEntry");
            switch (name)
            {
                case "Item":
                    value = item;
                    return true;
                case "HeadWord":
                    value = isEntry ? EntryHeadWord(item) : OwnerOutlineName(item, _p.DefaultVernacular);
                    return true;
                case "HeadWordRef":
                    value = isEntry
                        ? new ComputedMultiText(ws => HeadWord(item, ws, _lex.Int(item, "HomographNumber"), "", HeadwordVariant.CrossRef))
                        : new ComputedMultiText(ws => OwnerOutlineName(item, ws));
                    return true;
                case "SummaryDefinition":
                    value = isEntry ? _lex.Multi(item, "SummaryDefinition") : null;
                    return true;
                case "Gloss":
                    value = isEntry ? null : _lex.Multi(item, "Gloss");
                    return true;
                case "GlossOrSummary":
                    if (isEntry)
                        value = _lex.Multi(item, "SummaryDefinition");
                    else
                        value = MagicAlternative(_lex.Multi(item, "Gloss").Get, Magic.FirstAnalysis).Text.IsEmpty ? _lex.Multi(item, "Definition") : _lex.Multi(item, "Gloss");
                    return true;
                case "PrimaryEntryRefs":
                    value = _lex.Objs(isEntry ? item : EntryOf(item), "EntryRefs");
                    return true;
                case "DialectLabelsRS":
                    value = isEntry ? _lex.Objs(item, "DialectLabels") : DialectLabelsSenseOrEntry(item);
                    return true;
                default:
                    return false;
            }
        }
        if (owner is not LexObject obj)
            return false;

        var computed = Computed(obj, name, out var known);
        if (known)
        {
            value = computed;
            return true;
        }
        var plain = PlainFieldName(name);
        var definition = _lex.Field(obj.Class, plain);
        if (definition != null && !definition.Virtual && SuffixFor(definition.Kind) == name[plain.Length..])
        {
            value = definition.Kind == "String" ? _lex.Txt(obj, plain) : _lex.Value(obj, plain, out _);
            return true;
        }
        Unsupported(obj.Class + "." + name);
        return false;
    }

    private static string SuffixFor(string kind) => kind switch
    {
        "OwningAtomic" => "OA",
        "OwningSequence" => "OS",
        "OwningCollection" => "OC",
        "ReferenceAtomic" => "RA",
        "ReferenceSequence" => "RS",
        "ReferenceCollection" => "RC",
        _ => "",
    };

    // ---- the fields liblcm works out ----

    /// <summary>A computed property of liblcm's classes, by name. Nothing here knows about the publication.</summary>
    private object? Computed(LexObject obj, string name, out bool known)
    {
        known = true;
        if (name == "Owner")
            return _lex.Owner(obj);
        if (_lex.IsA(obj, "LexEntry"))
        {
            switch (name)
            {
                case "MLHeadWord":
                    return new ComputedMultiText(ws => HeadWord(obj, ws, _lex.Int(obj, "HomographNumber"), "", HeadwordVariant.Main));
                case "HeadWordRef":
                    return new ComputedMultiText(ws => HeadWord(obj, ws, _lex.Int(obj, "HomographNumber"), "", HeadwordVariant.CrossRef));
                case "HeadWord":
                    return EntryHeadWord(obj);
                case "HomographForm":
                    return HomographForm(obj);
                case "VisibleComplexFormBackRefs":
                    return VisibleComplexFormBackRefs(obj);
                case "ComplexFormsNotSubentries":
                    return VisibleComplexFormBackRefs(obj).Where(r => !_lex.Objs(r, "PrimaryLexemes").Contains(obj)).ToList();
                case "Subentries":
                    return Subentries(obj);
                case "VisibleVariantEntryRefs":
                    return EntryRefs(obj, Variant).Where(r => _lex.Int(r, "HideMinorEntry") == 0).ToList();
                case "VisibleEntryRefs":
                    return _lex.Objs(obj, "EntryRefs").Where(r => _lex.Int(r, "HideMinorEntry") == 0).ToList();
                case "VariantFormEntryBackRefs":
                    return VariantFormEntryBackRefs(obj);
                case "ComplexFormEntryRefs":
                    return EntryRefs(obj, ComplexForm);
                case "VariantEntryRefs":
                    return EntryRefs(obj, Variant);
                case "PicturesOfSenses":
                    return _lex.Objs(obj, "Senses").SelectMany(sense => _lex.Objs(sense, "Pictures")).ToList();
                case "MinimalLexReferences":
                    return MinimalLexReferences(obj);
                case "MorphTypes":
                    return MorphTypes(obj);
                case "AllSenses":
                    return AllSenses(obj);
                case "PublishAsMinorEntry":
                    return PublishAsMinorEntry(obj);
            }
        }
        else if (_lex.IsA(obj, "LexSense"))
        {
            switch (name)
            {
                case "MLOwnerOutlineName":
                    return new ComputedMultiText(ws => OwnerOutlineName(obj, ws));
                case "OwnerOutlineName":
                    return OwnerOutlineName(obj, _p.DefaultVernacular);
                case "VisibleComplexFormBackRefs":
                    return VisibleComplexFormBackRefs(obj);
                case "ComplexFormsNotSubentries":
                    return VisibleComplexFormBackRefs(obj).Where(r => !_lex.Objs(r, "PrimaryLexemes").Contains(obj)).ToList();
                case "Subentries":
                    return Subentries(obj);
                case "VariantFormEntryBackRefs":
                    return VariantFormEntryBackRefs(obj);
                case "LexSenseReferences":
                    return _lex.Referrers(obj, "LexReference", "Targets").ToList();
                case "MinimalLexReferences":
                    return MinimalLexReferences(obj);
                case "Entry":
                case "OwningEntry":
                    return EntryOf(obj);
                case "DialectLabelsSenseOrEntry":
                    return DialectLabelsSenseOrEntry(obj);
                case "AllSenses":
                    return AllSenses(obj);
            }
        }
        else if (_lex.IsA(obj, "LexEntryRef"))
        {
            switch (name)
            {
                case "OwningEntry":
                    return _lex.Owner(obj);
                case "EntryTypes":
                    return _lex.Objs(obj, "VariantEntryTypes").Concat(_lex.Objs(obj, "ComplexEntryTypes")).ToList();
                case "ConfigReferencedEntries":
                    return _lex.Objs(obj, "ComponentLexemes").Select(target => new SenseOrEntry(target)).ToList();
                case "PrimarySensesOrEntries":
                    return PrimarySensesOrEntries(obj);
                case "PrimaryEntryRoots":
                    return PrimaryEntryRoots(obj).ToList();
                case "NonTrivialEntryRoots":
                    return NonTrivialEntryRoots(obj);
                case "VariantEntryDialectLabels":
                    return _lex.Objs(_lex.Owner(obj), "DialectLabels");
                case "ExampleSentences":
                    return _lex.Objs(_lex.Owner(obj), "Senses").SelectMany(sense => _lex.Objs(sense, "Examples")).ToList();
                case "HeadWord":
                    return _lex.Owner(obj) is { } owner ? EntryHeadWord(owner) : Text.Empty;
            }
        }
        else if (_lex.IsA(obj, "LexReference"))
        {
            switch (name)
            {
                case "OwnerType":
                    return _lex.Owner(obj);
                case "ConfigTargets":
                    return ConfigTargets(obj);
            }
        }
        else if (_lex.IsA(obj, "MoMorphSynAnalysis"))
        {
            switch (name)
            {
                case "MLPartOfSpeech":
                    return new ComputedMultiText(ws => PartOfSpeech(obj, ws));
                case "Slots":
                    return obj.Class == "MoInflAffMsa" ? _lex.Objs(obj, "Slots") : new List<LexObject>();
                case "MorphTypes":
                    return obj.Class is "MoDerivAffMsa" or "MoInflAffMsa" or "MoUnclassifiedAffixMsa" ? MorphTypes(_lex.Owner(obj)) : new List<LexObject>();
            }
        }
        known = false;
        return null;
    }

    private LexObject? EntryOf(LexObject? sense)
    {
        while (sense != null && !_lex.IsA(sense, "LexEntry"))
            sense = _lex.Owner(sense);
        return sense;
    }

    private List<LexObject> EntryRefs(LexObject entry, int type) =>
        _lex.Objs(entry, "EntryRefs").Where(r => _lex.Int(r, "RefType") == type).ToList();

    private bool PublishAsMinorEntry(LexObject entry) => _lex.Objs(entry, "EntryRefs").Any(r => _lex.Int(r, "HideMinorEntry") == 0);

    private List<LexObject> AllSenses(LexObject owner)
    {
        var all = new List<LexObject>();
        foreach (var sense in _lex.Objs(owner, "Senses"))
        {
            all.Add(sense);
            all.AddRange(AllSenses(sense));
        }
        return all;
    }

    private List<LexObject> MorphTypes(LexObject? entry)
    {
        var types = new List<LexObject>();
        if (_lex.Obj(_lex.Obj(entry, "LexemeForm"), "MorphType") is { } lexemeType)
            types.Add(lexemeType);
        foreach (var form in Enumerable.Reverse(_lex.Objs(entry, "AlternateForms")))
        {
            if (_lex.Obj(form, "MorphType") is { } type && !types.Contains(type))
                types.Add(type);
        }
        return types;
    }

    private int HomographMorphOrder(LexObject? morphType) =>
        _lex.Int(morphType ?? _lex.Get(MorphStem), "SecondaryOrder");

    private List<LexObject> DialectLabelsSenseOrEntry(LexObject sense)
    {
        var own = _lex.Objs(sense, "DialectLabels");
        return own.Count == 0 ? _lex.Objs(EntryOf(sense), "DialectLabels") : own;
    }

    /// <summary>The order a person set by hand for one of an object's sorted lists, if they set one.</summary>
    private LexObject? VirtualOrdering(LexObject parent, string field)
    {
        _virtualOrderings ??= _lex.All("VirtualOrdering").ToLookup(o => (_lex.Obj(o, "Source")?.Guid ?? Guid.Empty, _lex.Str(o, "Field") ?? ""));
        return _virtualOrderings[(parent.Guid, field)].FirstOrDefault();
    }

    private ILookup<(Guid, string), LexObject>? _virtualOrderings;

    /// <summary>The hand-set order first, leaving out what is no longer in the list; then the rest in the order given.</summary>
    private List<LexObject> InVirtualOrder(LexObject parent, string field, List<LexObject> sorted)
    {
        if (VirtualOrdering(parent, field) is not { } ordering)
            return sorted;
        var items = _lex.Objs(ordering, "Items");
        var result = items.Where(sorted.Contains).ToList();
        result.AddRange(sorted.Where(item => !items.Contains(item)));
        return result;
    }

    private List<LexObject> VisibleComplexFormBackRefs(LexObject entryOrSense) =>
        InVirtualOrder(entryOrSense, "VisibleComplexFormBackRefs", _lex.Referrers(entryOrSense, "LexEntryRef", "ShowComplexFormsIn")
            .Where(r => _lex.Int(r, "RefType") == ComplexForm)
            .OrderBy(r => HeadWordText(_lex.Owner(r)), _collator)
            .ToList());

    private List<LexObject> Subentries(LexObject entryOrSense)
    {
        var sorted = _lex.Referrers(entryOrSense, "LexEntryRef", "PrimaryLexemes")
            .Where(r => _lex.Int(r, "RefType") == ComplexForm)
            .Select(r => _lex.Owner(r)!)
            .Distinct()
            .OrderBy(HeadWordText, _collator)
            .ToList();
        return _lex.IsA(entryOrSense, "LexEntry") ? InVirtualOrder(entryOrSense, "Subentries", sorted) : sorted;
    }

    private List<LexObject> VariantFormEntryBackRefs(LexObject entryOrSense) =>
        _lex.Referrers(entryOrSense, "LexEntryRef", "ComponentLexemes").Where(r => _lex.Int(r, "RefType") == Variant).ToList();

    private List<LexObject> MinimalLexReferences(LexObject entryOrSense) =>
        _lex.Referrers(entryOrSense, "LexReference", "Targets")
            .Where(r => MappingType(r) is 4 or 9 or 14 || _lex.Objs(r, "Targets").Count > 1)
            .ToList();

    private int MappingType(LexObject reference) => _lex.Int(_lex.Owner(reference), "MappingType");
    private static bool IsAsymmetric(int mappingType) => mappingType is 2 or 3 or 7 or 8 or 12 or 13 or 15 or 16 or 17;
    private static bool IsUnidirectional(int mappingType) => mappingType is 15 or 16 or 17;
    private static bool IsSequence(int mappingType) => mappingType is 4 or 9 or 14;

    private List<SenseOrEntry> ConfigTargets(LexObject reference) =>
        _lex.Objs(reference, "Targets").Select(target => new SenseOrEntry(target)).ToList();

    private List<SenseOrEntry> PrimarySensesOrEntries(LexObject entryRef)
    {
        if (_lex.Int(entryRef, "RefType") != ComplexForm)
            return _lex.Objs(entryRef, "ComponentLexemes").Select(target => new SenseOrEntry(target)).ToList();
        var primary = _lex.Objs(entryRef, "PrimaryLexemes");
        if (primary.Count == 0)
            primary = _lex.Objs(entryRef, "ShowComplexFormsIn");
        return primary.Select(target => new SenseOrEntry(target)).ToList();
    }

    private IEnumerable<LexObject> PrimaryEntryRoots(LexObject entryRef, int depth = 0)
    {
        if (_lex.Int(entryRef, "RefType") != ComplexForm || depth > 20)
            yield break;
        foreach (var item in _lex.Objs(entryRef, "PrimaryLexemes"))
        {
            var entry = EntryOf(item);
            if (entry == null)
                continue;
            var complex = EntryRefs(entry, ComplexForm);
            if (complex.Count == 0)
            {
                yield return entry;
            }
            else
            {
                foreach (var root in PrimaryEntryRoots(complex[0], depth + 1))
                    yield return root;
            }
        }
    }

    private List<LexObject> NonTrivialEntryRoots(LexObject entryRef)
    {
        var roots = PrimaryEntryRoots(entryRef).ToList();
        var components = _lex.Objs(entryRef, "ComponentLexemes");
        if (roots.Count != components.Count)
            return roots;
        for (var i = 0; i < roots.Count; i++)
        {
            if (roots[i] != components[i] && !(_lex.IsA(components[i], "LexSense") && EntryOf(components[i]) == roots[i]))
                return roots;
        }
        return [];
    }

    private int SortKey2(LexObject obj)
    {
        if (_lex.IsA(obj, "LexEntryRef"))
            return _lex.Owner(obj) is { } owner ? SortKey2(owner) : 0;
        if (_lex.IsA(obj, "LexEntry"))
            return _lex.Int(_lex.Obj(_lex.Obj(obj, "LexemeForm"), "MorphType"), "SecondaryOrder") * 1024 + _lex.Int(obj, "HomographNumber");
        if (_lex.IsA(obj, "MoForm"))
            return _lex.Int(_lex.Obj(obj, "MorphType"), "SecondaryOrder") * 1024;
        return 0;
    }

    // ---- headwords ----

    private static bool IsAudio(string ws) => ws.Contains("-Zxxx-", StringComparison.Ordinal) && ws.Contains("audio", StringComparison.Ordinal);

    private string ShortName(LexObject entry, string ws, string defaultForm)
    {
        var citation = _lex.Multi(entry, "CitationForm").Get(ws).Plain;
        if (citation.Length != 0)
            return citation;
        var lexeme = _lex.Multi(_lex.Obj(entry, "LexemeForm"), "Form").Get(ws).Plain;
        if (lexeme.Length != 0)
            return lexeme;
        var alternate = _lex.Multi(_lex.Objs(entry, "AlternateForms").FirstOrDefault(), "Form").Get(ws).Plain;
        return alternate.Length != 0 ? alternate : defaultForm;
    }

    private string HomographForm(LexObject entry) => ShortName(entry, _p.DefaultVernacular, Questions);

    private string CitationFormWithAffixType(LexObject entry, string ws, string defaultForm)
    {
        var form = ShortName(entry, ws, defaultForm);
        if (form.Length == 0)
            return "";
        if (IsAudio(ws) || _lex.Multi(entry, "CitationForm").Get(ws).Plain.Length != 0)
            return form;
        var lexemeForm = _lex.Obj(entry, "LexemeForm");
        if (lexemeForm == null)
            return form;
        var morphType = _lex.Obj(lexemeForm, "MorphType");
        return _lex.Str(morphType, "Prefix") + form + _lex.Str(morphType, "Postfix");
    }

    private bool ShowHomographNumber(HeadwordVariant variant) =>
        _p.Homographs.ShowNumberMain && (variant == HeadwordVariant.Main || _p.Homographs.ShowNumberCrossRef);

    private bool ShowSenseNumber(HeadwordVariant variant) => ShowHomographNumber(variant) && _p.Homographs.ShowSenseNumberCrossRef;

    private string HomographNumberWs => string.IsNullOrEmpty(_p.Homographs.WritingSystem) ? _p.DefaultVernacular : _p.Homographs.WritingSystem;

    private string CustomDigits(string number)
    {
        var custom = _p.Homographs.CustomNumbers;
        if (custom.Count == 10)
        {
            for (var i = 0; i < 10; i++)
                number = number.Replace(i.ToString(CultureInfo.InvariantCulture), custom[i]);
        }
        return number;
    }

    private void AddHeadWord(TextBuilder builder, LexObject entry, string ws, int homograph, string defaultForm, HeadwordVariant variant)
    {
        var form = CitationFormWithAffixType(entry, ws, defaultForm);
        if (form.Length == 0)
            return;
        if (IsAudio(ws))
        {
            builder.Append(form, ws);
            return;
        }
        var number = homograph > 0 && ShowHomographNumber(variant) ? CustomDigits(homograph.ToString(CultureInfo.InvariantCulture)) : null;
        if (_p.Homographs.NumberBefore)
            builder.Append(number, HomographNumberWs, "Homograph-Number");
        builder.Append(form, ws);
        if (!_p.Homographs.NumberBefore)
            builder.Append(number, HomographNumberWs, "Homograph-Number");
    }

    private Text HeadWord(LexObject entry, string ws, int homograph, string defaultForm, HeadwordVariant variant)
    {
        var builder = new TextBuilder();
        AddHeadWord(builder, entry, ws, homograph, defaultForm, variant);
        return builder.ToText();
    }

    private Text EntryHeadWord(LexObject entry) =>
        HeadWord(entry, _p.DefaultVernacular, _lex.Int(entry, "HomographNumber"), Questions, HeadwordVariant.Main);

    private string HeadWordText(LexObject? entry)
    {
        if (entry == null)
            return "";
        if (!_headwordText.TryGetValue(entry.Guid, out var text))
            _headwordText[entry.Guid] = text = EntryHeadWord(entry).Plain;
        return text;
    }

    /// <summary>liblcm's own name for a sense in a cross-reference: the headword, then the sense's number.</summary>
    private Text OwnerOutlineName(LexObject sense, string ws)
    {
        var entry = EntryOf(sense);
        if (entry == null)
            return Text.Empty;
        var builder = new TextBuilder();
        AddHeadWord(builder, entry, ws, _lex.Int(entry, "HomographNumber"), "", HeadwordVariant.CrossRef);
        var senses = _lex.Objs(entry, "Senses");
        var moreThanOne = senses.Count > 1 || (senses.Count == 1 && _lex.Objs(senses[0], "Senses").Count > 0);
        if (ShowSenseNumber(HeadwordVariant.CrossRef) && moreThanOne)
        {
            var number = FormatSenseNumber(sense);
            if (number.Length != 0)
            {
                // The space goes in with whatever was being written: the headword, or after a homograph number a run of its own.
                var before = builder.ToText().Runs.LastOrDefault();
                builder.Append(" ", before == null ? ws : before.Style == null ? before.Ws : HomographNumberWs);
            }
            var numberWs = string.IsNullOrEmpty(_p.Homographs.WritingSystem) ? _p.DefaultAnalysis : _p.Homographs.WritingSystem;
            builder.Append(number, numberWs, "Sense-Reference-Number");
        }
        return builder.ToText();
    }

    private string FormatSenseNumber(LexObject sense)
    {
        var owner = _lex.Owner(sense);
        if (owner == null)
            return "";
        var index = CustomDigits((_lex.Objs(owner, "Senses").IndexOf(sense) + 1).ToString(CultureInfo.InvariantCulture));
        return _lex.IsA(owner, "LexEntry") ? index : FormatSenseNumber(owner) + "." + index;
    }

    /// <summary>The same name as FLEx's publication filter writes it: its own homograph number, and the sense's place among the senses the publication shows.</summary>
    private Text OwnerOutlineNameInPublication(LexObject sense, string ws)
    {
        var entry = EntryOf(sense);
        if (entry == null)
            return Text.Empty;
        var homograph = _homographs.TryGetValue(entry.Guid, out var number) ? number : _lex.Int(entry, "HomographNumber");
        var builder = new TextBuilder();
        AddHeadWord(builder, entry, ws, homograph, "", HeadwordVariant.CrossRef);
        var senses = PublishedSenses(entry);
        var moreThanOne = senses.Count > 1 || (senses.Count == 1 && PublishedSenses(senses[0]).Count > 0);
        if (ShowSenseNumber(HeadwordVariant.CrossRef) && moreThanOne)
            builder.Append(" " + OutlineNumber(sense), _p.DefaultAnalysis, "Sense-Reference-Number");
        return builder.ToText();
    }

    private List<LexObject> PublishedSenses(LexObject owner) =>
        _lex.Objs(owner, "Senses").Where(sense => !_excluded.Contains(sense.Guid)).ToList();

    /// <summary>A sense's outline number, 2.1 for the first subsense of the second sense, counting only what the publication shows.</summary>
    private string OutlineNumber(LexObject sense)
    {
        var number = "";
        for (var target = sense; target.OwnerField == "Senses" && _lex.Owner(target) is { } owner; target = owner)
        {
            var index = (PublishedSenses(owner).IndexOf(target) + 1).ToString(CultureInfo.InvariantCulture);
            number = number.Length == 0 ? index : index + "." + number;
            if (!_lex.IsA(owner, "LexSense"))
                break;
        }
        return number;
    }

    // ---- grammatical info ----

    private Text PartOfSpeech(LexObject msa, string ws)
    {
        if (msa.Class == "MoDerivAffMsa")
        {
            var from = _lex.Obj(msa, "FromPartOfSpeech");
            var to = _lex.Obj(msa, "ToPartOfSpeech");
            if (from == null && to == null)
                return Text.Empty;
            return new TextBuilder()
                .Append(from != null ? Abbreviation(from, ws) : Text.Of(Questions, _p.UserWritingSystem))
                .Append(" > ", _p.UserWritingSystem)
                .Append(to != null ? Abbreviation(to, ws) : Text.Of(Questions, _p.UserWritingSystem))
                .ToText();
        }
        return _lex.Obj(msa, "PartOfSpeech") is { } pos ? Abbreviation(pos, ws) : Text.Empty;
    }

    private Text Abbreviation(LexObject possibility, string ws)
    {
        var abbreviation = _lex.Multi(possibility, "Abbreviation");
        var text = abbreviation.Get(ws);
        return text.IsEmpty ? BestOrNotFound(abbreviation.Get, Magic.FirstAnalysisOrVernacular) : text;
    }

    // ---- writing systems ----

    private enum Magic
    {
        None, Analysis, Vernacular, AllAnalysis, AllVernacular, AnalysisVernacular, VernacularAnalysis, FirstAnalysis, FirstVernacular,
        FirstAnalysisOrVernacular, FirstVernacularOrAnalysis, Pronunciation, FirstPronunciation, AllPronunciation, Reversal, AllReversal,
        VernacularInParagraph, FirstVernacularOrNamed,
    }

    private static Magic MagicFromName(string name) => name switch
    {
        "analysis" => Magic.Analysis,
        "vernacular" => Magic.Vernacular,
        "all vernacular" => Magic.AllVernacular,
        "all analysis" => Magic.AllAnalysis,
        "analysis vernacular" => Magic.AnalysisVernacular,
        "vernacular analysis" => Magic.VernacularAnalysis,
        "best analysis" => Magic.FirstAnalysis,
        "best vernacular" => Magic.FirstVernacular,
        "best analorvern" => Magic.FirstAnalysisOrVernacular,
        "best vernoranal" => Magic.FirstVernacularOrAnalysis,
        "pronunciation" => Magic.Pronunciation,
        "best pronunciation" => Magic.FirstPronunciation,
        "all pronunciation" => Magic.AllPronunciation,
        "reversal" => Magic.Reversal,
        "all reversal" => Magic.AllReversal,
        "vern in para" => Magic.VernacularInParagraph,
        "best vernornamed" => Magic.FirstVernacularOrNamed,
        _ => Magic.None,
    };

    private bool IsKnownWs(string ws) => _ws.ContainsKey(ws);
    private bool IsRightToLeft(string ws) => _ws.TryGetValue(ws, out var facts) && facts.RightToLeft;

    private static (Text Text, string? Ws) FirstWith(Func<string, Text> get, params IEnumerable<string>[] lists)
    {
        foreach (var list in lists)
        {
            foreach (var ws in list)
            {
                var text = get(ws);
                if (!text.IsEmpty)
                    return (text, ws);
            }
        }
        return (Text.Empty, null);
    }

    /// <summary>liblcm's GetMagicStringAlt: the alternative a general writing-system name such as "best analysis" stands for.</summary>
    private (Text Text, string? Ws) MagicAlternative(Func<string, Text> get, Magic magic)
    {
        string[] user = [_p.UserWritingSystem, "en"];
        (Text, string?) Or((Text Text, string? Ws) found, string fallback) => found.Ws != null ? found : (get(fallback), fallback);
        switch (magic)
        {
            case Magic.Analysis:
            case Magic.AllAnalysis:
            case Magic.AnalysisVernacular:
            case Magic.AllReversal:
                return (get(_p.DefaultAnalysis), _p.DefaultAnalysis);
            case Magic.Vernacular:
            case Magic.AllVernacular:
            case Magic.VernacularAnalysis:
            case Magic.VernacularInParagraph:
                return (get(_p.DefaultVernacular), _p.DefaultVernacular);
            case Magic.FirstAnalysis:
                return Or(FirstWith(get, _p.CurrentAnalysis, _p.Analysis, user), _p.DefaultAnalysis);
            case Magic.FirstVernacular:
            case Magic.FirstVernacularOrNamed:
                return Or(FirstWith(get, _p.CurrentVernacular, _p.Vernacular, user), _p.DefaultVernacular);
            case Magic.FirstAnalysisOrVernacular:
                return FirstWith(get, _p.CurrentAnalysis, _p.CurrentVernacular, _p.Analysis, _p.Vernacular, user);
            case Magic.FirstVernacularOrAnalysis:
                return FirstWith(get, _p.CurrentVernacular, _p.CurrentAnalysis, _p.Vernacular, _p.Analysis, user);
            case Magic.Pronunciation:
            case Magic.FirstPronunciation:
                return FirstWith(get, _p.CurrentPronunciation);
            case Magic.Reversal:
                return Or(FirstWith(get, _p.CurrentAnalysis), _p.DefaultAnalysis);
            default:
                return (Text.Empty, null);
        }
    }

    /// <summary>liblcm's GetAlternativeOrBestTss for a general writing-system name: that alternative, or failing it the best there is.</summary>
    private (Text Text, string? Ws) BestAlternative(MultiText multi, Magic magic)
    {
        var found = MagicAlternative(multi.Get, magic);
        if (found.Text.IsEmpty && magic != Magic.FirstAnalysisOrVernacular)
            found = MagicAlternative(multi.Get, Magic.FirstAnalysisOrVernacular);
        return found;
    }

    /// <summary>liblcm's BestAnalysisAlternative and its kin: never empty, three asterisks when there is nothing.</summary>
    private Text BestOrNotFound(Func<string, Text> get, Magic magic)
    {
        var found = MagicAlternative(get, magic);
        return found.Text.IsEmpty ? Text.Of("***", _p.UserWritingSystem) : found.Text;
    }

    /// <summary>liblcm's InterpretWsLabel: the one writing system a general name stands for when the string is a computed one.</summary>
    private string InterpretWsLabel(string label, Func<string, Text> get)
    {
        string[] user = [_p.UserWritingSystem, "en"];
        switch (label)
        {
            case "vernacular":
                return _p.DefaultVernacular;
            case "analysis":
                return _p.DefaultAnalysis;
            case "best analysis":
                return FirstWith(get, _p.CurrentAnalysis, _p.Analysis, user).Ws ?? _p.DefaultAnalysis;
            case "best vernacular":
                return FirstWith(get, _p.CurrentVernacular, _p.Vernacular, user).Ws ?? _p.DefaultVernacular;
            case "best analorvern":
                return MagicAlternative(get, Magic.FirstAnalysisOrVernacular).Ws ?? _p.UserWritingSystem;
            case "best vernoranal":
                return MagicAlternative(get, Magic.FirstVernacularOrAnalysis).Ws ?? _p.UserWritingSystem;
            case "pronunciation":
            case "all pronunciation":
                return _p.DefaultPronunciation;
            case "analysis vernacular":
                return !get(_p.DefaultAnalysis).IsEmpty ? _p.DefaultAnalysis : !get(_p.DefaultVernacular).IsEmpty ? _p.DefaultVernacular : _p.DefaultAnalysis;
            case "vernacular analysis":
                return !get(_p.DefaultVernacular).IsEmpty ? _p.DefaultVernacular : !get(_p.DefaultAnalysis).IsEmpty ? _p.DefaultAnalysis : _p.DefaultVernacular;
            default:
                return IsKnownWs(label) ? label : _p.UserWritingSystem;
        }
    }

    /// <summary>The writing systems a general name lists, for picking the first as a language attribute.</summary>
    private List<string> WritingSystemList(Magic magic) => magic switch
    {
        Magic.Vernacular or Magic.AllVernacular => _p.CurrentVernacular,
        Magic.AnalysisVernacular or Magic.VernacularAnalysis => _p.CurrentVernacular.Concat(_p.CurrentAnalysis).Distinct().ToList(),
        Magic.AllPronunciation => _p.CurrentPronunciation,
        _ => _p.CurrentAnalysis,
    };
}
