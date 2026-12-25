using System.Text.Json;
using LcmCrdt;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models;
using MiniLcm.Models.Lcm;
using SIL.Harmony.Changes;
using SIL.LCModel;

namespace LcmStore;

/// <summary>What FW Lite has of an object, by the name of the property of its <see cref="LcmDetails"/>. Null for an empty value.</summary>
internal sealed class FwLiteValues : Dictionary<string, object?>
{
    public static readonly FwLiteValues None = [];

    public void Add(string name, MultiString text) => base.Add(name, text.Values.Count == 0 ? null : text);
    public void Add(string name, RichMultiString text) => base.Add(name, text.Count == 0 ? null : text);
    public void Add(string name, string? text) => base.Add(name, string.IsNullOrEmpty(text) ? null : text);
    public void Add(string name, int number) => base.Add(name, number == 0 ? null : number);
    public void Add(string name, List<Guid> ids) => base.Add(name, ids.Count == 0 ? null : ids);
}

/// <summary>An entity as it is stored.</summary>
/// <param name="Id">Of the FLEx object.</param>
/// <param name="Details">Null for one that is new from FW Lite, which liblcm doesn't have yet.</param>
/// <param name="Values">Also for those that aren't the same as in <paramref name="Details"/>.</param>
/// <param name="Items">Objects that FW Lite keeps inside of the entity: a sense's pictures and an example's translations.</param>
internal sealed record EntityRow(
    Guid Id,
    string ClassName,
    LcmOwner? Owner,
    LcmDetails? Details,
    IObjectWithId Entity,
    FwLiteValues Values,
    IReadOnlyList<EntityRow> Items);

/// <summary>Which objects of the LCM model an entity is for, and how to read and write it.</summary>
/// <param name="detailsType">The <see cref="LcmDetails"/> with the fields.</param>
/// <param name="ownerClass">If objects of the same class with another owner aren't this entity.</param>
/// <param name="classes">The LCM classes, without abstract ones.</param>
internal abstract class EntityKind(Type detailsType, string? ownerClass, string[] classes)
{
    private readonly HashSet<string> _owningFields = LcmFieldMapper.OwningFields(detailsType);

    public Type DetailsType => detailsType;
    public IReadOnlyList<string> Classes => classes;

    public bool IsFor(string className, string? classOfOwner) => classes.Contains(className) && (ownerClass is null || ownerClass == classOfOwner);

    /// <summary>Whether what is in the field is part of the entity and not stored on its own.</summary>
    public virtual bool Holds(string owningField) => _owningFields.Contains(owningField);

    /// <param name="ids">Of the FLEx objects. Null for all.</param>
    public abstract Task<List<EntityRow>> Load(LcmCrdtDbContext db, IReadOnlyCollection<Guid>? ids);

    public abstract IChange Delete(Guid id);

    protected static async Task<List<T>> Load<T>(IQueryable<T> table, IReadOnlyCollection<Guid>? ids) where T : IObjectWithId
    {
        if (ids is null) return await table.ToListAsync();
        var result = new List<T>();
        foreach (var chunk in ids.Distinct().Chunk(500))
            result.AddRange(await table.Where(item => chunk.Contains(EF.Property<Guid>(item, nameof(IObjectWithId.Id)))).ToListAsync());
        return result;
    }
}

/// <summary>One of FW Lite's own entities. <see cref="MiniLcmBridge"/> creates, moves and deletes it, and changes what FW Lite knows.</summary>
internal sealed class FwLiteEntityKind<T>(
    Type detailsType,
    string className,
    string? ownerClass,
    string? itemsField,
    Func<LcmCrdtDbContext, IQueryable<T>> table,
    Func<T, EntityRow> toRow) : EntityKind(detailsType, ownerClass, [className]) where T : class, IObjectWithId
{
    /// <summary>The property of the entity with the <see cref="EntityRow.Items"/>.</summary>
    public string? ItemsProperty => itemsField;

    // They have the same names in the LCM model
    public override bool Holds(string owningField) => owningField == itemsField || base.Holds(owningField);

    public override async Task<List<EntityRow>> Load(LcmCrdtDbContext db, IReadOnlyCollection<Guid>? ids) =>
        (await Load(table(db), ids)).ConvertAll(entity => toRow(entity));

    public EntityRow ToRow(T entity) => toRow(entity);

    public override IChange Delete(Guid id) => new DeleteChange<T>(id);

    /// <param name="items">The edits of the items, by their id.</param>
    public IChange? Edit(Guid id, JsonElement? details, Dictionary<Guid, Dictionary<string, JsonElement>> items)
    {
        var fields = new Dictionary<string, JsonElement>();
        if (details is { } edit) fields.Add("Details", edit);
        if (FieldEdits.OfItems(items) is { } itemEdits) fields.Add(itemsField!, itemEdits);
        return fields.Count == 0 ? null : new EditFieldsChange<T>(id, fields);
    }
}

/// <summary>An entity that is only there for liblcm.</summary>
internal abstract class LcmEntityKind(Type detailsType, string? ownerClass, string[] classes) : EntityKind(detailsType, ownerClass, classes)
{
    /// <summary>Whether it can be the only object in a field, so someone else's one has to go when another takes the place.</summary>
    public bool CanBeAtomic { get; init; }

    /// <summary>Whether FW Lite has another part of it when it's in another field.</summary>
    public bool ValuesDependOnField { get; init; }

    public abstract Task<List<Guid>> FindOwnedBy(LcmCrdtDbContext db, IReadOnlyCollection<Guid> ownerIds);

    /// <summary>What FW Lite has of the objects. Those it has nothing of can be left out.</summary>
    public abstract Task<Dictionary<Guid, FwLiteValues>> LoadValues(LcmCrdtDbContext db, IReadOnlyCollection<(Guid Id, LcmOwner? Owner)> objects);

    /// <returns>Null when nothing changed.</returns>
    public abstract IChange? Save(EntityRow? before, Guid id, string className, LcmOwner? owner, LcmDetails details);
}

internal sealed class LcmEntityKind<T, TDetails>(string? ownerClass, params string[] classes) : LcmEntityKind(typeof(TDetails), ownerClass, classes)
    where T : LcmEntity<T, TDetails>, new()
    where TDetails : LcmDetails, new()
{
    public delegate Task<Dictionary<Guid, FwLiteValues>> ValuesLoader(LcmCrdtDbContext db, IReadOnlyCollection<(Guid Id, LcmOwner? Owner)> objects);

    public ValuesLoader? Values { get; init; }
    /// <summary>Makes an entity for the FLEx object, if they don't have the same id.</summary>
    public Func<Guid, T> New { get; init; } = id => new T { Id = id };

    public override async Task<List<EntityRow>> Load(LcmCrdtDbContext db, IReadOnlyCollection<Guid>? ids)
    {
        var entities = await Load(db.Set<T>().AsNoTracking(), ids?.Select(id => New(id).Id).ToList());
        var rows = entities.ConvertAll(entity => new EntityRow(ObjectId(entity), entity.ClassName, Owner(entity), entity.Details, entity, FwLiteValues.None, []));
        var values = await LoadValues(db, rows.ConvertAll(row => (row.Id, row.Owner)));
        return rows.ConvertAll(row => row with { Values = values.GetValueOrDefault(row.Id, FwLiteValues.None) });
    }

    public override async Task<List<Guid>> FindOwnedBy(LcmCrdtDbContext db, IReadOnlyCollection<Guid> ownerIds)
    {
        var ids = new List<Guid>();
        foreach (var chunk in ownerIds.Chunk(500))
        {
            ids.AddRange((await db.Set<T>().AsNoTracking().Where(entity => entity.OwnerKind == LcmFieldKind.Atomic && entity.OwnerId != null && chunk.Contains(entity.OwnerId.Value))
                .ToListAsync()).Select(ObjectId));
        }
        return ids;
    }

    public override async Task<Dictionary<Guid, FwLiteValues>> LoadValues(LcmCrdtDbContext db, IReadOnlyCollection<(Guid Id, LcmOwner? Owner)> objects) =>
        Values is null || objects.Count == 0 ? [] : await Values(db, objects);

    public override IChange Delete(Guid id) => new DeleteChange<T>(New(id).Id);

    public override IChange? Save(EntityRow? before, Guid id, string className, LcmOwner? owner, LcmDetails details)
    {
        var entity = New(id);
        entity.ClassName = className;
        entity.OwnerId = owner?.ObjectId;
        entity.OwnerField = owner?.Field;
        entity.OwnerKind = owner?.Kind ?? default;
        entity.OwnerOrder = owner?.Order ?? 0;
        entity.Details = (TDetails)details;
        if (before is null) return new CreateLcmEntityChange<T>(entity);
        var edits = FieldEdits.DiffEntity((T)before.Entity, entity);
        return edits.Count == 0 ? null : new EditFieldsChange<T>(entity.Id, edits);
    }

    private static Guid ObjectId(T entity) => ((ILcmEntity)entity).ObjectId;

    private static LcmOwner? Owner(T entity) => entity.OwnerId is { } id ? new LcmOwner(id, entity.OwnerField!, entity.OwnerKind, entity.OwnerOrder) : null;
}

/// <summary>
/// All the kinds. Objects of any other class are stored as <see cref="LcmObject"/>s: texts and their analyses, grammar,
/// phonology, Scripture, discourse, and the project's settings.
/// </summary>
internal static class EntityKinds
{
    public const string Senses = "Senses";

    public static readonly FwLiteEntityKind<Entry> Entry = new(typeof(EntryDetails), LexEntryTags.kClassName, null, null, db => db.Entries,
        entry => new EntityRow(entry.Id, LexEntryTags.kClassName, null, entry.Details, entry, new()
        {
            { nameof(EntryDetails.CitationForm), entry.CitationForm },
            { nameof(EntryDetails.LiteralMeaning), entry.LiteralMeaning },
            { nameof(EntryDetails.Note), entry.Note },
            { nameof(EntryDetails.HomographNumber), entry.HomographNumber },
        }, []));

    public static readonly FwLiteEntityKind<Sense> Sense = new(typeof(SenseDetails), LexSenseTags.kClassName, null, nameof(MiniLcm.Models.Sense.Pictures), db => db.Senses,
        sense => new EntityRow(sense.Id, LexSenseTags.kClassName, new LcmOwner(sense.Details?.ParentSenseId ?? sense.EntryId, Senses, LcmFieldKind.Sequence, sense.Order),
            sense.Details, sense, new()
            {
                { nameof(SenseDetails.Gloss), sense.Gloss },
                { nameof(SenseDetails.Definition), sense.Definition },
                { nameof(SenseDetails.SemanticDomainIds), sense.SemanticDomains.Select(domain => domain.Id).Distinct().Order().ToList() },
            },
            [
                .. sense.Pictures.Select(picture => new EntityRow(picture.Id, CmPictureTags.kClassName,
                    new LcmOwner(sense.Id, nameof(MiniLcm.Models.Sense.Pictures), LcmFieldKind.Sequence, picture.Order), picture.Details, sense,
                    new() { { nameof(PictureDetails.Caption), picture.Caption } }, []))
            ]));

    public static readonly FwLiteEntityKind<ExampleSentence> Example = new(typeof(ExampleSentenceDetails), LexExampleSentenceTags.kClassName, LexSenseTags.kClassName,
        nameof(ExampleSentence.Translations), db => db.ExampleSentences,
        example => new EntityRow(example.Id, LexExampleSentenceTags.kClassName, new LcmOwner(example.SenseId, "Examples", LcmFieldKind.Sequence, example.Order), example.Details, example,
            new()
            {
                { nameof(ExampleSentenceDetails.Sentence), example.Sentence },
                { nameof(ExampleSentenceDetails.Reference), (object?)example.Reference },
            },
            [
                .. example.Translations.Select(translation => new EntityRow(translation.Id, CmTranslationTags.kClassName,
                    new LcmOwner(example.Id, nameof(ExampleSentence.Translations), LcmFieldKind.Collection, 0), translation.Details, example,
                    new() { { nameof(TranslationDetails.Text), translation.Text } }, []))
            ]));

    public static readonly LcmEntityKind<GrammaticalInfo, GrammaticalInfoDetails> GrammaticalInfo = new(LexEntryTags.kClassName,
        MoStemMsaTags.kClassName, MoInflAffMsaTags.kClassName, MoDerivAffMsaTags.kClassName, MoDerivStepMsaTags.kClassName, MoUnclassifiedAffixMsaTags.kClassName);

    public static readonly LcmEntityKind<ListItem, ListItemDetails> ListItem = new(null,
        CmPossibilityTags.kClassName, CmSemanticDomainTags.kClassName, CmAnthroItemTags.kClassName, CmLocationTags.kClassName, CmPersonTags.kClassName, CmCustomItemTags.kClassName,
        LexEntryTypeTags.kClassName, LexEntryInflTypeTags.kClassName, LexRefTypeTags.kClassName, MoMorphTypeTags.kClassName)
    {
        New = id => new ListItem { Id = MiniLcm.Models.Lcm.ListItem.IdFor(id), ObjectId = id },
        Values = async (db, _) =>
        {
            // The lists aren't long enough to look for the items that are needed
            var values = new Dictionary<Guid, FwLiteValues>();
            foreach (var domain in await db.SemanticDomains.ToListAsync())
            {
                values[domain.Id] = new()
                {
                    { nameof(ListItemDetails.Name), domain.Name }, { nameof(ListItemDetails.Abbreviation), domain.Abbreviation }, { nameof(ListItemDetails.Description), domain.Description },
                    { nameof(ListItemDetails.OcmCodes), domain.OcmCodes }, { nameof(ListItemDetails.LouwNidaCodes), domain.LouwNidaCodes },
                };
            }
            foreach (var type in await db.MorphTypes.ToListAsync())
            {
                values[type.Id] = new()
                {
                    { nameof(ListItemDetails.Name), type.Name }, { nameof(ListItemDetails.Abbreviation), type.Abbreviation }, { nameof(ListItemDetails.Description), type.Description },
                    { nameof(ListItemDetails.Prefix), type.Prefix }, { nameof(ListItemDetails.Postfix), type.Postfix }, { nameof(ListItemDetails.SecondaryOrder), type.SecondaryOrder },
                };
            }
            foreach (var publication in await db.Publications.ToListAsync()) values[publication.Id] = new() { { nameof(ListItemDetails.Name), publication.Name } };
            foreach (var type in await db.ComplexFormTypes.ToListAsync()) values[type.Id] = new() { { nameof(ListItemDetails.Name), type.Name } };
            return values;
        },
    };

    public static readonly LcmEntityKind<Allomorph, AllomorphDetails> Allomorph = new(null,
        MoStemAllomorphTags.kClassName, MoAffixAllomorphTags.kClassName, MoAffixProcessTags.kClassName)
    {
        CanBeAtomic = true,
        ValuesDependOnField = true,
        Values = async (db, forms) =>
        {
            var lexemeForms = forms.Where(form => form.Owner?.Field == nameof(MiniLcm.Models.Entry.LexemeForm)).ToLookup(form => form.Owner!.ObjectId, form => form.Id);
            var values = new Dictionary<Guid, FwLiteValues>();
            foreach (var ids in lexemeForms.Select(form => form.Key).Chunk(500))
            {
                foreach (var entry in await db.Entries.Where(entry => ids.Contains(entry.Id)).Select(entry => new { entry.Id, entry.LexemeForm }).ToListAsync())
                {
                    foreach (var id in lexemeForms[entry.Id]) values[id] = new() { { nameof(AllomorphDetails.Form), entry.LexemeForm } };
                }
            }
            return values;
        },
    };

    public static readonly IReadOnlyList<EntityKind> All =
    [
        Entry,
        // Before the senses, which are changed along with it
        GrammaticalInfo,
        Sense,
        Example,
        Allomorph,
        new LcmEntityKind<EntryReference, EntryReferenceDetails>(null, LexEntryRefTags.kClassName),
        new LcmEntityKind<Etymology, EtymologyDetails>(null, LexEtymologyTags.kClassName),
        new LcmEntityKind<Pronunciation, PronunciationDetails>(null, LexPronunciationTags.kClassName),
        new LcmEntityKind<PronunciationMedia, PronunciationMediaDetails>(LexPronunciationTags.kClassName, CmMediaTags.kClassName),
        new LcmEntityKind<ExtendedNote, ExtendedNoteDetails>(null, LexExtendedNoteTags.kClassName),
        new LcmEntityKind<ExtendedNoteExample, ExtendedNoteExampleDetails>(LexExtendedNoteTags.kClassName, LexExampleSentenceTags.kClassName)
        {
            New = id => new ExtendedNoteExample { Id = ExtendedNoteExample.IdFor(id), ObjectId = id },
        },
        ListItem,
        new LcmEntityKind<ItemList, ItemListDetails>(null, CmPossibilityListTags.kClassName) { CanBeAtomic = true },
        new LcmEntityKind<LexicalRelation, LexicalRelationDetails>(null, LexReferenceTags.kClassName),
        new LcmEntityKind<ReversalIndex, ReversalIndexDetails>(null, ReversalIndexTags.kClassName),
        new LcmEntityKind<ReversalEntry, ReversalEntryDetails>(null, ReversalIndexEntryTags.kClassName),
        new LcmEntityKind<LinkedFile, LinkedFileDetails>(null, CmFileTags.kClassName),
        new LcmEntityKind<LinkedFileFolder, LinkedFileFolderDetails>(null, CmFolderTags.kClassName),
        new LcmEntityKind<NotebookRecord, NotebookRecordDetails>(null, RnGenericRecTags.kClassName),
        new LcmEntityKind<NotebookParticipants, NotebookParticipantsDetails>(null, RnRoledParticTags.kClassName),
    ];

    /// <returns>Null for an object that is stored as an <see cref="LcmObject"/>.</returns>
    public static EntityKind? Find(string className, string? classOfOwner) => All.FirstOrDefault(kind => kind.IsFor(className, classOfOwner));
}
