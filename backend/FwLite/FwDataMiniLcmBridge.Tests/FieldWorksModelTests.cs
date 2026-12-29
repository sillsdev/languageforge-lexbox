using System.Text.Json;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.Tests.Fixtures;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
using SIL.LCModel.Application;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.Text;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;

namespace FwDataMiniLcmBridge.Tests;

/// <summary>
/// FwDataMiniLcmApi returns the FieldWorks subclasses (FwEntry, FwSense, ...) so the dictionary renderer can read
/// FLEx data MiniLcm doesn't model. These tests pin that, and that callers reading the base types see no difference.
/// </summary>
[Collection(ProjectLoaderFixture.Name)]
public class FieldWorksModelTests(ProjectLoaderFixture fixture) : IAsyncLifetime
{
    private readonly Guid _entryId = Guid.NewGuid();
    private readonly Guid _senseId = Guid.NewGuid();
    private readonly Guid _exampleId = Guid.NewGuid();
    private readonly Guid _pictureId = Guid.NewGuid();
    private readonly Guid _partOfSpeechId = Guid.NewGuid();
    private FwDataMiniLcmApi _api = null!;
    private ComplexFormType _complexFormType = null!;

    public async Task InitializeAsync()
    {
        _api = fixture.NewProjectApi("FieldWorksModelTests", "en", "en");
        await using var stream = new MemoryStream([1, 2, 3, 4]);
        var saved = await _api.SaveFile(stream,
            new LcmFileMetadata($"picture-{Guid.NewGuid()}.png", "image/png", "Test Author", DateTimeOffset.UtcNow));
        var partOfSpeech = await _api.CreatePartOfSpeech(new PartOfSpeech { Id = _partOfSpeechId, Name = { { "en", "noun" } } });
        _complexFormType = await _api.CreateComplexFormType(new ComplexFormType { Id = Guid.NewGuid(), Name = new() { { "en", "compound" } } });
        await _api.CreateEntry(new Entry
        {
            Id = _entryId,
            LexemeForm = { { "en", "house" } },
            ComplexFormTypes = [_complexFormType],
            Senses =
            [
                new Sense
                {
                    Id = _senseId,
                    Gloss = { { "en", "dwelling" } },
                    PartOfSpeechId = partOfSpeech.Id,
                    ExampleSentences = [new ExampleSentence { Id = _exampleId, Sentence = { { "en", new RichString("a house", "en") } } }],
                    Pictures = [new Picture { Id = _pictureId, MediaUri = saved.MediaUri!.Value }],
                }
            ]
        });
    }

    public Task DisposeAsync()
    {
        _api.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GetEntry_ReturnsFieldWorksTypesAllTheWayDown()
    {
        var entry = await _api.GetEntry(_entryId);

        entry.Should().BeOfType<FwEntry>();
        entry!.ComplexFormTypes.Should().ContainSingle().Which.Should().BeOfType<FwComplexFormType>();
        var sense = entry.Senses.Should().ContainSingle().Which.Should().BeOfType<FwSense>().Subject;
        sense.PartOfSpeech.Should().BeOfType<FwPartOfSpeech>();
        sense.ExampleSentences.Should().ContainSingle().Which.Should().BeOfType<FwExampleSentence>();
        sense.Pictures.Should().ContainSingle().Which.Should().BeOfType<FwPicture>();
    }

    [Fact]
    public async Task EveryReadMethod_ReturnsFieldWorksTypes()
    {
        (await _api.GetEntries().ToArrayAsync()).Should().AllBeOfType<FwEntry>();
        (await _api.SearchEntries("house").ToArrayAsync()).Should().AllBeOfType<FwEntry>();
        (await _api.GetSense(_entryId, _senseId)).Should().BeOfType<FwSense>();
        (await _api.GetExampleSentence(_entryId, _senseId, _exampleId)).Should().BeOfType<FwExampleSentence>();
        (await _api.GetPicture(_entryId, _senseId, _pictureId)).Should().BeOfType<FwPicture>();
        (await _api.GetPartOfSpeech(_partOfSpeechId)).Should().BeOfType<FwPartOfSpeech>();
        (await _api.GetPartsOfSpeech().ToArrayAsync()).Should().AllBeOfType<FwPartOfSpeech>();
        (await _api.GetComplexFormType(_complexFormType.Id)).Should().BeOfType<FwComplexFormType>();
        (await _api.GetComplexFormTypes().ToArrayAsync()).Should().AllBeOfType<FwComplexFormType>();
        var writingSystems = await _api.GetWritingSystems();
        var fwWritingSystems = (await _api.GetFwWritingSystems())!;
        writingSystems.Vernacular.Concat(writingSystems.Analysis).Should().NotBeEmpty().And.AllBeOfType<FwWritingSystem>();
        fwWritingSystems.AllVernacular.Select(ws => ws.WsId).Should().Contain(writingSystems.Vernacular.Select(ws => ws.WsId));
        fwWritingSystems.AllAnalysis.Select(ws => ws.WsId).Should().Contain(writingSystems.Analysis.Select(ws => ws.WsId));
        (await _api.GetWritingSystem("en", WritingSystemType.Vernacular)).Should().BeOfType<FwWritingSystem>();
    }

    /// <summary>JS interop and the REST API write a single object as <see cref="IObjectWithId"/>.</summary>
    [Fact]
    public async Task FieldWorksTypes_AreWrittenAsTheirMiniLcmType()
    {
        // FLEx has no id for one
        var writingSystem = (await _api.GetWritingSystem("en", WritingSystemType.Vernacular))!;
        writingSystem.Id = Guid.NewGuid();
        IObjectWithId[] objects =
        [
            (await _api.GetEntry(_entryId))!,
            (await _api.GetSense(_entryId, _senseId))!,
            (await _api.GetExampleSentence(_entryId, _senseId, _exampleId))!,
            (await _api.GetPartOfSpeech(_partOfSpeechId))!,
            (await _api.GetComplexFormType(_complexFormType.Id))!,
            await _api.CreateSemanticDomain(new SemanticDomain { Id = Guid.NewGuid(), Code = "1", Name = { { "en", "Sky" } }, Abbreviation = { { "en", "1" } } }),
            writingSystem,
        ];
        objects.Select(o => o.GetType().Name).Should().OnlyContain(name => name.StartsWith("Fw"));

        foreach (var obj in objects)
        {
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(obj));
            json.RootElement.GetProperty("$type").GetString().Should().Be(obj.GetType().Name["Fw".Length..]);
        }
        JsonSerializer.Serialize(objects[0]).Should().NotContain(nameof(FwEntry.EntryRefs));
    }

    [Fact]
    public async Task WritingSystemsWithoutADefinition_DoNotStopAnything()
    {
        var before = (await _api.GetFwWritingSystems())!;
        NonUndoableUnitOfWorkHelper.Do(_api.Cache.ServiceLocator.ActionHandler,
            () => _api.Cache.LangProject.CurPronunWss = "en qaa-x-undefined");

        (await _api.GetWritingSystems()).Vernacular.Should().NotBeEmpty();
        (await _api.GetFwWritingSystems())!.CurrentPronunciation.Select(ws => ws.WsId.Code).Should().Equal("en");
        before.AllVernacular.Should().NotBeEmpty();
    }

    [Fact]
    public async Task PartOfSpeech_CarriesFlexAbbreviation()
    {
        var lcmPos = _api.Cache.ServiceLocator.GetInstance<IPartOfSpeechRepository>().GetObject(_partOfSpeechId);
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Set abbreviation", "Undo set abbreviation", _api.Cache.ServiceLocator.ActionHandler,
            () => lcmPos.Abbreviation.set_String(_api.GetWritingSystemHandle("en", WritingSystemType.Analysis), "n"));

        var partOfSpeech = (await _api.GetPartOfSpeech(_partOfSpeechId)).Should().BeOfType<FwPartOfSpeech>().Subject;
        partOfSpeech.Abbreviation["en"].Should().Be("n");
        var sense = await _api.GetSense(_entryId, _senseId);
        sense!.PartOfSpeech.Should().BeOfType<FwPartOfSpeech>().Which.Abbreviation["en"].Should().Be("n");
    }

    [Fact]
    public async Task EntryAndSense_CarryFlexDictionaryFields()
    {
        var publication = await _api.CreatePublication(new Publication { Id = Guid.NewGuid(), Name = { { "en", "School" } } });
        var services = _api.Cache.ServiceLocator;
        var lexEntry = services.GetInstance<ILexEntryRepository>().GetObject(_entryId);
        var lexSense = services.GetInstance<ILexSenseRepository>().GetObject(_senseId);
        var lcmPos = services.GetInstance<IPartOfSpeechRepository>().GetObject(_partOfSpeechId);
        var en = _api.GetWritingSystemHandle("en", WritingSystemType.Analysis);
        var usageId = Guid.NewGuid();
        IMoInflAffixSlot slot = null!;
        IMoInflAffMsa msa = null!;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Set FLEx fields", "Undo", services.ActionHandler, () =>
        {
            var etymology = services.GetInstance<ILexEtymologyFactory>().Create();
            lexEntry.EtymologyOS.Add(etymology);
            etymology.Form.set_String(en, "casa");
            lexEntry.DoNotShowMainEntryInRC.Add(services.GetInstance<ICmPossibilityRepository>().GetObject(publication.Id));
            lexEntry.SummaryDefinition.set_String(en, "a building");

            var lexDb = _api.Cache.LangProject.LexDbOA;
            lexDb.UsageTypesOA ??= services.GetInstance<ICmPossibilityListFactory>().Create();
            var usage = services.GetInstance<ICmPossibilityFactory>().Create(usageId, lexDb.UsageTypesOA);
            usage.Abbreviation.set_String(en, "arch");
            lexSense.UsageTypesRC.Add(usage);
            lexSense.ScientificName = TsStringUtils.MakeString("Domus", en);

            slot = services.GetInstance<IMoInflAffixSlotFactory>().Create();
            lcmPos.AffixSlotsOC.Add(slot);
            slot.Name.set_String(en, "tense");
            msa = services.GetInstance<IMoInflAffMsaFactory>().Create();
            lexEntry.MorphoSyntaxAnalysesOC.Add(msa);
            msa.PartOfSpeechRA = lcmPos;
            msa.SlotsRC.Add(slot);
            lexSense.MorphoSyntaxAnalysisRA = msa;

            var type = (ILexEntryType)services.GetInstance<ICmPossibilityRepository>().GetObject(_complexFormType.Id);
            type.Abbreviation.set_String(en, "cpd");
            type.ReverseAbbr.set_String(en, "cpd. of");
        });

        var entry = (await _api.GetEntry(_entryId)).Should().BeOfType<FwEntry>().Subject;
        entry.Etymology.Should().ContainSingle().Which.Form["en"].GetPlainText().Should().Be("casa");
        entry.DoNotShowMainEntryIn.Should().ContainSingle().Which.Id.Should().Be(publication.Id);
        entry.SummaryDefinition["en"].GetPlainText().Should().Be("a building");
        var complexFormType = entry.ComplexFormTypes.Should().ContainSingle().Which.Should().BeOfType<FwComplexFormType>().Subject;
        complexFormType.Abbreviation["en"].Should().Be("cpd");
        complexFormType.ReverseAbbr["en"].Should().Be("cpd. of");

        var sense = entry.Senses.Should().ContainSingle().Which.Should().BeOfType<FwSense>().Subject;
        sense.UsageTypes.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = usageId });
        sense.UsageTypes[0].Abbreviation["en"].Should().Be("arch");
        sense.ScientificName!.GetPlainText().Should().Be("Domus");
        sense.GrammaticalInfo.Should().BeEquivalentTo(new
        {
            Id = msa.Guid,
            Kind = FwGrammaticalInfoKind.InflectionalAffix,
            PartOfSpeechId = _partOfSpeechId,
        });
        sense.GrammaticalInfo!.Slots.Should().ContainSingle().Which.Name["en"].Should().Be("tense");
    }

    [Fact]
    public async Task Entry_CarriesFlexStructure()
    {
        var services = _api.Cache.ServiceLocator;
        var lexDb = _api.Cache.LangProject.LexDbOA;
        var lexEntry = services.GetInstance<ILexEntryRepository>().GetObject(_entryId);
        var lexSense = services.GetInstance<ILexSenseRepository>().GetObject(_senseId);
        var main = await _api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "home" } }, Senses = [new Sense { Id = Guid.NewGuid() }] });
        var parentDomain = await _api.CreateSemanticDomain(new SemanticDomain { Id = Guid.NewGuid(), Code = "1", Name = { { "en", "Sky" } }, Abbreviation = { { "en", "1" } } });
        var en = _api.GetWritingSystemHandle("en", WritingSystemType.Analysis);
        var (subsenseId, variantTypeId, relationTypeId, noteId, domainId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        ILexEntryRef variantRef = null!;
        ILexReference relation = null!;
        ILexPronunciation pronunciation = null!;
        UndoableUnitOfWorkHelper.DoUsingNewOrCurrentUOW("Set FLEx structure", "Undo", services.ActionHandler, () =>
        {
            services.GetInstance<ILexSenseFactory>().Create(subsenseId, lexSense);

            var variantType = services.GetInstance<ILexEntryTypeFactory>().Create(variantTypeId);
            lexDb.VariantEntryTypesOA.PossibilitiesOS[0].SubPossibilitiesOS.Add(variantType);
            variantType.Name.set_String(en, "respelling");
            variantRef = services.GetInstance<ILexEntryRefFactory>().Create();
            lexEntry.EntryRefsOS.Add(variantRef);
            variantRef.RefType = LexEntryRefTags.krtVariant;
            variantRef.ComponentLexemesRS.Add(services.GetInstance<ILexEntryRepository>().GetObject(main.Id));
            variantRef.VariantEntryTypesRS.Clear();
            variantRef.VariantEntryTypesRS.Add(variantType);
            variantRef.HideMinorEntry = 1;

            lexDb.ReferencesOA ??= services.GetInstance<ICmPossibilityListFactory>().Create();
            var relationType = services.GetInstance<ILexRefTypeFactory>().Create(relationTypeId);
            lexDb.ReferencesOA.PossibilitiesOS.Add(relationType);
            relationType.Name.set_String(en, "part");
            relationType.ReverseName.set_String(en, "whole");
            relationType.MappingType = (int)LexRefTypeTags.MappingTypes.kmtSenseTree;
            relation = services.GetInstance<ILexReferenceFactory>().Create();
            relationType.MembersOC.Add(relation);
            relation.TargetsRS.Add(lexSense);
            relation.TargetsRS.Add(services.GetInstance<ILexSenseRepository>().GetObject(subsenseId));

            pronunciation = services.GetInstance<ILexPronunciationFactory>().Create();
            lexEntry.PronunciationsOS.Add(pronunciation);
            pronunciation.Form.set_String(en, "haus");
            var note = services.GetInstance<ILexExtendedNoteFactory>().Create(noteId);
            lexSense.ExtendedNoteOS.Add(note);
            note.Discussion.set_String(en, "rarely said");

            services.GetInstance<ICmSemanticDomainRepository>().GetObject(parentDomain.Id).SubPossibilitiesOS.Add(services.GetInstance<ICmSemanticDomainFactory>().Create(domainId));
            lexEntry.LexemeFormOA.IsAbstract = true;
        });

        var entry = (await _api.GetEntry(_entryId)).Should().BeOfType<FwEntry>().Subject;
        entry.Senses.Cast<FwSense>().Select(s => (s.Id, s.ParentSenseId)).Should().Equal((_senseId, null), (subsenseId, _senseId));
        var entryRef = entry.EntryRefs.Should().ContainSingle(r => r.Kind == FwEntryRefKind.Variant).Subject;
        entryRef.Should().BeEquivalentTo(new
        {
            Id = variantRef.Guid,
            HideMinorEntry = true,
            ComponentIds = new[] { main.Id },
            VariantTypeIds = new[] { variantTypeId },
        });
        entry.EntryRefs.Should().ContainSingle(r => r.Kind == FwEntryRefKind.ComplexForm)
            .Which.ComplexFormTypeIds.Should().Equal(_complexFormType.Id);
        entry.LexemeFormAllomorph.Should().BeEquivalentTo(new { Id = lexEntry.LexemeFormOA.Guid, IsAbstract = true, IsAffix = false });
        entry.Pronunciations.Should().ContainSingle().Which.Form["en"].Should().Be("haus");
        entry.Senses.Cast<FwSense>().First().ExtendedNotes.Should().ContainSingle()
            .Which.Discussion["en"].GetPlainText().Should().Be("rarely said");

        (await _api.GetFwVariantTypes().SingleAsync(t => t.Id == variantTypeId)).ParentId
            .Should().Be(lexDb.VariantEntryTypesOA.PossibilitiesOS[0].Guid);
        var type = await _api.GetLexicalRelationTypes().SingleAsync(t => t.Id == relationTypeId);
        type.ReverseName["en"].Should().Be("whole");
        type.Relations.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = relation.Guid, TargetIds = new[] { _senseId, subsenseId } });
        (await _api.GetSemanticDomain(domainId)).Should().BeOfType<FwSemanticDomain>()
            .Which.ParentId.Should().Be(parentDomain.Id);
    }

    [Fact]
    public async Task CustomFields_AreReadWithTheirDefinitions()
    {
        using var api = fixture.NewProjectApi("FieldWorksCustomFieldTests", "en", "en");
        var services = api.Cache.ServiceLocator;
        var en = api.GetWritingSystemHandle("en", WritingSystemType.Analysis);
        var (listId, itemId) = (Guid.NewGuid(), Guid.NewGuid());
        var fields = new Dictionary<string, int>();
        NonUndoableUnitOfWorkHelper.Do(services.ActionHandler, () =>
        {
            var list = services.GetInstance<ICmPossibilityListFactory>().CreateUnowned(listId, "Articles", WritingSystemServices.kwsAnals);
            var item = services.GetInstance<ICmCustomItemFactory>().Create(itemId);
            list.PossibilitiesOS.Add(item);
            item.Name.set_String(en, "the");

            var metadata = services.GetInstance<IFwMetaDataCacheManaged>();
            void Add(string className, string name, CellarPropertyType type, int destination = 0, Guid listRoot = default) =>
                fields[name] = metadata.AddCustomField(className, name, type, destination, "help", WritingSystemServices.kwsAnal, listRoot);
            Add("LexEntry", "Plural", CellarPropertyType.String);
            metadata.UpdateCustomField(fields["Plural"], "help", WritingSystemServices.kwsAnal, "Plural form");
            Add("LexEntry", "Count", CellarPropertyType.Integer);
            Add("LexEntry", "Seen", CellarPropertyType.GenDate);
            Add("LexEntry", "Unused", CellarPropertyType.String);
            Add("LexSense", "Comment 2", CellarPropertyType.MultiUnicode);
            Add("LexSense", "Article", CellarPropertyType.ReferenceAtomic, CmCustomItemTags.kClassId, listId);
        });
        var created = await api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "house" } }, Senses = [new Sense { Id = Guid.NewGuid() }] });
        var lexEntry = services.GetInstance<ILexEntryRepository>().GetObject(created.Id);
        var lexSense = lexEntry.SensesOS[0];
        NonUndoableUnitOfWorkHelper.Do(services.ActionHandler, () =>
        {
            var data = (ISilDataAccessManaged)api.Cache.DomainDataByFlid;
            data.SetString(lexEntry.Hvo, fields["Plural"], TsStringUtils.MakeString("houses", en));
            data.SetInt(lexEntry.Hvo, fields["Count"], 3);
            data.SetGenDate(lexEntry.Hvo, fields["Seen"], new GenDate(GenDate.PrecisionType.Approximate, 0, 0, 1985, true));
            data.get_MultiStringProp(lexSense.Hvo, fields["Comment 2"]).set_String(en, TsStringUtils.MakeString("hm", en));
            data.SetObjProp(lexSense.Hvo, fields["Article"], services.GetObject(itemId).Hvo);
        });

        var definitions = await api.GetCustomFieldDefinitions().ToArrayAsync();
        definitions.Select(d => (d.EntityType, d.Id.Name, d.Id.Type)).Should().BeEquivalentTo(new[]
        {
            (CustomFieldEntityType.Entry, "Plural", CustomFieldType.SingleLineString),
            (CustomFieldEntityType.Entry, "Count", CustomFieldType.Number),
            (CustomFieldEntityType.Entry, "Seen", CustomFieldType.Date),
            (CustomFieldEntityType.Entry, "Unused", CustomFieldType.SingleLineString),
            (CustomFieldEntityType.Sense, "Comment 2", CustomFieldType.SingleLineMultiString),
            (CustomFieldEntityType.Sense, "Article", CustomFieldType.SingleItemReference),
        });
        CustomFieldDefinition Definition(string name) => definitions.Single(d => d.Id.Name == name);
        Definition("Plural").Should().BeEquivalentTo(new { Label = "Plural form", Description = "help", WritingSystem = CustomFieldWritingSystem.FirstAnalysis });
        Definition("Article").ListId.Should().Be(listId);
        (await api.GetPossibilities(listId)).Should().ContainSingle().Which.Name["en"].Should().Be("the");

        var entry = (FwEntry)(await api.GetEntry(created.Id))!;
        entry.CustomFields.Keys.Select(id => id.Name).Should().BeEquivalentTo("Plural", "Count", "Seen");
        entry.CustomFields[Definition("Plural").Id].Should().Match<CustomFieldValue>(v => ((RichString)v.Value!).GetPlainText() == "houses");
        entry.CustomFields[Definition("Count").Id].Value.Should().Be(3m);
        entry.CustomFields[Definition("Seen").Id].Value.Should().Be(new CustomFieldDate(1985, 0, 0, CustomFieldDatePrecision.Approximate, false));
        var sense = (FwSense)entry.Senses.Single();
        sense.CustomFields[Definition("Comment 2").Id].Value.Should().BeOfType<MultiString>().Which["en"].Should().Be("hm");
        sense.CustomFields[Definition("Article").Id].Value.Should().Be(itemId);
    }

    [Fact]
    public async Task SerializedAsEntry_MatchesAPlainEntry()
    {
        // Sync snapshots, the viewer and every other caller declare Entry, so the JSON must not change.
        var entry = await _api.GetEntry(_entryId);
        var plain = entry!.Copy();
        plain.Should().BeOfType<Entry>();

        JsonSerializer.Serialize<Entry>(entry).Should().Be(JsonSerializer.Serialize(plain));
    }
}
