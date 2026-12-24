using System.Security.Cryptography;
using System.Text;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;

namespace MiniLcm.DictionaryRendering;

/// <summary>
/// Builds the renderer's <see cref="Lexicon"/> from MiniLcm: every object under its liblcm class, with the stored
/// fields MiniLcm can fill under their liblcm names. A field MiniLcm does not have is left out of the object, so a
/// render that reads it counts it in <see cref="Lexicon.MissingFields"/> instead of quietly treating it as empty.
/// </summary>
/// <remarks>
/// It reads FieldWorks projects only (<see cref="IFieldWorksReadApi"/>). Some liblcm objects have no counterpart even in
/// the FieldWorks types and are made up here (the lists, a picture's file). Their guids are derived from their owner's, so they are stable
/// but are not the guids FLEx has. Where MiniLcm's shape is coarser than liblcm's, the guess made is named in
/// <see cref="Gaps"/>, with what MiniLcm does not give at all.
/// </remarks>
public static class MiniLcmLexicon
{
    /// <summary>The guid of the made-up LexDb that owns the lists.</summary>
    public static readonly Guid LexDb = new("6f8a5bcf-6a0a-4b2e-9e1c-1b7d0f2a4c01");

    /// <summary>
    /// Where MiniLcm's data is coarser than liblcm's and this reader guesses, and what it leaves out whole. A stored field
    /// MiniLcm lacks is not listed: a render counts each read of one.
    /// </summary>
    public static readonly IReadOnlyList<string> Gaps =
    [
        "lexicon: audio (MiniLcm gives a media URI where FLEx stores a file name)",
        "lexicon: orders set by hand for a list FLEx sorts (VirtualOrdering)",
        "lexicon: custom fields that hold a date or several paragraphs",
    ];

    public static async Task<Lexicon> Read(IMiniLcmReadApi api)
    {
        var fieldWorks = ProjectFactsReader.FieldWorks(api);
        var customFields = await fieldWorks.GetCustomFieldDefinitions().ToListAsync();
        var builder = new Builder
        {
            CustomFields = customFields
                .Where(definition => CustomFieldKinds.ContainsKey(definition.Id.Type) && definition.Id.Type != CustomFieldType.Date)
                .ToLookup(definition => definition.EntityType, definition => definition.Id),
        };
        var morphTypes = await api.GetMorphTypes().ToListAsync();
        builder.List("MorphTypes", "MoMorphType", morphTypes, type => new()
        {
            ["Name"] = Multi(type.Name),
            ["Abbreviation"] = Multi(type.Abbreviation),
            ["Description"] = Multi(type.Description),
            ["Prefix"] = type.Prefix,
            ["Postfix"] = type.Postfix,
            ["SecondaryOrder"] = type.SecondaryOrder,
        }, type => type.Id);
        var partsOfSpeech = (await api.GetPartsOfSpeech().ToListAsync()).Cast<FwPartOfSpeech>().OrderBy(pos => pos.Index).ToList();
        builder.List("PartsOfSpeech", "PartOfSpeech", partsOfSpeech, pos => new()
        {
            ["Name"] = Multi(pos.Name),
            ["Abbreviation"] = Multi(pos.Abbreviation),
        }, pos => pos.Id, pos => pos.ParentId);
        var semanticDomains = (await api.GetSemanticDomains().ToListAsync()).Cast<FwSemanticDomain>().OrderBy(domain => domain.Index).ToList();
        builder.List("SemanticDomainList", "CmSemanticDomain", semanticDomains, domain => new()
        {
            ["Name"] = Multi(domain.Name),
            ["Abbreviation"] = Multi(domain.Abbreviation),
            ["Description"] = Multi(domain.Description),
        }, domain => domain.Id, domain => domain.ParentId);
        builder.List("ComplexEntryTypes", "LexEntryType", (await api.GetComplexFormTypes().ToListAsync()).Cast<FwComplexFormType>().ToList(), type => new()
        {
            ["Name"] = Multi(type.Name),
            ["Abbreviation"] = Multi(type.Abbreviation),
            ["ReverseName"] = Multi(type.ReverseName),
            ["ReverseAbbr"] = Multi(type.ReverseAbbr),
        }, type => type.Id, type => type.ParentId);
        builder.VariantTypes(await fieldWorks.GetFwVariantTypes().ToListAsync());
        foreach (var kind in Enum.GetValues<FwPossibilityListKind>())
        {
            if (await fieldWorks.GetPossibilities(kind) is { } items)
                builder.Possibilities(kind.ToString(), "CmPossibility", items);
        }
        builder.Relations(await fieldWorks.GetLexicalRelationTypes().ToListAsync());

        var schema = new Dictionary<string, ClassDefinition>(Lexicon.BakedSchema());
        foreach (var fields in customFields.GroupBy(definition => LcmClasses[definition.EntityType]))
        {
            // A copy: the baked schema is shared by every project.
            var definition = new ClassDefinition { Base = schema[fields.Key].Base, Fields = new(schema[fields.Key].Fields) };
            foreach (var field in fields)
            {
                if (CustomFieldKinds.TryGetValue(field.Id.Type, out var fieldKind))
                    definition.Fields[field.Id.Name] = new FieldDefinition(fieldKind, field.ListId is null ? null : "CmPossibility", Custom: true, Virtual: false);
            }
            schema[fields.Key] = definition;
        }
        foreach (var listId in customFields.Select(definition => definition.ListId).OfType<Guid>().Distinct())
        {
            if (await fieldWorks.GetPossibilities(listId) is { } items)
                builder.Possibilities("custom/" + listId, "CmPossibility", items);
        }
        var publications = await api.GetPublications().ToListAsync();
        builder.List("PublicationTypes", "CmPossibility", publications, publication => new()
        {
            ["Name"] = Multi(publication.Name),
        }, publication => publication.Id);

        await foreach (var entry in api.GetEntries(new QueryOptions(Count: QueryOptions.QueryAll)))
            builder.Entry((FwEntry)entry, publications);

        return new Lexicon(schema, builder.Objects);
    }

    private static readonly Dictionary<CustomFieldEntityType, string> LcmClasses = new()
    {
        [CustomFieldEntityType.Entry] = "LexEntry",
        [CustomFieldEntityType.Sense] = "LexSense",
        [CustomFieldEntityType.ExampleSentence] = "LexExampleSentence",
        [CustomFieldEntityType.Allomorph] = "MoForm",
    };

    private static readonly Dictionary<CustomFieldType, string> CustomFieldKinds = new()
    {
        [CustomFieldType.SingleLineString] = "String",
        [CustomFieldType.SingleLineMultiString] = "MultiUnicode",
        [CustomFieldType.SingleLineRichMultiString] = "MultiString",
        [CustomFieldType.Number] = "Integer",
        [CustomFieldType.Date] = "GenDate",
        [CustomFieldType.SingleItemReference] = "ReferenceAtomic",
        [CustomFieldType.MultiItemReference] = "ReferenceCollection",
    };

    private sealed class Builder
    {
        public List<LexObject> Objects { get; } = [];
        private readonly Dictionary<string, object?> _lexDb = [];
        private readonly HashSet<Guid> _msas = [];
        private readonly HashSet<Guid> _possibilities = [];

        /// <summary>The project's custom fields whose values can be read, by the class that has them.</summary>
        public ILookup<CustomFieldEntityType, CustomFieldId> CustomFields { get; init; } = Array.Empty<CustomFieldId>().ToLookup(_ => default(CustomFieldEntityType));

        public Builder()
        {
            Objects.Add(new LexObject { Guid = LexDb, Class = "LexDb", Values = _lexDb });
        }

        private void Add(Guid id, string className, Guid? owner, string? ownerField, Dictionary<string, object?> values) =>
            Objects.Add(new LexObject { Guid = id, Class = className, Owner = owner, OwnerField = ownerField, Values = values });

        public void List<T>(string field, string itemClass, IReadOnlyList<T> items, Func<T, Dictionary<string, object?>> values, Func<T, Guid> id,
            Func<T, Guid?>? parentId = null, Func<T, string>? classOf = null)
        {
            var listId = Derived(LexDb, field);
            var children = items.ToLookup(item => parentId?.Invoke(item) ?? listId, id);
            foreach (var item in items)
            {
                // A list can be read twice: once as FLEx's own, once as what a custom field picks from.
                if (!_possibilities.Add(id(item)))
                    continue;
                var fields = values(item);
                fields["SubPossibilities"] = children[id(item)].ToList();
                var parent = parentId?.Invoke(item);
                Add(id(item), classOf?.Invoke(item) ?? itemClass, parent ?? listId, parent is null ? "Possibilities" : "SubPossibilities", fields);
            }
            Add(listId, "CmPossibilityList", LexDb, field, new() { ["Possibilities"] = children[listId].ToList() });
            _lexDb[field] = listId;
        }

        public void Possibilities(string field, string itemClass, List<FwPossibility> items) =>
            List(field, itemClass, items, item => new() { ["Name"] = Multi(item.Name), ["Abbreviation"] = Multi(item.Abbreviation) },
                item => item.Id, item => item.ParentId);

        public void VariantTypes(List<FwVariantType> types) =>
            List("VariantEntryTypes", "LexEntryType", types, type =>
            {
                var values = new Dictionary<string, object?>
                {
                    ["Name"] = Multi(type.Name),
                    ["Abbreviation"] = Multi(type.Abbreviation),
                    ["ReverseName"] = Multi(type.ReverseName),
                    ["ReverseAbbr"] = Multi(type.ReverseAbbr),
                };
                if (type.Inflectional is { } inflectional)
                {
                    values["GlossPrepend"] = Multi(inflectional.GlossPrepend);
                    values["GlossAppend"] = Multi(inflectional.GlossAppend);
                }
                return values;
            }, type => type.Id, type => type.ParentId, type => type.Inflectional is null ? "LexEntryType" : "LexEntryInflType");

        public void Relations(List<FwLexicalRelationType> types)
        {
            List("References", "LexRefType", types, type => new()
            {
                ["Name"] = Multi(type.Name),
                ["Abbreviation"] = Multi(type.Abbreviation),
                ["ReverseName"] = Multi(type.ReverseName),
                ["ReverseAbbreviation"] = Multi(type.ReverseAbbreviation),
                ["MappingType"] = type.MappingType,
                ["Members"] = type.Relations.Select(relation => relation.Id).ToList(),
            }, type => type.Id, type => type.ParentId);
            foreach (var type in types)
            {
                foreach (var relation in type.Relations)
                {
                    Add(relation.Id, "LexReference", type.Id, "Members", new()
                    {
                        ["Name"] = Multi(relation.Name),
                        ["Comment"] = Multi(relation.Comment),
                        ["Targets"] = relation.TargetIds,
                    });
                }
            }
        }

        public void Entry(FwEntry entry, List<Publication> publications)
        {
            foreach (var entryRef in entry.EntryRefs)
            {
                Add(entryRef.Id, "LexEntryRef", entry.Id, "EntryRefs", new()
                {
                    ["RefType"] = (int)entryRef.Kind,
                    ["HideMinorEntry"] = entryRef.HideMinorEntry ? 1 : 0,
                    ["Summary"] = Multi(entryRef.Summary),
                    ["ComponentLexemes"] = entryRef.ComponentIds,
                    ["PrimaryLexemes"] = entryRef.PrimaryComponentIds,
                    ["ShowComplexFormsIn"] = entryRef.ShowComplexFormInIds,
                    ["ComplexEntryTypes"] = entryRef.ComplexFormTypeIds,
                    ["VariantEntryTypes"] = entryRef.VariantTypeIds,
                });
            }
            foreach (var etymology in entry.Etymology)
            {
                Add(etymology.Id, "LexEtymology", entry.Id, "Etymology", new()
                {
                    ["Form"] = Multi(etymology.Form),
                    ["Gloss"] = Multi(etymology.Gloss),
                    ["Comment"] = Multi(etymology.Comment),
                    ["LanguageNotes"] = Multi(etymology.LanguageNotes),
                    ["Note"] = Multi(etymology.Note),
                    ["PrecComment"] = Multi(etymology.PrecComment),
                    ["Bibliography"] = Multi(etymology.Bibliography),
                    ["Language"] = Ids(etymology.Language),
                });
            }
            foreach (var pronunciation in entry.Pronunciations)
            {
                Add(pronunciation.Id, "LexPronunciation", entry.Id, "Pronunciations", new()
                {
                    ["Form"] = Multi(pronunciation.Form),
                    ["CVPattern"] = ToTextOrNull(pronunciation.CvPattern),
                    ["Tone"] = ToTextOrNull(pronunciation.Tone),
                    ["DoNotPublishIn"] = Ids(pronunciation.DoNotPublishIn),
                });
            }
            if (entry.LexemeFormAllomorph is { } lexemeForm)
                Allomorph(lexemeForm, entry.Id, "LexemeForm");
            foreach (var form in entry.AlternateForms)
                Allomorph(form, entry.Id, "AlternateForms");
            foreach (var info in entry.GrammaticalInfos)
                Msa(info, entry.Id);

            var publishIn = entry.PublishIn.Select(p => p.Id).ToHashSet();
            Add(entry.Id, "LexEntry", null, null, WithCustomFields(CustomFieldEntityType.Entry, entry.CustomFields, new()
            {
                ["LexemeForm"] = entry.LexemeFormAllomorph?.Id,
                ["AlternateForms"] = entry.AlternateForms.Select(form => form.Id).ToList(),
                ["CitationForm"] = Multi(entry.CitationForm),
                ["LiteralMeaning"] = Multi(entry.LiteralMeaning),
                ["Comment"] = Multi(entry.Note),
                ["SummaryDefinition"] = Multi(entry.SummaryDefinition),
                ["Restrictions"] = Multi(entry.Restrictions),
                ["Bibliography"] = Multi(entry.Bibliography),
                ["HomographNumber"] = entry.HomographNumber,
                ["Senses"] = entry.Senses.Where(s => ((FwSense)s).ParentSenseId is null).Select(s => s.Id).ToList(),
                ["EntryRefs"] = entry.EntryRefs.Select(r => r.Id).ToList(),
                ["Etymology"] = entry.Etymology.Select(e => e.Id).ToList(),
                ["Pronunciations"] = entry.Pronunciations.Select(p => p.Id).ToList(),
                ["DialectLabels"] = Ids(entry.DialectLabels),
                ["DoNotPublishIn"] = publications.Where(p => !publishIn.Contains(p.Id)).Select(p => p.Id).ToList(),
                ["DoNotShowMainEntryIn"] = Ids(entry.DoNotShowMainEntryIn),
            }));

            var subsenses = entry.Senses.Cast<FwSense>().ToLookup(sense => sense.ParentSenseId, sense => sense.Id);
            foreach (var sense in entry.Senses.Cast<FwSense>())
                Sense(sense, entry.Id, subsenses[sense.Id].ToList());
        }

        /// <summary>The renderer reads a custom field by its name, like any other.</summary>
        private Dictionary<string, object?> WithCustomFields(CustomFieldEntityType entityType, CustomFields customFields, Dictionary<string, object?> values)
        {
            // A field nobody filled in is empty, not one the source can't provide.
            foreach (var id in CustomFields[entityType]) values[id.Name] = null;
            foreach (var (id, value) in customFields)
            {
                switch (value)
                {
                    case RichString text: values[id.Name] = ToText(text); break;
                    case MultiString multi: values[id.Name] = Multi(multi); break;
                    case RichMultiString rich: values[id.Name] = Multi(rich); break;
                    case decimal number: values[id.Name] = (int)number; break;
                    case Guid item: values[id.Name] = item; break;
                    case Guid[] items: values[id.Name] = items.ToList(); break;
                }
            }
            return values;
        }

        private void Allomorph(FwAllomorph form, Guid entryId, string field) =>
            Add(form.Id, form.IsAffix ? "MoAffixAllomorph" : "MoStemAllomorph", entryId, field, WithCustomFields(CustomFieldEntityType.Allomorph, form.CustomFields, new()
            {
                ["Form"] = Multi(form.Form),
                ["MorphType"] = form.MorphTypeId,
                ["IsAbstract"] = form.IsAbstract,
            }));

        private List<Guid> Slots(List<FwPossibility> slots)
        {
            foreach (var slot in slots.Where(slot => _possibilities.Add(slot.Id)))
                Add(slot.Id, "MoInflAffixSlot", null, null, new() { ["Name"] = Multi(slot.Name) });
            return Ids(slots);
        }

        private Guid Msa(FwGrammaticalInfo info, Guid owner)
        {
            if (!_msas.Add(info.Id))
                return info.Id;
            var values = new Dictionary<string, object?>();
            switch (info.Kind)
            {
                case FwGrammaticalInfoKind.Stem:
                    values["PartOfSpeech"] = info.PartOfSpeechId;
                    values["Slots"] = new List<Guid>();
                    break;
                case FwGrammaticalInfoKind.InflectionalAffix:
                    values["PartOfSpeech"] = info.PartOfSpeechId;
                    values["Slots"] = Slots(info.Slots);
                    break;
                case FwGrammaticalInfoKind.DerivationalAffix:
                    values["FromPartOfSpeech"] = info.FromPartOfSpeechId;
                    values["ToPartOfSpeech"] = info.ToPartOfSpeechId;
                    break;
                case FwGrammaticalInfoKind.UnclassifiedAffix:
                    values["PartOfSpeech"] = info.PartOfSpeechId;
                    break;
            }
            Objects.Add(new LexObject { Guid = info.Id, Class = MsaClasses[info.Kind], Owner = owner, OwnerField = "MorphoSyntaxAnalyses", Values = values });
            return info.Id;
        }

        private void Sense(FwSense sense, Guid entryId, List<Guid> subsenses)
        {
            Add(sense.Id, "LexSense", sense.ParentSenseId ?? entryId, "Senses", WithCustomFields(CustomFieldEntityType.Sense, sense.CustomFields, new()
            {
                ["Gloss"] = Multi(sense.Gloss),
                ["Definition"] = Multi(sense.Definition),
                // Normally one of the entry's own, but a sense can use another entry's.
                ["MorphoSyntaxAnalysis"] = sense.GrammaticalInfo?.Id,
                ["SemanticDomains"] = sense.SemanticDomains.Select(d => d.Id).ToList(),
                ["Examples"] = sense.ExampleSentences.Select(e => e.Id).ToList(),
                ["ExtendedNote"] = sense.ExtendedNotes.Select(n => n.Id).ToList(),
                ["Pictures"] = sense.Pictures.Select(p => p.Id).ToList(),
                ["Senses"] = subsenses,
                ["Exemplar"] = Multi(sense.Exemplar),
                ["ScientificName"] = ToTextOrNull(sense.ScientificName),
                ["Source"] = ToTextOrNull(sense.Source),
                ["Restrictions"] = Multi(sense.Restrictions),
                ["EncyclopedicInfo"] = Multi(sense.EncyclopedicInfo),
                ["GeneralNote"] = Multi(sense.GeneralNote),
                ["AnthroNote"] = Multi(sense.AnthropologyNote),
                ["DiscourseNote"] = Multi(sense.DiscourseNote),
                ["GrammarNote"] = Multi(sense.GrammarNote),
                ["PhonologyNote"] = Multi(sense.PhonologyNote),
                ["SemanticsNote"] = Multi(sense.SemanticsNote),
                ["SocioLinguisticsNote"] = Multi(sense.SociolinguisticsNote),
                ["Bibliography"] = Multi(sense.Bibliography),
                ["UsageTypes"] = Ids(sense.UsageTypes),
                ["DialectLabels"] = Ids(sense.DialectLabels),
                ["DomainTypes"] = Ids(sense.DomainTypes),
                ["SenseType"] = sense.SenseType?.Id,
                ["Status"] = sense.Status?.Id,
                ["DoNotPublishIn"] = Ids(sense.DoNotPublishIn),
            }));
            foreach (var example in sense.ExampleSentences)
                Example((FwExampleSentence)example, sense.Id);
            foreach (var note in sense.ExtendedNotes)
            {
                Add(note.Id, "LexExtendedNote", sense.Id, "ExtendedNote", new()
                {
                    ["ExtendedNoteType"] = note.Type?.Id,
                    ["Discussion"] = Multi(note.Discussion),
                    ["Examples"] = note.Examples.Select(e => e.Id).ToList(),
                });
                foreach (var example in note.Examples)
                    Example((FwExampleSentence)example, note.Id);
            }
            foreach (var picture in sense.Pictures.Cast<FwPicture>())
            {
                Guid? file = picture.FilePath is null ? null : Derived(picture.Id, "PictureFile");
                if (file is { } fileId)
                    Add(fileId, "CmFile", null, null, new() { ["InternalPath"] = picture.FilePath });
                Add(picture.Id, "CmPicture", sense.Id, "Pictures", new()
                {
                    ["Caption"] = Multi(picture.Caption),
                    ["PictureFile"] = file,
                    ["DoNotPublishIn"] = Ids(picture.DoNotPublishIn),
                });
            }
        }

        private void Example(FwExampleSentence example, Guid owner)
        {
            Add(example.Id, "LexExampleSentence", owner, "Examples", WithCustomFields(CustomFieldEntityType.ExampleSentence, example.CustomFields, new()
            {
                ["Example"] = Multi(example.Sentence),
                ["Reference"] = ToTextOrNull(example.Reference),
                ["Translations"] = example.Translations.Select(t => t.Id).ToList(),
                ["DoNotPublishIn"] = Ids(example.DoNotPublishIn),
            }));
            foreach (var translation in example.Translations)
                Add(translation.Id, "CmTranslation", example.Id, "Translations", new() { ["Translation"] = Multi(translation.Text) });
        }
    }

    private static List<Guid> Ids(IEnumerable<FwPossibility> items) => items.Select(item => item.Id).ToList();
    private static List<Guid> Ids(IEnumerable<Publication> items) => items.Select(item => item.Id).ToList();

    /// <summary>The MSAs FLEx has, shared by the senses that share one.</summary>
    private static readonly Dictionary<FwGrammaticalInfoKind, string> MsaClasses = new()
    {
        [FwGrammaticalInfoKind.Stem] = "MoStemMsa",
        [FwGrammaticalInfoKind.InflectionalAffix] = "MoInflAffMsa",
        [FwGrammaticalInfoKind.DerivationalAffix] = "MoDerivAffMsa",
        [FwGrammaticalInfoKind.UnclassifiedAffix] = "MoUnclassifiedAffixMsa",
        [FwGrammaticalInfoKind.DerivationalStep] = "MoDerivStepMsa",
    };

    private static MultiText Multi(MultiString value) =>
        new(value.Values.ToDictionary(pair => pair.Key.Code, pair => Text.Of(pair.Value, pair.Key.Code)));

    private static MultiText Multi(RichMultiString value) =>
        new(value.ToDictionary(pair => pair.Key.Code, pair => ToText(pair.Value)));

    private static Text? ToTextOrNull(RichString? value) => value is null ? null : ToText(value);

    private static Text ToText(RichString value) => new(value.Spans
        .Select(span => new Run(span.Text, span.Ws.Code, span.NamedStyle,
            span.ObjData is { } data ? (char)(int)data.Type + data.Value : null))
        .ToList());

    /// <summary>A stable guid for an object MiniLcm does not have, made from its owner's guid and its role.</summary>
    private static Guid Derived(Guid owner, string role)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(owner.ToString("N") + "/" + role));
        return new Guid(hash);
    }
}
