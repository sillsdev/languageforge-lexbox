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
/// Some liblcm objects have no MiniLcm counterpart and are made up here (an entry's lexeme form, a sense's grammatical
/// info, an entry's complex form reference, the lists). Their guids are derived from their owner's, so they are stable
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
        "lexicon: variants (MiniLcm entries carry no variant references)",
        "lexicon: audio writing systems (MiniLcm leaves them out of a string)",
        "lexicon: picture files (MiniLcm gives a media URI, not FLEx's file path)",
        "lexicon: senses are flat in MiniLcm, so subsenses are read as senses of the entry",
        "lexicon: an entry's complex form references are merged into one, with all its components and types",
        "lexicon: a complex form shows under every component (ShowComplexFormsIn) and every component is primary (PrimaryLexemes)",
        "lexicon: every complex form reference is shown as a minor entry (HideMinorEntry = 0)",
        "lexicon: types and categories are read as a flat list, with no subtypes",
        "lexicon: a sense's grammatical info is a stem MSA with the sense's part of speech, shared by the entry's senses with the same one",
    ];

    public static async Task<Lexicon> Read(IMiniLcmReadApi api)
    {
        var builder = new Builder();
        var morphTypes = await api.GetMorphTypes().ToListAsync();
        var morphTypeByKind = morphTypes.GroupBy(t => t.Kind).ToDictionary(g => g.Key, g => g.First().Id);
        builder.List("MorphTypes", "MoMorphType", morphTypes, type => new()
        {
            ["Name"] = Multi(type.Name),
            ["Abbreviation"] = Multi(type.Abbreviation),
            ["Description"] = Multi(type.Description),
            ["Prefix"] = type.Prefix,
            ["Postfix"] = type.Postfix,
            ["SecondaryOrder"] = type.SecondaryOrder,
        }, type => type.Id);
        builder.List("PartsOfSpeech", "PartOfSpeech", await api.GetPartsOfSpeech().ToListAsync(), pos => Fields(new()
        {
            ["Name"] = Multi(pos.Name),
        }, pos is FwPartOfSpeech fw ? new() { ["Abbreviation"] = Multi(fw.Abbreviation) } : []), pos => pos.Id);
        builder.List("SemanticDomainList", "CmSemanticDomain", await api.GetSemanticDomains().ToListAsync(), domain => new()
        {
            ["Name"] = Multi(domain.Name),
            ["Abbreviation"] = Multi(domain.Abbreviation),
            ["Description"] = Multi(domain.Description),
        }, domain => domain.Id);
        builder.List("ComplexEntryTypes", "LexEntryType", await api.GetComplexFormTypes().ToListAsync(), type => new()
        {
            ["Name"] = Multi(type.Name),
        }, type => type.Id);
        var publications = await api.GetPublications().ToListAsync();
        builder.List("PublicationTypes", "CmPossibility", publications, publication => new()
        {
            ["Name"] = Multi(publication.Name),
        }, publication => publication.Id);

        await foreach (var entry in api.GetEntries(new QueryOptions(Count: QueryOptions.QueryAll)))
            builder.Entry(entry, morphTypeByKind, publications);

        return new Lexicon(Lexicon.BakedSchema(), builder.Objects);
    }

    private sealed class Builder
    {
        public List<LexObject> Objects { get; } = [];
        private readonly Dictionary<string, object?> _lexDb = [];
        private readonly HashSet<Guid> _msas = [];

        public Builder()
        {
            Objects.Add(new LexObject { Guid = LexDb, Class = "LexDb", Values = _lexDb });
        }

        public void List<T>(string field, string itemClass, IReadOnlyList<T> items, Func<T, Dictionary<string, object?>> values, Func<T, Guid> id)
        {
            var listId = Derived(LexDb, field);
            foreach (var item in items)
            {
                var fields = values(item);
                fields["SubPossibilities"] = new List<Guid>();
                Objects.Add(new LexObject { Guid = id(item), Class = itemClass, Owner = listId, OwnerField = "Possibilities", Values = fields });
            }
            Objects.Add(new LexObject
            {
                Guid = listId,
                Class = "CmPossibilityList",
                Owner = LexDb,
                OwnerField = field,
                Values = new Dictionary<string, object?> { ["Possibilities"] = items.Select(id).ToList() },
            });
            _lexDb[field] = listId;
        }

        public void Entry(Entry entry, Dictionary<MorphTypeKind, Guid> morphTypes, List<Publication> publications)
        {
            var lexemeForm = Derived(entry.Id, "LexemeForm");
            Objects.Add(new LexObject
            {
                Guid = lexemeForm,
                Class = entry.MorphType is MorphTypeKind.Stem or MorphTypeKind.Root or MorphTypeKind.BoundStem or MorphTypeKind.BoundRoot
                    or MorphTypeKind.Phrase or MorphTypeKind.DiscontiguousPhrase or MorphTypeKind.Particle or MorphTypeKind.Clitic
                    or MorphTypeKind.Enclitic or MorphTypeKind.Proclitic
                    ? "MoStemAllomorph" : "MoAffixAllomorph",
                Owner = entry.Id,
                OwnerField = "LexemeForm",
                Values = new Dictionary<string, object?>
                {
                    ["Form"] = Multi(entry.LexemeForm),
                    ["MorphType"] = morphTypes.TryGetValue(entry.MorphType, out var morphType) ? morphType : null,
                },
            });

            var entryRefs = new List<Guid>();
            var components = entry.Components.OrderBy(c => c.Order).ToList();
            if (components.Count != 0 || entry.ComplexFormTypes.Count != 0)
            {
                var entryRef = Derived(entry.Id, "EntryRefs");
                var targets = components.Select(c => c.ComponentSenseId ?? c.ComponentEntryId).Distinct().ToList();
                Objects.Add(new LexObject
                {
                    Guid = entryRef,
                    Class = "LexEntryRef",
                    Owner = entry.Id,
                    OwnerField = "EntryRefs",
                    Values = new Dictionary<string, object?>
                    {
                        ["RefType"] = 1,
                        ["HideMinorEntry"] = 0,
                        ["ComponentLexemes"] = targets,
                        ["PrimaryLexemes"] = targets,
                        ["ShowComplexFormsIn"] = targets,
                        ["ComplexEntryTypes"] = entry.ComplexFormTypes.Select(t => t.Id).ToList(),
                        ["VariantEntryTypes"] = new List<Guid>(),
                    },
                });
                entryRefs.Add(entryRef);
            }

            var publishIn = entry.PublishIn.Select(p => p.Id).ToHashSet();
            Objects.Add(new LexObject
            {
                Guid = entry.Id,
                Class = "LexEntry",
                Values = new Dictionary<string, object?>
                {
                    ["LexemeForm"] = lexemeForm,
                    ["CitationForm"] = Multi(entry.CitationForm),
                    ["LiteralMeaning"] = Multi(entry.LiteralMeaning),
                    ["Comment"] = Multi(entry.Note),
                    ["HomographNumber"] = entry.HomographNumber,
                    ["Senses"] = entry.Senses.Select(s => s.Id).ToList(),
                    ["EntryRefs"] = entryRefs,
                    ["DoNotPublishIn"] = publications.Where(p => !publishIn.Contains(p.Id)).Select(p => p.Id).ToList(),
                },
            });

            foreach (var sense in entry.Senses)
                Sense(sense, entry.Id);
        }

        private void Sense(Sense sense, Guid owner)
        {
            // liblcm gives senses with the same grammatical info one shared MSA, which FLEx shows once for all of them.
            var msa = Derived(owner, "MorphoSyntaxAnalysis/" + sense.PartOfSpeechId);
            if (_msas.Add(msa))
            {
                Objects.Add(new LexObject
                {
                    Guid = msa,
                    Class = "MoStemMsa",
                    Owner = owner,
                    OwnerField = "MorphoSyntaxAnalyses",
                    Values = new Dictionary<string, object?> { ["PartOfSpeech"] = sense.PartOfSpeechId },
                });
            }
            Objects.Add(new LexObject
            {
                Guid = sense.Id,
                Class = "LexSense",
                Owner = owner,
                OwnerField = "Senses",
                Values = new Dictionary<string, object?>
                {
                    ["Gloss"] = Multi(sense.Gloss),
                    ["Definition"] = Multi(sense.Definition),
                    ["MorphoSyntaxAnalysis"] = msa,
                    ["SemanticDomains"] = sense.SemanticDomains.Select(d => d.Id).ToList(),
                    ["Examples"] = sense.ExampleSentences.Select(e => e.Id).ToList(),
                    ["Pictures"] = sense.Pictures.Select(p => p.Id).ToList(),
                    ["Senses"] = new List<Guid>(),
                },
            });
            foreach (var example in sense.ExampleSentences)
            {
                Objects.Add(new LexObject
                {
                    Guid = example.Id,
                    Class = "LexExampleSentence",
                    Owner = sense.Id,
                    OwnerField = "Examples",
                    Values = new Dictionary<string, object?>
                    {
                        ["Example"] = Multi(example.Sentence),
                        ["Reference"] = example.Reference is { } reference ? ToText(reference) : null,
                        ["Translations"] = example.Translations.Select(t => t.Id).ToList(),
                    },
                });
                foreach (var translation in example.Translations)
                {
                    Objects.Add(new LexObject
                    {
                        Guid = translation.Id,
                        Class = "CmTranslation",
                        Owner = example.Id,
                        OwnerField = "Translations",
                        Values = new Dictionary<string, object?> { ["Translation"] = Multi(translation.Text) },
                    });
                }
            }
            foreach (var picture in sense.Pictures)
            {
                Objects.Add(new LexObject
                {
                    Guid = picture.Id,
                    Class = "CmPicture",
                    Owner = sense.Id,
                    OwnerField = "Pictures",
                    Values = new Dictionary<string, object?> { ["Caption"] = Multi(picture.Caption) },
                });
            }
        }
    }

    /// <summary>The fields every MiniLcm object has, plus those only the FieldWorks subclass carries.</summary>
    private static Dictionary<string, object?> Fields(Dictionary<string, object?> fields, Dictionary<string, object?> fieldWorksOnly)
    {
        foreach (var (name, value) in fieldWorksOnly)
            fields[name] = value;
        return fields;
    }

    private static MultiText Multi(MultiString value) =>
        new(value.Values.ToDictionary(pair => pair.Key.Code, pair => Text.Of(pair.Value, pair.Key.Code)));

    private static MultiText Multi(RichMultiString value) =>
        new(value.ToDictionary(pair => pair.Key.Code, pair => ToText(pair.Value)));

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
