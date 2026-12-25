using FwDataMiniLcmBridge.Api;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
using SIL.LCModel.Application;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;

namespace FwLiteRoundTrip.Tests;

/// <summary>
/// Writes what the FieldWorks subclasses (FwEntry, FwSense, ...) carry beyond MiniLcm into a FwData project that the
/// sync helpers have already filled with the MiniLcm part. Test code only: nothing in the product writes these types.
/// It reads the source through <see cref="IMiniLcmReadApi"/> and <see cref="IFieldWorksReadApi"/> alone, so whatever
/// the model fails to carry is missing from the result.
/// </summary>
public sealed partial class FieldWorksWriter(FwDataMiniLcmApi target)
{
    private ILcmServiceLocator Services => target.Cache.ServiceLocator;
    private readonly Dictionary<CustomFieldId, int> _customFields = [];

    public async Task Write(IMiniLcmReadApi source, IFieldWorksReadApi fieldWorks)
    {
        var partsOfSpeech = (await source.GetPartsOfSpeech().ToListAsync()).Cast<FwPartOfSpeech>().OrderBy(pos => pos.Index).ToList();
        var semanticDomains = (await source.GetSemanticDomains().ToListAsync()).Cast<FwSemanticDomain>().OrderBy(domain => domain.Index).ToList();
        var complexFormTypes = (await source.GetComplexFormTypes().ToListAsync()).Cast<FwComplexFormType>().ToList();
        var variantTypes = await fieldWorks.GetFwVariantTypes().ToListAsync();
        var relationTypes = await fieldWorks.GetLexicalRelationTypes().ToListAsync();
        var lists = new List<(FwPossibilityListKind Kind, List<FwPossibility> Items)>();
        foreach (var kind in Enum.GetValues<FwPossibilityListKind>())
            lists.Add((kind, await fieldWorks.GetPossibilities(kind) ?? []));
        var customFields = new List<(CustomFieldDefinition Definition, List<FwPossibility> ListItems)>();
        await foreach (var definition in fieldWorks.GetCustomFieldDefinitions())
            customFields.Add((definition, definition.ListId is { } listId ? await fieldWorks.GetPossibilities(listId) ?? [] : []));
        var details = await Details.Read(fieldWorks);
        var entries = (await source.GetAllEntries().ToListAsync()).Cast<FwEntry>().ToList();

        NonUndoableUnitOfWorkHelper.Do(target.Cache.ActionHandlerAccessor, ClearTemplate);
        // Otherwise liblcm keeps the template's version of an object that is made again with the same guid.
        target.Save();
        NonUndoableUnitOfWorkHelper.Do(target.Cache.ActionHandlerAccessor, () =>
        {
            var lexDb = target.Cache.LangProject.LexDbOA;
            WriteFeatures(details);
            WriteEnvironments(details);
            WriteMedia(details);
            PlaceItems(target.Cache.LangProject.PartsOfSpeechOA, partsOfSpeech, pos => pos.Id, pos => pos.ParentId,
                pos => Services.GetInstance<IPartOfSpeechFactory>().Create(pos.Id, target.Cache.LangProject.PartsOfSpeechOA),
                (pos, lcm) =>
                {
                    Set(lcm.Name, pos.Name);
                    Set(lcm.Abbreviation, pos.Abbreviation);
                    foreach (var slot in pos.AffixSlots)
                    {
                        var lexSlot = Services.GetInstance<IMoInflAffixSlotFactory>().Create(slot.Id);
                        ((IPartOfSpeech)lcm).AffixSlotsOC.Add(lexSlot);
                        Set(lexSlot.Name, slot.Name);
                    }
                });
            PlaceItems(target.Cache.LangProject.SemanticDomainListOA, semanticDomains, domain => domain.Id, domain => domain.ParentId,
                domain => throw new InvalidOperationException($"The sync helpers left out semantic domain {domain.Id}"),
                (_, _) => { });
            PlaceItems(lexDb.ComplexEntryTypesOA, complexFormTypes, type => type.Id, type => type.ParentId,
                type => Services.GetInstance<ILexEntryTypeFactory>().Create(type.Id),
                (type, lcm) =>
                {
                    Set(lcm.Name, type.Name);
                    Set(lcm.Abbreviation, type.Abbreviation);
                    Set(((ILexEntryType)lcm).ReverseName, type.ReverseName);
                    Set(((ILexEntryType)lcm).ReverseAbbr, type.ReverseAbbr);
                });
            PlaceItems(lexDb.VariantEntryTypesOA, variantTypes, type => type.Id, type => type.ParentId,
                type => type.Inflectional is null
                    ? Services.GetInstance<ILexEntryTypeFactory>().Create(type.Id)
                    : Services.GetInstance<ILexEntryInflTypeFactory>().Create(type.Id),
                (type, lcm) =>
                {
                    Set(lcm.Name, type.Name);
                    Set(lcm.Abbreviation, type.Abbreviation);
                    Set(((ILexEntryType)lcm).ReverseName, type.ReverseName);
                    Set(((ILexEntryType)lcm).ReverseAbbr, type.ReverseAbbr);
                    if (type.Inflectional is not { } inflectional) return;
                    Set(((ILexEntryInflType)lcm).GlossPrepend, inflectional.GlossPrepend);
                    Set(((ILexEntryInflType)lcm).GlossAppend, inflectional.GlossAppend);
                });
            foreach (var (kind, items) in lists)
            {
                if (target.GetLcmPossibilityList(kind) is not { } list)
                {
                    if (items.Count > 0) throw new NotSupportedException($"The template project has no {kind} list");
                    continue;
                }
                PlaceItems(list, items, item => item.Id, item => item.ParentId,
                    item => kind == FwPossibilityListKind.AnthropologyCodes
                        ? Services.GetInstance<ICmAnthroItemFactory>().Create(item.Id)
                        : Services.GetInstance<ICmPossibilityFactory>().Create(item.Id),
                    (item, lcm) =>
                    {
                        Set(lcm.Name, item.Name);
                        Set(lcm.Abbreviation, item.Abbreviation);
                    });
            }

            foreach (var (definition, listItems) in customFields) CreateCustomField(definition, listItems);
            WriteReversalIndexes(details);
            WriteMorphology(details);
            foreach (var type in variantTypes) WriteInflectionalVariant(type);
            // Before any sense: one can use another entry's.
            foreach (var entry in entries)
                foreach (var info in entry.GrammaticalInfos)
                    CreateMsa(target.EntriesRepository.GetObject(entry.Id), info);
            foreach (var entry in entries) WriteEntry(entry);
            // References between entries and senses, once every one of them is in its place.
            foreach (var entry in entries) WriteEntryRefs(entry);
            PlaceItems(lexDb.ReferencesOA, relationTypes, type => type.Id, type => type.ParentId,
                type => Services.GetInstance<ILexRefTypeFactory>().Create(type.Id),
                (type, lcm) => WriteRelationType(type, (ILexRefType)lcm));
            WriteReversalEntries(details);
            WriteLists(details);
            WriteLexicon(details.Lexicon);
            DeleteOtherMedia(details);
            // liblcm renumbers homographs whenever a form changes, so only once the forms are final.
            foreach (var entry in entries) target.EntriesRepository.GetObject(entry.Id).HomographNumber = entry.HomographNumber;
        });
    }

    /// <summary>
    /// Makes a list hold exactly the given items, nested and ordered as given: creates what's missing, moves what's
    /// there, and deletes what the template had and the source doesn't.
    /// </summary>
    private static void PlaceItems<T>(ICmPossibilityList list, List<T> items, Func<T, Guid> id, Func<T, Guid?> parentId,
        Func<T, ICmPossibility> create, Action<T, ICmPossibility> fill)
    {
        var byId = list.PossibilitiesOS.Flatten().ToDictionary(p => p.Guid);
        var wanted = items.Select(id).ToHashSet();
        foreach (var item in items)
        {
            if (byId.ContainsKey(id(item))) continue;
            var created = create(item);
            if (created.Owner is null) list.PossibilitiesOS.Add(created);
            byId[id(item)] = created;
        }
        foreach (var siblings in items.GroupBy(parentId))
        {
            var owner = siblings.Key is { } parent ? byId[parent].SubPossibilitiesOS : list.PossibilitiesOS;
            Place(owner, siblings.Select(item => byId[id(item)]));
        }
        foreach (var extra in list.PossibilitiesOS.Flatten().Where(p => !wanted.Contains(p.Guid)).ToList())
        {
            if (extra.IsValidObject) extra.Delete();
        }
        foreach (var item in items) fill(item, byId[id(item)]);
    }

    /// <summary>Puts the objects first in the sequence, in order. Inserting an object liblcm already owns moves it.</summary>
    private static void Place<T>(ILcmOwningSequence<T> sequence, IEnumerable<T> objects) where T : class, ICmObject
    {
        var index = 0;
        foreach (var obj in objects)
        {
            if (sequence.Count <= index || sequence[index].Guid != obj.Guid) sequence.Insert(index, obj);
            index++;
        }
    }

    private void CreateCustomField(CustomFieldDefinition definition, List<FwPossibility> listItems)
    {
        var listClass = 0;
        var listId = Guid.Empty;
        if (definition.ListId is { } sourceListId)
        {
            // One of FLEx's own lists has its items here already, maybe under another list guid. Otherwise it's a custom list.
            var list = listItems.Count > 0 && Services.GetInstance<ICmPossibilityRepository>().TryGetObject(listItems[0].Id, out var item)
                ? item.OwningList
                : Services.GetInstance<ICmPossibilityListRepository>().TryGetObject(sourceListId, out var existing) ? existing : null;
            if (list is null)
            {
                list = Services.GetInstance<ICmPossibilityListFactory>()
                    .CreateUnowned(sourceListId, definition.Label, WritingSystemServices.kwsAnals);
                PlaceItems(list, listItems, i => i.Id, i => i.ParentId,
                    i => Services.GetInstance<ICmCustomItemFactory>().Create(i.Id),
                    (i, lcm) =>
                    {
                        Set(lcm.Name, i.Name);
                        Set(lcm.Abbreviation, i.Abbreviation);
                    });
            }
            listId = list.Guid;
            listClass = list.ItemClsid;
        }

        CellarPropertyType? type = definition.Id.Type switch
        {
            CustomFieldType.SingleLineString => CellarPropertyType.String,
            CustomFieldType.SingleLineMultiString => CellarPropertyType.MultiUnicode,
            CustomFieldType.SingleLineRichMultiString => CellarPropertyType.MultiString,
            CustomFieldType.Number => CellarPropertyType.Integer,
            CustomFieldType.Date => CellarPropertyType.GenDate,
            CustomFieldType.SingleItemReference => CellarPropertyType.ReferenceAtomic,
            CustomFieldType.MultiItemReference => CellarPropertyType.ReferenceCollection,
            _ => null, // no values to write
        };
        if (type is null) return;
        var className = definition.EntityType switch
        {
            CustomFieldEntityType.Entry => "LexEntry",
            CustomFieldEntityType.Sense => "LexSense",
            CustomFieldEntityType.ExampleSentence => "LexExampleSentence",
            CustomFieldEntityType.Allomorph => "MoForm",
            _ => throw new ArgumentOutOfRangeException(nameof(definition), definition.EntityType, null),
        };
        var metadata = Services.GetInstance<IFwMetaDataCacheManaged>();
        // FLEx stores a writing system for every field, first analysis when the type has no use for one.
        var ws = -(int)(definition.WritingSystem ?? CustomFieldWritingSystem.FirstAnalysis);
        var flid = metadata.AddCustomField(className, definition.Id.Name, type.Value, listClass, definition.Description, ws, listId);
        metadata.UpdateCustomField(flid, definition.Description, ws, definition.Label);
        _customFields[definition.Id] = flid;
    }

    private void Write(ICmObject obj, CustomFields values)
    {
        var data = (ISilDataAccessManaged)target.Cache.DomainDataByFlid;
        foreach (var (id, value) in values)
        {
            var flid = _customFields[id];
            switch (value)
            {
                case RichString text:
                    data.SetString(obj.Hvo, flid, ToTsString(text));
                    break;
                case MultiString multi:
                    Set(data.get_MultiStringProp(obj.Hvo, flid), multi);
                    break;
                case RichMultiString rich:
                    Set(data.get_MultiStringProp(obj.Hvo, flid), rich);
                    break;
                case decimal number:
                    data.SetInt(obj.Hvo, flid, (int)number);
                    break;
                case CustomFieldDate date:
                    data.SetGenDate(obj.Hvo, flid, new GenDate((GenDate.PrecisionType)date.Precision, date.Month, date.Day, date.Year, !date.IsBc));
                    break;
                case Guid item:
                    data.SetObjProp(obj.Hvo, flid, Services.GetObject(item).Hvo);
                    break;
                case Guid[] items:
                    data.Replace(obj.Hvo, flid, 0, 0, items.Select(item => Services.GetObject(item).Hvo).ToArray(), items.Length);
                    break;
            }
        }
    }

    private void WriteEntry(FwEntry entry)
    {
        var lexEntry = target.EntriesRepository.GetObject(entry.Id);
        Write(lexEntry, entry.CustomFields);
        // The sync helpers made a lexeme form with a guid of its own, and stem or affix going by the morph type.
        lexEntry.LexemeFormOA = null;
        if (entry.LexemeFormAllomorph is { } lexemeForm) WriteAllomorph(lexemeForm, form => lexEntry.LexemeFormOA = form);
        Set(lexEntry.SummaryDefinition, entry.SummaryDefinition);
        Set(lexEntry.Restrictions, entry.Restrictions);
        Set(lexEntry.Bibliography, entry.Bibliography);
        Refer(lexEntry.DialectLabelsRS, entry.DialectLabels.Select(p => p.Id));
        Refer(lexEntry.DoNotShowMainEntryInRC, entry.DoNotShowMainEntryIn.Select(p => p.Id));
        lexEntry.DoNotUseForParsing = entry.DoNotUseForParsing;
        lexEntry.ImportResidue = ToTsString(entry.ImportResidue);
        lexEntry.LiftResidue = entry.LiftResidue;

        foreach (var form in entry.AlternateForms)
            WriteAllomorph(form, lexEntry.AlternateFormsOS.Add);
        foreach (var etymology in entry.Etymology)
        {
            var lexEtymology = Services.GetInstance<ILexEtymologyFactory>().Create(etymology.Id);
            lexEntry.EtymologyOS.Add(lexEtymology);
            Set(lexEtymology.Form, etymology.Form);
            Set(lexEtymology.Gloss, etymology.Gloss);
            Set(lexEtymology.Comment, etymology.Comment);
            Set(lexEtymology.LanguageNotes, etymology.LanguageNotes);
            Set(lexEtymology.Note, etymology.Note);
            Set(lexEtymology.PrecComment, etymology.PrecComment);
            Set(lexEtymology.Bibliography, etymology.Bibliography);
            Refer(lexEtymology.LanguageRS, etymology.Language.Select(p => p.Id));
            lexEtymology.LiftResidue = etymology.LiftResidue;
        }
        foreach (var pronunciation in entry.Pronunciations)
        {
            var lexPronunciation = Services.GetInstance<ILexPronunciationFactory>().Create(pronunciation.Id);
            lexEntry.PronunciationsOS.Add(lexPronunciation);
            Set(lexPronunciation.Form, pronunciation.Form);
            lexPronunciation.CVPattern = ToTsString(pronunciation.CvPattern);
            lexPronunciation.Tone = ToTsString(pronunciation.Tone);
            Refer(lexPronunciation.DoNotPublishInRC, pronunciation.DoNotPublishIn.Select(p => p.Id));
            lexPronunciation.LiftResidue = pronunciation.LiftResidue;
        }

        var senses = entry.Senses.Cast<FwSense>().ToList();
        foreach (var siblings in senses.GroupBy(sense => sense.ParentSenseId))
        {
            var owner = siblings.Key is { } parent ? Get<ILexSense>(parent).SensesOS : lexEntry.SensesOS;
            Place(owner, siblings.Select(sense => Get<ILexSense>(sense.Id)));
        }
        foreach (var sense in senses) WriteSense(sense);
    }

    private void WriteAllomorph(FwAllomorph form, Action<IMoForm> addToOwner)
    {
        IMoForm lexForm = form.IsAffix
            ? Services.GetInstance<IMoAffixAllomorphFactory>().Create(form.Id)
            : Services.GetInstance<IMoStemAllomorphFactory>().Create(form.Id);
        addToOwner(lexForm);
        Write(lexForm, form.CustomFields);
        Set(lexForm.Form, form.Form);
        lexForm.MorphTypeRA = form.MorphTypeId is { } morphType ? Get<IMoMorphType>(morphType) : null;
        lexForm.IsAbstract = form.IsAbstract;
        lexForm.LiftResidue = form.LiftResidue;
        switch (lexForm)
        {
            case IMoStemAllomorph stem:
                Refer(stem.PhoneEnvRC, form.EnvironmentIds);
                stem.StemNameRA = GetOrNull<IMoStemName>(form.StemNameId);
                break;
            case IMoAffixAllomorph affix:
                Refer(affix.PhoneEnvRC, form.EnvironmentIds);
                Refer(affix.PositionRS, form.InfixPositionIds);
                Refer(affix.InflectionClassesRC, form.InflectionClassIds);
                affix.MsEnvPartOfSpeechRA = GetOrNull<IPartOfSpeech>(form.RequiredPartOfSpeechId);
                Write(form.RequiredFeatures, features => affix.MsEnvFeaturesOA = features);
                break;
        }
    }

    private void WriteSense(FwSense sense)
    {
        var lexSense = Get<ILexSense>(sense.Id);
        Write(lexSense, sense.CustomFields);
        lexSense.MorphoSyntaxAnalysisRA = sense.GrammaticalInfo is { } info ? Get<IMoMorphSynAnalysis>(info.Id) : null;
        Set(lexSense.Exemplar, sense.Exemplar);
        lexSense.ScientificName = ToTsString(sense.ScientificName);
        lexSense.Source = ToTsString(sense.Source);
        Set(lexSense.Restrictions, sense.Restrictions);
        Set(lexSense.EncyclopedicInfo, sense.EncyclopedicInfo);
        Set(lexSense.GeneralNote, sense.GeneralNote);
        Set(lexSense.AnthroNote, sense.AnthropologyNote);
        Set(lexSense.DiscourseNote, sense.DiscourseNote);
        Set(lexSense.GrammarNote, sense.GrammarNote);
        Set(lexSense.PhonologyNote, sense.PhonologyNote);
        Set(lexSense.SemanticsNote, sense.SemanticsNote);
        Set(lexSense.SocioLinguisticsNote, sense.SociolinguisticsNote);
        Set(lexSense.Bibliography, sense.Bibliography);
        Refer(lexSense.UsageTypesRC, sense.UsageTypes.Select(p => p.Id));
        Refer(lexSense.DialectLabelsRS, sense.DialectLabels.Select(p => p.Id));
        Refer(lexSense.DomainTypesRC, sense.DomainTypes.Select(p => p.Id));
        Refer(lexSense.DoNotPublishInRC, sense.DoNotPublishIn.Select(p => p.Id));
        Refer(lexSense.AnthroCodesRC, sense.AnthropologyCodeIds);
        Refer(lexSense.ThesaurusItemsRC, sense.ThesaurusItemIds);
        lexSense.ImportResidue = ToTsString(sense.ImportResidue);
        lexSense.LiftResidue = sense.LiftResidue;
        lexSense.SenseTypeRA = sense.SenseType is { } senseType ? Get<ICmPossibility>(senseType.Id) : null;
        lexSense.StatusRA = sense.Status is { } status ? Get<ICmPossibility>(status.Id) : null;
        foreach (var example in sense.ExampleSentences.Cast<FwExampleSentence>()) WriteExample(example);
        foreach (var picture in sense.Pictures.Cast<FwPicture>())
        {
            var lexPicture = Get<ICmPicture>(picture.Id);
            Refer(lexPicture.DoNotPublishInRC, picture.DoNotPublishIn.Select(p => p.Id));
            // The sync helpers made a file object of their own, or none when the file isn't on disk.
            lexPicture.PictureFileRA = GetOrNull<ICmFile>(picture.FileId);
        }
        foreach (var note in sense.ExtendedNotes)
        {
            var lexNote = Services.GetInstance<ILexExtendedNoteFactory>().Create(note.Id);
            lexSense.ExtendedNoteOS.Add(lexNote);
            lexNote.ExtendedNoteTypeRA = note.Type is { } type ? Get<ICmPossibility>(type.Id) : null;
            Set(lexNote.Discussion, note.Discussion);
            foreach (var example in note.Examples.Cast<FwExampleSentence>())
            {
                target.CreateExampleSentence(lexSense, example);
                lexNote.ExamplesOS.Add(Get<ILexExampleSentence>(example.Id));
                WriteExample(example);
            }
        }
    }

    private void WriteExample(FwExampleSentence example)
    {
        var lexExample = Get<ILexExampleSentence>(example.Id);
        Write(lexExample, example.CustomFields);
        Refer(lexExample.DoNotPublishInRC, example.DoNotPublishIn.Select(p => p.Id));
        foreach (var type in example.TranslationTypes)
            lexExample.TranslationsOC.Single(t => t.Guid == type.TranslationId).TypeRA = GetOrNull<ICmPossibility>(type.TypeId);
        lexExample.LiftResidue = example.LiftResidue;
    }

    private void CreateMsa(ILexEntry lexEntry, FwGrammaticalInfo info)
    {
        T Add<T>(T msa) where T : IMoMorphSynAnalysis
        {
            lexEntry.MorphoSyntaxAnalysesOC.Add(msa);
            msa.LiftResidue = info.LiftResidue;
            return msa;
        }
        IPartOfSpeech? Pos(Guid? id) => GetOrNull<IPartOfSpeech>(id);
        IMoInflClass? InflectionClass(Guid? id) => GetOrNull<IMoInflClass>(id);
        switch (info.Kind)
        {
            case FwGrammaticalInfoKind.Stem:
                var stem = Add(Services.GetInstance<IMoStemMsaFactory>().Create(info.Id));
                stem.PartOfSpeechRA = Pos(info.PartOfSpeechId);
                stem.InflectionClassRA = InflectionClass(info.InflectionClassId);
                Write(info.Features, features => stem.MsFeaturesOA = features);
                break;
            case FwGrammaticalInfoKind.InflectionalAffix:
                var inflectional = Add(Services.GetInstance<IMoInflAffMsaFactory>().Create(info.Id));
                inflectional.PartOfSpeechRA = Pos(info.PartOfSpeechId);
                Refer(inflectional.SlotsRC, info.Slots.Select(slot => slot.Id));
                Write(info.Features, features => inflectional.InflFeatsOA = features);
                break;
            case FwGrammaticalInfoKind.DerivationalAffix:
                var derivational = Add(Services.GetInstance<IMoDerivAffMsaFactory>().Create(info.Id));
                derivational.FromPartOfSpeechRA = Pos(info.FromPartOfSpeechId);
                derivational.ToPartOfSpeechRA = Pos(info.ToPartOfSpeechId);
                derivational.FromInflectionClassRA = InflectionClass(info.FromInflectionClassId);
                derivational.ToInflectionClassRA = InflectionClass(info.ToInflectionClassId);
                Write(info.FromFeatures, features => derivational.FromMsFeaturesOA = features);
                Write(info.ToFeatures, features => derivational.ToMsFeaturesOA = features);
                break;
            case FwGrammaticalInfoKind.UnclassifiedAffix:
                var unclassified = Add(Services.GetInstance<IMoUnclassifiedAffixMsaFactory>().Create(info.Id));
                unclassified.PartOfSpeechRA = Pos(info.PartOfSpeechId);
                break;
            case FwGrammaticalInfoKind.DerivationalStep:
                var step = Add(Services.GetInstance<IMoDerivStepMsaFactory>().Create(info.Id));
                step.PartOfSpeechRA = Pos(info.PartOfSpeechId);
                step.InflectionClassRA = InflectionClass(info.InflectionClassId);
                Write(info.Features, features => step.MsFeaturesOA = features);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(info), info.Kind, null);
        }
    }

    private void WriteEntryRefs(FwEntry entry)
    {
        var lexEntry = target.EntriesRepository.GetObject(entry.Id);
        // The sync helpers made one reference from Components and ComplexFormTypes; EntryRefs has the real ones.
        lexEntry.EntryRefsOS.Clear();
        foreach (var entryRef in entry.EntryRefs)
        {
            var lexRef = Services.GetInstance<ILexEntryRefFactory>().Create(entryRef.Id);
            lexEntry.EntryRefsOS.Add(lexRef);
            lexRef.RefType = (int)entryRef.Kind;
            // liblcm fills the types and the other two component lists when components are added, so those go last.
            Refer(lexRef.ComponentLexemesRS, entryRef.ComponentIds);
            Refer(lexRef.ComplexEntryTypesRS, entryRef.ComplexFormTypeIds);
            Refer(lexRef.VariantEntryTypesRS, entryRef.VariantTypeIds);
            Refer(lexRef.PrimaryLexemesRS, entryRef.PrimaryComponentIds);
            Refer(lexRef.ShowComplexFormsInRS, entryRef.ShowComplexFormInIds);
            lexRef.HideMinorEntry = entryRef.HideMinorEntry ? 1 : 0;
            Set(lexRef.Summary, entryRef.Summary);
            lexRef.LiftResidue = entryRef.LiftResidue;
        }
    }

    private void WriteRelationType(FwLexicalRelationType type, ILexRefType lcm)
    {
        Set(lcm.Name, type.Name);
        Set(lcm.Abbreviation, type.Abbreviation);
        Set(lcm.ReverseName, type.ReverseName);
        Set(lcm.ReverseAbbreviation, type.ReverseAbbreviation);
        lcm.MappingType = type.MappingType;
        foreach (var relation in type.Relations)
        {
            var lexReference = Services.GetInstance<ILexReferenceFactory>().Create(relation.Id, lcm);
            Set(lexReference.Name, relation.Name);
            Set(lexReference.Comment, relation.Comment);
            Refer(lexReference.TargetsRS, relation.TargetIds);
            lexReference.LiftResidue = relation.LiftResidue;
        }
    }

    private T Get<T>(Guid id) where T : ICmObject => (T)Services.GetObject(id);
    private T? GetOrNull<T>(Guid? id) where T : class, ICmObject => id is { } guid ? Get<T>(guid) : null;

    private T Create<T>(Guid id) where T : ICmObject
    {
        // liblcm registers IStTextFactory, not the ILcmFactory<IStText> it implements.
        var factory = typeof(T).Assembly.GetType($"{typeof(T).FullName}Factory", throwOnError: true)!;
        return ((ILcmFactory<T>)Services.GetService(factory)!).Create(id);
    }

    private void Refer<T>(ILcmReferenceSequence<T> field, IEnumerable<Guid> ids) where T : class, ICmObject
    {
        field.Clear();
        foreach (var id in ids) field.Add(Get<T>(id));
    }

    private void Refer<T>(ILcmReferenceCollection<T> field, IEnumerable<Guid> ids) where T : class, ICmObject
    {
        field.Clear();
        foreach (var id in ids) field.Add(Get<T>(id));
    }

    private ITsString? ToTsString(RichString? value) =>
        value is null ? null : RichTextMapping.ToTsString(value, ws => target.GetWritingSystemHandle(ws));

    /// <summary>Makes the field hold exactly these alternatives: the template's own text goes.</summary>
    private void Set(ITsMultiString field, MultiString value)
    {
        Clear(field);
        foreach (var (ws, text) in value.Values) field.SetString(target, ws, text);
    }

    private void Set(ITsMultiString field, RichMultiString value)
    {
        Clear(field);
        foreach (var (ws, text) in value) field.SetString(target, ws, text);
    }

    private static void Clear(ITsMultiString field)
    {
        var handles = new List<int>();
        for (var i = 0; i < field.StringCount; i++)
        {
            field.GetStringFromIndex(i, out var ws);
            handles.Add(ws);
        }
        foreach (var ws in handles) field.set_String(ws, null);
    }
}
