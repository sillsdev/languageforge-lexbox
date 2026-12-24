using FluentAssertions.Equivalency;
using FwLiteProjectSync.Tests.Fixtures;
using LcmCrdt.FieldWorks;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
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
        });
    }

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

        // The entry, the relation type, and the relation in it.
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().Be(3);
        var reader = Service.OpenReader();
        ((FwEntry)(await reader.GetEntry(_entryId))!).LexemeFormAllomorph!.IsAbstract.Should().BeTrue();
        (await reader.GetLexicalRelationTypes().ToListAsync()).SelectMany(t => t.Relations).Should().BeEmpty();
        (await Service.CopyFrom(_fixture.FwDataApi)).Should().Be(0);
    }

    [Fact]
    public async Task ImportAndSyncStoreTheData()
    {
        var (fwdata, crdt) = (_fixture.FwDataApi, _fixture.CrdtApi);
        await _fixture.SyncService.Import(crdt, fwdata);
        (await Read()).Should().BeEquivalentTo(await fwdata.GetEntry(_entryId), Same);
        (await Service.CopyFrom(fwdata)).Should().Be(0, "the import stored all of it");

        var snapshot = await _fixture.RegenerateAndGetSnapshot();
        Write(services => services.GetInstance<ILexEntryRepository>().GetObject(_entryId).LexemeFormOA.IsAbstract = true);
        var created = await crdt.CreateEntry(new Entry { LexemeForm = { { "en", "made in FW Lite" } } });

        await _fixture.SyncService.SyncDryRun(crdt, fwdata, snapshot);
        (await Read()).LexemeFormAllomorph!.IsAbstract.Should().BeFalse("a dry run changes nothing");

        await _fixture.SyncService.Sync(crdt, fwdata, snapshot);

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
