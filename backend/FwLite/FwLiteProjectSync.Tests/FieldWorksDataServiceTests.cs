using FluentAssertions.Equivalency;
using FwLiteProjectSync.Tests.Fixtures;
using LcmCrdt;
using LcmCrdt.FieldWorks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniLcm;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.Text;
using SIL.LCModel.Infrastructure;

namespace FwLiteProjectSync.Tests;

/// <summary>FwLiteRoundTrip.Tests checks the same against whole projects, but only on request.</summary>
public class FieldWorksDataServiceTests : IAsyncLifetime
{
    private readonly SyncFixture _fixture = SyncFixture.Create($"fw-data-{Guid.NewGuid():N}"[..16], nameof(FieldWorksDataServiceTests));
    private FieldWorksDataService Service => _fixture.Services.GetRequiredService<FieldWorksDataService>();
    private readonly Guid _entryId = Guid.NewGuid();
    private readonly Guid _senseId = Guid.NewGuid();
    private readonly Guid _subsenseId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _fixture.InitializeAsync();
        var api = _fixture.FwDataApi;
        var (listField, numberField) = (0, 0);
        // The API reads the definitions once, with the first entry.
        Write(services =>
        {
            var metadata = services.GetInstance<IFwMetaDataCacheManaged>();
            listField = metadata.AddCustomField("LexEntry", "Kind", CellarPropertyType.ReferenceAtomic,
                CmPossibilityTags.kClassId, "", -1, api.Cache.LangProject.LexDbOA.DomainTypesOA.Guid);
            numberField = metadata.AddCustomField("LexEntry", "Size", CellarPropertyType.Integer, 0, "", -1, Guid.Empty);
        });
        await api.CreatePartOfSpeech(new PartOfSpeech { Id = Guid.NewGuid(), Name = { { "en", "Noun" } } });
        await api.CreateSemanticDomain(new SemanticDomain { Id = Guid.NewGuid(), Code = "1", Name = { { "en", "Sky" } }, Abbreviation = { { "en", "1" } } });
        var main = await api.CreateEntry(new Entry { Id = Guid.NewGuid(), LexemeForm = { { "en", "home" } } });
        await api.CreateEntry(new Entry
        {
            Id = _entryId,
            LexemeForm = { { "en", "house" } },
            Senses =
            [
                new Sense
                {
                    Id = _senseId,
                    Gloss = { { "en", "building" } },
                    ExampleSentences = [new ExampleSentence { Id = Guid.NewGuid(), Sentence = { { "en", new RichString("a big house", "en") } } }]
                }
            ]
        });
        Write(services =>
        {
            var en = api.GetWritingSystemHandle("en", WritingSystemType.Analysis);
            var lexDb = api.Cache.LangProject.LexDbOA;
            var entry = services.GetInstance<ILexEntryRepository>().GetObject(_entryId);
            var sense = services.GetInstance<ILexSenseRepository>().GetObject(_senseId);
            services.GetInstance<ILexSenseFactory>().Create(_subsenseId, sense);

            var entryRef = services.GetInstance<ILexEntryRefFactory>().Create();
            entry.EntryRefsOS.Add(entryRef);
            entryRef.RefType = LexEntryRefTags.krtVariant;
            entryRef.ComponentLexemesRS.Add(services.GetInstance<ILexEntryRepository>().GetObject(main.Id));

            var note = services.GetInstance<ILexExtendedNoteFactory>().Create();
            sense.ExtendedNoteOS.Add(note);
            var noteExample = services.GetInstance<ILexExampleSentenceFactory>().Create();
            note.ExamplesOS.Add(noteExample);
            noteExample.Example.set_String(en, "an example in a note");
            // Not every list of the test template has items.
            foreach (var list in new[] { lexDb.UsageTypesOA, lexDb.DomainTypesOA, lexDb.PublicationTypesOA })
            {
                if (list.PossibilitiesOS.Count > 0) continue;
                var item = services.GetInstance<ICmPossibilityFactory>().Create();
                list.PossibilitiesOS.Add(item);
                item.Name.set_String(en, "added");
            }
            sense.UsageTypesRC.Add(lexDb.UsageTypesOA.PossibilitiesOS[0]);
            sense.DoNotPublishInRC.Add(lexDb.PublicationTypesOA.PossibilitiesOS[0]);
            sense.ExamplesOS[0].DoNotPublishInRC.Add(lexDb.PublicationTypesOA.PossibilitiesOS[0]);

            lexDb.ReferencesOA ??= services.GetInstance<ICmPossibilityListFactory>().Create();
            var relationType = services.GetInstance<ILexRefTypeFactory>().Create();
            lexDb.ReferencesOA.PossibilitiesOS.Add(relationType);
            relationType.Name.set_String(en, "part");
            var relation = services.GetInstance<ILexReferenceFactory>().Create();
            relationType.MembersOC.Add(relation);
            relation.TargetsRS.Add(entry);
            relation.TargetsRS.Add(sense);

            var data = api.Cache.DomainDataByFlid;
            data.SetObjProp(entry.Hvo, listField, lexDb.DomainTypesOA.PossibilitiesOS[0].Hvo);
            data.SetInt(entry.Hvo, numberField, 42);

            AddWhatTheRendererDoesNotNeed(services, entry, sense, en);
        });
    }

    private void AddWhatTheRendererDoesNotNeed(ILcmServiceLocator services, ILexEntry entry, ILexSense sense, int en)
    {
        var project = _fixture.FwDataApi.Cache.LangProject;
        entry.DoNotUseForParsing = true;
        entry.ImportResidue = TsStringUtils.MakeString("left over", en);
        sense.LiftResidue = "<residue/>";

        var pos = (IPartOfSpeech)project.PartsOfSpeechOA.PossibilitiesOS[0];
        var inflectionClass = services.GetInstance<IMoInflClassFactory>().Create();
        pos.InflectionClassesOC.Add(inflectionClass);
        inflectionClass.Name.set_String(en, "first");
        var question = services.GetInstance<ICmDomainQFactory>().Create();
        SemanticDomain.QuestionsOS.Add(question);
        question.Question.set_String(en, "What is up there?");
        SemanticDomain.IsProtected = true;

        project.MsFeatureSystemOA ??= services.GetInstance<IFsFeatureSystemFactory>().Create();
        var feature = services.GetInstance<IFsClosedFeatureFactory>().Create();
        project.MsFeatureSystemOA.FeaturesOC.Add(feature);
        feature.Name.set_String(en, "number");
        var symbol = services.GetInstance<IFsSymFeatValFactory>().Create();
        feature.ValuesOC.Add(symbol);
        symbol.Name.set_String(en, "singular");
        var featureType = services.GetInstance<IFsFeatStrucTypeFactory>().Create();
        project.MsFeatureSystemOA.TypesOC.Add(featureType);
        featureType.FeaturesRS.Add(feature);
        pos.InflectableFeatsRC.Add(feature);

        project.PhonologicalDataOA ??= services.GetInstance<IPhPhonDataFactory>().Create();
        var environment = services.GetInstance<IPhEnvironmentFactory>().Create();
        project.PhonologicalDataOA.EnvironmentsOS.Add(environment);
        environment.StringRepresentation = TsStringUtils.MakeString("/ _ a", en);
        ((IMoStemAllomorph)entry.LexemeFormOA).PhoneEnvRC.Add(environment);

        var index = services.GetInstance<IReversalIndexRepository>().FindOrCreateIndexForWs(en);
        var parent = services.GetInstance<IReversalIndexEntryFactory>().Create();
        index.EntriesOC.Add(parent);
        parent.ReversalForm.set_String(en, "dwelling");
        var child = services.GetInstance<IReversalIndexEntryFactory>().Create();
        parent.SubentriesOS.Add(child);
        child.ReversalForm.set_String(en, "small");
        child.SensesRS.Add(sense);

        var folder = services.GetInstance<ICmFolderFactory>().Create();
        project.PicturesOC.Add(folder);
        var file = services.GetInstance<ICmFileFactory>().Create();
        folder.FilesOC.Add(file);
        file.InternalPath = "Pictures/house.jpg";
    }

    private ICmSemanticDomain SemanticDomain => (ICmSemanticDomain)_fixture.FwDataApi.Cache.LangProject.SemanticDomainListOA.PossibilitiesOS[0];

    private async Task ImportMiniLcmPart() => await _fixture.Services.GetRequiredService<MiniLcmImport>()
        .ImportProject(_fixture.CrdtApi, _fixture.FwDataApi, _fixture.FwDataApi.EntryCount);

    public Task DisposeAsync() => _fixture.DisposeAsync();

    private void Write(Action<ILcmServiceLocator> write)
    {
        var services = _fixture.FwDataApi.Cache.ServiceLocator;
        NonUndoableUnitOfWorkHelper.Do(services.ActionHandler, () => write(services));
    }

    [Fact]
    public async Task ReadsBackWhatTheFieldWorksApiReturns()
    {
        await ImportMiniLcmPart();
        var expected = _fixture.FwDataApi;

        await Service.CopyFrom(expected);

        var actual = Service.OpenReader();
        var entry = (FwEntry)(await expected.GetEntry(_entryId))!;
        entry.EntryRefs.Should().NotBeEmpty();
        entry.CustomFields.Should().HaveCount(2);
        var sense = entry.Senses.Cast<FwSense>().First();
        sense.ExtendedNotes.Should().ContainSingle().Which.Examples.Should().ContainSingle();
        sense.UsageTypes.Should().ContainSingle();

        (await actual.GetEntry(_entryId)).Should().BeEquivalentTo(entry, Same);
        (await actual.GetSense(_senseId)).Should().BeEquivalentTo(await expected.GetSense(_senseId), Same);
        await SameLists(e => e.GetAllEntries(), ordered: false);
        await SameLists(e => e.GetPartsOfSpeech(), ordered: false);
        await SameLists(e => e.GetSemanticDomains(), ordered: false);
        await SameLists(e => e.GetComplexFormTypes(), ordered: true);
        (await actual.GetFwVariantTypes().ToListAsync()).Should().BeEquivalentTo(await expected.GetFwVariantTypes().ToListAsync(), Same)
            .And.Subject.Should().NotBeEmpty();
        (await actual.GetLexicalRelationTypes().ToListAsync()).Should().BeEquivalentTo(await expected.GetLexicalRelationTypes().ToListAsync(), Same)
            .And.Subject.Should().NotBeEmpty();
        (await actual.GetCustomFieldDefinitions().ToListAsync()).Should().BeEquivalentTo(await expected.GetCustomFieldDefinitions().ToListAsync(), Same)
            .And.Subject.Should().HaveCount(2);
        foreach (var list in Enum.GetValues<FwPossibilityListKind>())
            (await actual.GetPossibilities(list)).Should().BeEquivalentTo(await expected.GetPossibilities(list), Same, list.ToString());
        var customListId = expected.Cache.LangProject.LexDbOA.DomainTypesOA.Guid;
        (await actual.GetPossibilities(customListId)).Should().BeEquivalentTo(await expected.GetPossibilities(customListId), Same);

        entry.DoNotUseForParsing.Should().BeTrue();
        entry.LexemeFormAllomorph!.EnvironmentIds.Should().ContainSingle();
        await SameFieldWorksLists(e => e.GetPossibilityLists(), ordered: true);
        await SameFieldWorksLists(e => e.GetPossibilityDetails());
        await SameFieldWorksLists(e => e.GetPartOfSpeechMorphology());
        await SameFieldWorksLists(e => e.GetFeatures());
        await SameFieldWorksLists(e => e.GetFeatureTypes());
        await SameFieldWorksLists(e => e.GetEnvironments(), ordered: true);
        await SameFieldWorksLists(e => e.GetReversalIndexes());
        await SameFieldWorksLists(e => e.GetReversalEntries());
        await SameFieldWorksLists(e => e.GetMediaFolders());
        await SameFieldWorksLists(e => e.GetMediaFiles());
        (await expected.GetLexicon()).Should().NotBeNull();
        (await actual.GetLexicon()).Should().BeEquivalentTo(await expected.GetLexicon(), Same);
        (await actual.GetPossibilityDetails().ToListAsync()).SelectMany(d => d.Questions).Should().ContainSingle();
        (await actual.GetReversalEntries().ToListAsync()).Should().ContainSingle(e => e.ParentId != null).Which.SenseIds.Should().Equal(_senseId);

        async Task SameFieldWorksLists<T>(Func<IFieldWorksReadApi, IAsyncEnumerable<T>> read, bool ordered = false)
        {
            var wanted = await read(expected).ToListAsync();
            wanted.Should().NotBeEmpty(typeof(T).Name);
            (await read(actual).ToListAsync()).Should().BeEquivalentTo(wanted,
                options => ordered ? Same(options).WithStrictOrdering() : Same(options).WithoutStrictOrdering(), typeof(T).Name);
        }

        async Task SameLists<T>(Func<IMiniLcmReadApi, IAsyncEnumerable<T>> read, bool ordered)
        {
            var wanted = await read(expected).ToListAsync();
            wanted.Should().NotBeEmpty();
            (await read(actual).ToListAsync()).Should().BeEquivalentTo(wanted,
                options => ordered ? Same(options).WithStrictOrdering() : Same(options).WithoutStrictOrdering());
        }
    }

    [Fact]
    public async Task CopyingAgainWritesOnlyWhatChanged()
    {
        await ImportMiniLcmPart();
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().BePositive();
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().Be(0);

        Write(services =>
        {
            var entry = services.GetInstance<ILexEntryRepository>().GetObject(_entryId);
            entry.LexemeFormOA.IsAbstract = true;
            _fixture.FwDataApi.Cache.LangProject.LexDbOA.ReferencesOA.PossibilitiesOS.Last().Delete();
        });

        // The entry, the relation type with its details, and the relation in it.
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().Be(4);
        var reader = Service.OpenReader();
        ((FwEntry)(await reader.GetEntry(_entryId))!).LexemeFormAllomorph!.IsAbstract.Should().BeTrue();
        (await reader.GetLexicalRelationTypes().ToListAsync()).SelectMany(t => t.Relations).Should().BeEmpty();
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().Be(0);
    }

    [Fact]
    public async Task DataIsDeletedWithWhatItBelongsTo()
    {
        await ImportMiniLcmPart();
        await Service.CopyFrom(_fixture.FwDataApi);
        var reader = Service.OpenReader();
        var domainId = SemanticDomain.Guid;
        var pos = await reader.GetPartsOfSpeech().FirstAsync();
        (await reader.GetPossibilityDetails().ToListAsync()).Should().Contain(d => d.Id == domainId);
        (await reader.GetPartOfSpeechMorphology().ToListAsync()).Should().Contain(m => m.Id == pos.Id);

        await _fixture.CrdtApi.DeleteSemanticDomain(domainId);
        await _fixture.CrdtApi.DeletePartOfSpeech(pos.Id);
        await _fixture.CrdtApi.DeleteSense(_entryId, _senseId);

        (await reader.GetPossibilityDetails().ToListAsync()).Should().NotContain(d => d.Id == domainId || d.Id == pos.Id);
        (await reader.GetPartOfSpeechMorphology().ToListAsync()).Should().NotContain(m => m.Id == pos.Id);
        (await reader.GetReversalEntries().ToListAsync()).Should().HaveCount(2).And.OnlyContain(e => e.SenseIds.Count == 0);
    }

    [Fact]
    public async Task DeletingAReversalIndexDeletesItsEntries()
    {
        await ImportMiniLcmPart();
        await Service.CopyFrom(_fixture.FwDataApi);
        Write(services => services.GetInstance<IReversalIndexRepository>().AllInstances().ToList().ForEach(index => index.Delete()));

        (await Service.CopyFrom(_fixture.FwDataApi)).Should().BePositive();

        var reader = Service.OpenReader();
        (await reader.GetReversalIndexes().ToListAsync()).Should().BeEmpty();
        (await reader.GetReversalEntries().ToListAsync()).Should().BeEmpty();
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().Be(0);
    }

    [Fact]
    public async Task ImportAndSyncStoreTheData()
    {
        var (fwdata, crdt) = (_fixture.FwDataApi, _fixture.CrdtApi);
        await _fixture.SyncService.Import(crdt, fwdata);
        await _fixture.SyncService.CopyFieldWorksData(fwdata);
        (await Service.OpenReader().GetPossibilityLists().ToListAsync()).Should().BeEmpty("it is off by default");

        _fixture.Services.GetRequiredService<IOptions<LcmCrdtConfig>>().Value.StoreFieldWorksData = true;
        await _fixture.SyncService.CopyFieldWorksData(fwdata);
        (await Read()).Should().BeEquivalentTo(await fwdata.GetEntry(_entryId), Same);
        (await Service.CopyFrom(fwdata)).Should().Be(0, "the import stored all of it");

        var snapshot = await _fixture.RegenerateAndGetSnapshot();
        Write(services => services.GetInstance<ILexEntryRepository>().GetObject(_entryId).LexemeFormOA.IsAbstract = true);
        var created = await crdt.CreateEntry(new Entry { LexemeForm = { { "en", "made in FW Lite" } } });

        await _fixture.SyncService.SyncDryRun(crdt, fwdata, snapshot);
        (await Read()).LexemeFormAllomorph!.IsAbstract.Should().BeFalse("a dry run changes nothing");

        await _fixture.SyncService.Sync(crdt, fwdata, snapshot);
        await _fixture.SyncService.CopyFieldWorksData(fwdata);

        (await Read()).LexemeFormAllomorph!.IsAbstract.Should().BeTrue();
        ((FwEntry)(await Service.OpenReader().GetEntry(created.Id))!).LexemeFormAllomorph
            .Should().NotBeNull("the entry was synced to FwData first");
        (await Service.CopyFrom(fwdata)).Should().Be(0);

        async Task<FwEntry> Read() => (FwEntry)(await Service.OpenReader().GetEntry(_entryId))!;
    }

    /// <summary>The runtime types' properties, except the ones CRDT is known to number or fill in its own way.</summary>
    private static EquivalencyOptions<T> Same<T>(EquivalencyOptions<T> options) => options
        .PreferringRuntimeMemberTypes()
        .ComparingRecordsByMembers()
        .ComparingByValue<CustomFieldId>()
        .ComparingByValue<RichString>()
        .ComparingByValue<MediaUri>()
        .Excluding(info => info.Name == nameof(IOrderable.Order) || info.Name == nameof(PartOfSpeech.Predefined));
}
