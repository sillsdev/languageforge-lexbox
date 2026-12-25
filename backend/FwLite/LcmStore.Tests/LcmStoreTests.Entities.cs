using System.Reflection;
using LcmCrdt;
using Microsoft.EntityFrameworkCore;
using MiniLcm;
using MiniLcm.Models;
using MiniLcm.Models.Lcm;
using MiniLcm.SyncHelpers;
using SIL.LCModel;
using SIL.LCModel.Application;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Core.Text;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;

namespace LcmStore.Tests;

/// <summary>Everything else that is kept in entities: the rest of the entries, lists, relations, reversal indexes, files and the notebook.</summary>
public sealed partial class LcmStoreTests
{
    /// <summary>The properties that no object of the test can have, with the reason.</summary>
    private static readonly HashSet<string> CannotBeFilled =
    [
        // liblcm calculates it, and FW Lite has the same
        "EntryDetails.HomographNumber",
        // Of grammatical info, which has a test of its own
        .. typeof(GrammaticalInfoDetails).GetProperties().Select(property => $"{nameof(GrammaticalInfoDetails)}.{property.Name}"),
    ];

    [Fact]
    public async Task EveryFieldOfEveryEntityComesBack()
    {
        List<Guid> ids = [];
        await AssertComesBack(_lcm, project =>
        {
            var filler = new Filler(project.Cache);
            ids = AddOneOfEach(project, filler).ConvertAll(obj => obj.Guid);
            foreach (var id in ids) filler.Fill(project.Cache.ServiceLocator.GetObject(id));
        });
        await AssertSameInBoth(_lcm);

        var entities = await StoredDetails(_lcm);
        var filled = entities.SelectMany(details => LcmProperties(details.GetType()).Where(p => p.GetValue(details) is not null)
            .Select(p => $"{details.GetType().Name}.{p.Name}")).ToHashSet();
        // A field that FW Lite has too is only there when it's different. Verify makes sure that it's in one of them.
        var all = typeof(LcmDetails).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(LcmDetails)))
            .SelectMany(type => LcmProperties(type).Where(p => p.GetCustomAttribute<InFwLiteAttribute>() is null).Select(p => $"{type.Name}.{p.Name}"));
        all.Except(filled).Except(CannotBeFilled).Should().BeEmpty("this test has to fill every property that holds a field");

        var generic = await Query(_lcm, db => db.LcmObjects.Select(obj => new { obj.ObjectId, obj.ClassName, obj.OwnerId }).ToListAsync());
        var classes = generic.ToDictionary(obj => obj.ObjectId, obj => obj.ClassName);
        generic.Where(obj => EntityKinds.Find(obj.ClassName, obj.OwnerId is { } owner ? classes.GetValueOrDefault(owner) : null) is not null).Should().BeEmpty();

        // And all of them can be emptied again
        await AssertComesBack(_lcm, project =>
        {
            var filler = new Filler(project.Cache);
            foreach (var id in ids) filler.Clear(project.Cache.ServiceLocator.GetObject(id));
        });
        await AssertSameInBoth(_lcm);
    }

    private static IEnumerable<PropertyInfo> LcmProperties(Type details) => details.GetProperties().Where(p => p.GetCustomAttribute<LcmFieldAttribute>() is not null);

    private static Task<List<LcmDetails>> StoredDetails(Device device) => Query(device, async db =>
    {
        var details = new List<LcmDetails>();
        foreach (var kind in EntityKinds.All)
        {
            foreach (var row in await kind.Load(db, null))
            {
                details.Add(row.Details!);
                details.AddRange(row.Items.Select(item => item.Details!));
            }
        }
        return details;
    });

    private List<ICmObject> AddOneOfEach(LcmProject project, Filler filler)
    {
        var langProject = project.Cache.LangProject;
        var lexDb = langProject.LexDbOA;
        var entry = LexEntry(project, _entryId);
        var sense = LexSense(project, _senseId);
        var other = project.Cache.ServiceLocator.GetInstance<ILexEntryFactory>().Create();
        other.LexemeFormOA = project.Cache.ServiceLocator.GetInstance<IMoStemAllomorphFactory>().Create();
        other.LexemeFormOA.Form.set_String(project.Cache.DefaultVernWs, "party");

        var objects = new List<ICmObject> { entry, sense, sense.ExamplesOS[0], entry.LexemeFormOA };
        Add("CmTranslation", sense.ExamplesOS[0], "Translations");
        Add("MoStemAllomorph", entry, "AlternateForms");
        Add("MoAffixAllomorph", entry, "AlternateForms");
        Add("LexEntryRef", entry, "EntryRefs");
        Add("LexEtymology", entry, "Etymology");
        var pronunciation = Add("LexPronunciation", entry, "Pronunciations");
        Add("CmMedia", pronunciation, "MediaFiles");
        var note = Add("LexExtendedNote", sense, "ExtendedNote");
        var noteExample = Add("LexExampleSentence", note, "Examples");
        Add("CmTranslation", noteExample, "Translations");

        var pictures = Add("CmFolder", langProject, "Pictures");
        var file = (ICmFile)Add("CmFile", pictures, "Files");
        file.InternalPath = Path.Combine("Pictures", "house.jpg");
        ((ICmPicture)Add("CmPicture", sense, "Pictures")).PictureFileRA = file;

        // Of each class that an item of a list can have
        Add("CmPossibility", lexDb.UsageTypesOA, "Possibilities");
        var domain = Add("CmSemanticDomain", langProject.SemanticDomainListOA, "Possibilities");
        Add("CmSemanticDomain", domain, "SubPossibilities");
        Add("CmDomainQ", domain, "Questions");
        Add("CmDomainQ", domain, "Questions");
        Add("CmAnthroItem", langProject.AnthroListOA, "Possibilities");
        Add("CmLocation", langProject.LocationsOA, "Possibilities");
        Add("CmPerson", langProject.PeopleOA, "Possibilities");
        Add("LexEntryType", lexDb.ComplexEntryTypesOA, "Possibilities");
        Add("LexEntryInflType", lexDb.VariantEntryTypesOA, "Possibilities");
        if (lexDb.ReferencesOA is null) Add("CmPossibilityList", lexDb, "References");
        var relationType = Add("LexRefType", lexDb.ReferencesOA!, "Possibilities");
        Add("LexReference", relationType, "Members");
        // FW Lite doesn't allow new ones
        objects.Add(lexDb.MorphTypesOA.PossibilitiesOS[0]);
        var custom = project.Cache.ServiceLocator.GetInstance<ICmPossibilityListFactory>().CreateUnowned("Custom", project.Cache.DefaultAnalWs);
        objects.Add(custom);
        Add("CmCustomItem", custom, "Possibilities");

        var index = Add("ReversalIndex", lexDb, "ReversalIndexes");
        var reversal = Add("ReversalIndexEntry", index, "Entries");
        Add("ReversalIndexEntry", reversal, "Subentries");

        if (langProject.ResearchNotebookOA is null) Add("RnResearchNbk", langProject, "ResearchNotebook");
        var record = Add("RnGenericRec", langProject.ResearchNotebookOA!, "Records");
        Add("RnGenericRec", record, "SubRecords");
        Add("RnGenericRec", langProject.ResearchNotebookOA!, "Records");
        Add("RnRoledPartic", record, "Participants");
        // These aren't entities, but they are in one or one refers to them
        filler.Add("StText", record, "Conclusions");
        filler.Add("StText", domain, "Discussion");
        filler.Add("Reminder", langProject.ResearchNotebookOA!, "Reminders");
        filler.Add("CrossReference", langProject.ResearchNotebookOA!, "CrossReferences");
        filler.Add("LexAppendix", lexDb, "Appendixes");
        var noun = LcmPartOfSpeech(project, _nounId);
        filler.Add("MoStemName", noun, "StemNames");
        filler.Add("MoInflClass", noun, "InflectionClasses");
        filler.Add("MoInflAffixSlot", noun, "AffixSlots");
        filler.Add("PhEnvironment", langProject.PhonologicalDataOA, "Environments");
        _ = project.Cache.ServiceLocator.GetInstance<ITextFactory>().Create();
        return objects;

        ICmObject Add(string className, ICmObject owner, string field)
        {
            var obj = filler.Add(className, owner, field);
            objects.Add(obj);
            return obj;
        }
    }

    private static T New<T, TFactory>(LcmProject project) where T : ICmObject where TFactory : ILcmFactory<T> =>
        project.Cache.ServiceLocator.GetInstance<TFactory>().Create();

    private static ILexEntry AddEntry(LcmProject project, string form)
    {
        var entry = New<ILexEntry, ILexEntryFactory>(project);
        entry.LexemeFormOA = New<IMoStemAllomorph, IMoStemAllomorphFactory>(project);
        entry.LexemeFormOA.Form.set_String(project.Cache.DefaultVernWs, form);
        return entry;
    }

    private async Task<string?> LexemeFormInFwLite() => (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.LexemeForm["en"];

    [Fact]
    public async Task AnotherFormBecomesTheLexemeForm()
    {
        Guid oldId = default, newId = default;
        await AssertComesBack(_lcm, project =>
        {
            var entry = LexEntry(project, _entryId);
            var form = New<IMoStemAllomorph, IMoStemAllomorphFactory>(project);
            entry.AlternateFormsOS.Add(form);
            form.Form.set_String(project.Cache.DefaultVernWs, "home");
            (oldId, newId) = (entry.LexemeFormOA.Guid, form.Guid);
        });
        (await Query(_lcm, db => db.Allomorphs.SingleAsync(form => form.Id == oldId))).Details.Form.Should().BeNull("the entry has it already");

        await AssertComesBack(_lcm, project =>
        {
            var entry = LexEntry(project, _entryId);
            var form = entry.AlternateFormsOS.Single();
            // First, because it would be deleted otherwise
            entry.AlternateFormsOS.Add(entry.LexemeFormOA);
            entry.LexemeFormOA = form;
        });

        (await LexemeFormInFwLite()).Should().Be("home");
        (await Query(_lcm, db => db.Allomorphs.SingleAsync(form => form.Id == oldId))).Details.Form!["en"].Should().Be("house");
        (await Query(_lcm, db => db.Allomorphs.SingleAsync(form => form.Id == newId))).Details.Form.Should().BeNull();

        // FW Lite changes the text of what is the lexeme form now
        await _lcm.InFwLite(async api =>
        {
            var entry = (await api.GetEntry(_entryId))!;
            var changed = entry.Copy();
            changed.LexemeForm["en"] = "residence";
            await api.UpdateEntry(entry, changed);
        });
        await InLcm(_lcm, project =>
        {
            var entry = LexEntry(project, _entryId);
            entry.LexemeFormOA.Guid.Should().Be(newId);
            entry.LexemeFormOA.Form.VernacularDefaultWritingSystem.Text.Should().Be("residence");
            entry.AlternateFormsOS.Single().Form.VernacularDefaultWritingSystem.Text.Should().Be("house");
        });
    }

    [Fact]
    public async Task AnEntryDeletedInFwLiteLeavesItsRelations()
    {
        Guid partyId = default, gardenId = default, pairId = default, setId = default;
        await EditInLcm(_lcm, project =>
        {
            var lexDb = project.Cache.LangProject.LexDbOA;
            var (house, party, garden) = (LexEntry(project, _entryId), AddEntry(project, "party"), AddEntry(project, "garden"));
            (partyId, gardenId) = (party.Guid, garden.Guid);
            if (lexDb.ReferencesOA is null) lexDb.ReferencesOA = New<ICmPossibilityList, ICmPossibilityListFactory>(project);
            pairId = AddRelation(LexRefTypeTags.MappingTypes.kmtEntryPair, house, party);
            setId = AddRelation(LexRefTypeTags.MappingTypes.kmtEntryCollection, house, party, garden);
            var reference = New<ILexEntryRef, ILexEntryRefFactory>(project);
            garden.EntryRefsOS.Add(reference);
            reference.RefType = LexEntryRefTags.krtVariant;
            reference.ComponentLexemesRS.Add(house);

            Guid AddRelation(LexRefTypeTags.MappingTypes mapping, params ILexEntry[] members)
            {
                var type = New<ILexRefType, ILexRefTypeFactory>(project);
                lexDb.ReferencesOA.PossibilitiesOS.Add(type);
                type.MappingType = (int)mapping;
                var relation = New<ILexReference, ILexReferenceFactory>(project);
                type.MembersOC.Add(relation);
                foreach (var member in members) relation.TargetsRS.Add(member);
                return relation.Guid;
            }
        });

        await _lcm.InFwLite(api => api.DeleteEntry(_entryId));

        for (var i = 0; i < 2; i++)
        {
            await InLcm(_lcm, project =>
            {
                var services = project.Cache.ServiceLocator;
                project.ChangesFromOthers.Should().Be(i == 0 ? 1 : 0);
                services.GetInstance<ILexEntryRepository>().TryGetObject(_entryId, out _).Should().BeFalse();
                services.GetInstance<ILexReferenceRepository>().TryGetObject(pairId, out _).Should().BeFalse("a pair needs two");
                services.GetInstance<ILexReferenceRepository>().GetObject(setId).TargetsRS.Select(target => target.Guid).Should().Equal(partyId, gardenId);
                LexEntry(project, gardenId).EntryRefsOS.SelectMany(reference => reference.ComponentLexemesRS).Should().BeEmpty();
            });
        }
        (await Query(_lcm, db => db.Allomorphs.CountAsync(form => form.OwnerId == _entryId))).Should().Be(0);
        (await Query(_lcm, db => db.LexicalRelations.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task AnExampleMovedToANewSenseInFwLiteKeepsWhatOnlyLcmHas()
    {
        Guid exampleId = default;
        await EditInLcm(_lcm, project =>
        {
            var example = LexSense(project, _senseId).ExamplesOS.Single();
            exampleId = example.Guid;
            example.LiftResidue = "rest";
            var translation = project.Cache.ServiceLocator.GetInstance<ICmTranslationFactory>().Create(example, project.Cache.ServiceLocator.GetInstance<ICmPossibilityRepository>().AllInstances().First());
            translation.Status.set_String(project.Cache.DefaultAnalWs, "checked");
            translation.Translation.set_String(project.Cache.DefaultAnalWs, Text(project, "translated"));
        });
        var newSenseId = Guid.NewGuid();
        await _lcm.InFwLite(async api =>
        {
            await api.CreateSense(_entryId, new Sense { Id = newSenseId, Gloss = { { "en", "family" } } });
            await api.MoveExampleSentence(_entryId, newSenseId, exampleId, new BetweenPosition(null, null), MoveKind.Reparent);
        });

        for (var i = 0; i < 2; i++)
        {
            await InLcm(_lcm, project =>
            {
                LexSense(project, _senseId).ExamplesOS.Should().BeEmpty();
                var example = LexSense(project, newSenseId).ExamplesOS.Should().ContainSingle().Subject;
                example.Guid.Should().Be(exampleId);
                example.LiftResidue.Should().Be("rest");
                var translation = example.TranslationsOC.Should().ContainSingle().Subject;
                translation.Status.AnalysisDefaultWritingSystem.Text.Should().Be("checked");
                translation.Translation.AnalysisDefaultWritingSystem.Text.Should().Be("translated");
            });
        }
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task AnExampleCanBeInANoteAndThenInTheSense()
    {
        Guid exampleId = default, noteId = default;
        await AssertComesBack(_lcm, project =>
        {
            var sense = LexSense(project, _senseId);
            var note = New<ILexExtendedNote, ILexExtendedNoteFactory>(project);
            sense.ExtendedNoteOS.Add(note);
            var example = sense.ExamplesOS.Single();
            (exampleId, noteId) = (example.Guid, note.Guid);
            note.ExamplesOS.Add(example);
        });
        (await StoredSense(_lcm, _senseId)).ExampleSentences.Should().BeEmpty();
        (await Query(_lcm, db => db.ExampleSentences.CountAsync())).Should().Be(0);
        (await Query(_lcm, db => db.ExtendedNoteExamples.SingleAsync())).ObjectId.Should().Be(exampleId);

        await AssertComesBack(_lcm, project => LexSense(project, _senseId).ExamplesOS.Add(LexSense(project, _senseId).ExtendedNoteOS.Single().ExamplesOS.Single()));
        (await Query(_lcm, db => db.ExtendedNoteExamples.CountAsync())).Should().Be(0);
        (await Query(_lcm, db => db.ExampleSentences.SingleAsync())).Id.Should().Be(exampleId);
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task AnEntryFromFwLiteGetsADateAndHomographNumbers()
    {
        var newId = Guid.NewGuid();
        await EditInLcm(_lcm, project => LexEntry(project, _entryId).DateModified = new DateTime(2001, 2, 3));
        await _lcm.InFwLite(api => api.CreateEntry(new Entry { Id = newId, LexemeForm = { { "en", "house" } } }));
        await AssertHomographs(1, 2);
        await InLcm(_lcm, project => LexEntry(project, _entryId).DateModified.Year.Should().BeGreaterThan(2001, "it has another homograph number now"));

        // Neither is a homograph any more
        await EditInLcm(_lcm, project => LexEntry(project, newId).DateModified = new DateTime(2001, 2, 3));
        var before = DateTime.Now.AddSeconds(-1);
        await _lcm.InFwLite(async api =>
        {
            var entry = (await api.GetEntry(newId))!;
            var changed = entry.Copy();
            changed.LexemeForm["en"] = "home";
            await api.UpdateEntry(entry, changed);
        });
        await AssertHomographs(0, 0);
        await InLcm(_lcm, project => LexEntry(project, newId).DateModified.Should().BeAfter(before));

        async Task AssertHomographs(params int[] numbers)
        {
            for (var i = 0; i < 2; i++)
            {
                await InLcm(_lcm, project =>
                {
                    if (i == 1) project.ChangesFromOthers.Should().Be(0);
                    new[] { LexEntry(project, _entryId), LexEntry(project, newId) }.Select(entry => entry.HomographNumber).Should().Equal(numbers);
                });
            }
            await AssertSameInBoth(_lcm);
        }
    }

    [Fact]
    public async Task ImportingIsNotAChangeToAnEntry()
    {
        DateTime modified = default;
        await InLcm(_lcm, project => modified = LexEntry(project, _entryId).DateModified);
        var second = NewDevice("second");
        await second.SyncWith(_lcm);
        // The order they arrive in isn't the order they were made in
        await Query(second, db => db.Database.ExecuteSqlRawAsync(
            """UPDATE "Commits" SET rowid = -rowid; UPDATE "Commits" SET rowid = rowid + (SELECT 1 - MIN(rowid) FROM "Commits")"""));
        await InLcm(second, project => LexEntry(project, _entryId).DateModified.Should().Be(modified));
    }

    [Fact]
    public async Task FwLiteAndLcmChangeTheSameList()
    {
        var (domainId, publicationId) = (Guid.NewGuid(), Guid.NewGuid());
        await EditInLcm(_lcm, project =>
        {
            var domain = project.Cache.ServiceLocator.GetInstance<ICmSemanticDomainFactory>().Create(domainId, project.Cache.LangProject.SemanticDomainListOA);
            domain.Name.set_String(project.Cache.DefaultAnalWs, "Building");
            domain.Abbreviation.set_String(project.Cache.DefaultAnalWs, "99");
            var question = New<ICmDomainQ, ICmDomainQFactory>(project);
            domain.QuestionsOS.Add(question);
            question.Question.set_String(project.Cache.DefaultAnalWs, "What do people live in?");
            var publication = project.Cache.ServiceLocator.GetInstance<ICmPossibilityFactory>().Create(publicationId, project.Cache.LangProject.LexDbOA.PublicationTypesOA);
            publication.Name.set_String(project.Cache.DefaultAnalWs, "School dictionary");
            LexEntry(project, _entryId).DoNotPublishInRC.Add(publication);
        });
        var item = await Query(_lcm, db => db.ListItems.SingleAsync(item => item.ObjectId == domainId));
        item.Details.Name.Should().BeNull("FW Lite's semantic domain has it");
        item.Details.Questions.Should().ContainSingle();

        await _lcm.InFwLite(async api =>
        {
            var domain = (await api.GetSemanticDomain(domainId))!;
            var changed = domain.Copy();
            changed.Name["en"] = "House";
            await api.UpdateSemanticDomain(domain, changed);
            await api.DeletePublication(publicationId);
        });

        for (var i = 0; i < 2; i++)
        {
            await InLcm(_lcm, project =>
            {
                var domain = project.Cache.ServiceLocator.GetInstance<ICmSemanticDomainRepository>().GetObject(domainId);
                domain.Name.AnalysisDefaultWritingSystem.Text.Should().Be("House");
                domain.QuestionsOS.Should().ContainSingle().Which.Question.AnalysisDefaultWritingSystem.Text.Should().Be("What do people live in?");
                project.Cache.ServiceLocator.GetInstance<ICmPossibilityRepository>().TryGetObject(publicationId, out _).Should().BeFalse();
                LexEntry(project, _entryId).DoNotPublishInRC.Should().BeEmpty();
            });
        }
        (await Query(_lcm, db => db.ListItems.CountAsync(item => item.ObjectId == publicationId))).Should().Be(0);
    }

    [Fact]
    public async Task TwoPeopleChangingDifferentPartsOfAnEntryKeepBoth()
    {
        Guid etymologyId = default;
        await EditInLcm(_lcm, project =>
        {
            var etymology = New<ILexEtymology, ILexEtymologyFactory>(project);
            LexEntry(project, _entryId).EtymologyOS.Add(etymology);
            etymologyId = etymology.Guid;
            etymology.Gloss.set_String(project.Cache.DefaultAnalWs, "shelter");
        });
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await EditInLcm(_lcm, project =>
        {
            var entry = LexEntry(project, _entryId);
            entry.EtymologyOS.Single().Comment.set_String(project.Cache.DefaultAnalWs, "from the first");
            entry.SummaryDefinition.set_String(project.Cache.DefaultAnalWs, "from the first");
            entry.PronunciationsOS.Add(New<ILexPronunciation, ILexPronunciationFactory>(project));
        });
        await EditInLcm(second, project =>
        {
            var entry = LexEntry(project, _entryId);
            entry.EtymologyOS.Single().Bibliography.set_String(project.Cache.DefaultAnalWs, "from the second");
            entry.Restrictions.set_String(project.Cache.DefaultAnalWs, "from the second");
            entry.PronunciationsOS.Add(New<ILexPronunciation, ILexPronunciationFactory>(project));
        });
        await Settle(_lcm, second);

        await InLcm(second, project =>
        {
            var entry = LexEntry(project, _entryId);
            var etymology = entry.EtymologyOS.Should().ContainSingle().Subject;
            etymology.Guid.Should().Be(etymologyId);
            etymology.Gloss.AnalysisDefaultWritingSystem.Text.Should().Be("shelter");
            etymology.Comment.AnalysisDefaultWritingSystem.Text.Should().Be("from the first");
            etymology.Bibliography.AnalysisDefaultWritingSystem.Text.Should().Be("from the second");
            entry.SummaryDefinition.AnalysisDefaultWritingSystem.Text.Should().Be("from the first");
            entry.Restrictions.AnalysisDefaultWritingSystem.Text.Should().Be("from the second");
            entry.PronunciationsOS.Should().HaveCount(2);
        });
    }

    [Fact]
    public async Task OfTwoLexemeFormsOneIsLeft()
    {
        var second = NewDevice("second");
        await second.SyncWith(_lcm);
        await EditInLcm(_lcm, project => ReplaceForm(project, "home"));
        await EditInLcm(second, project => ReplaceForm(project, "residence"));

        await Settle(_lcm, second);

        var form = (await LexemeFormInFwLite())!;
        form.Should().BeOneOf("home", "residence");
        await InLcm(_lcm, project => LexEntry(project, _entryId).LexemeFormOA.Form.VernacularDefaultWritingSystem.Text.Should().Be(form));

        void ReplaceForm(LcmProject project, string text)
        {
            var entry = LexEntry(project, _entryId);
            entry.LexemeFormOA = New<IMoStemAllomorph, IMoStemAllomorphFactory>(project);
            entry.LexemeFormOA.Form.set_String(project.Cache.DefaultVernWs, text);
        }
    }

    /// <summary>Fills the fields of any object with something, by what the LCM model says of them.</summary>
    private sealed class Filler(LcmCache cache)
    {
        private readonly IFwMetaDataCacheManaged _metadata = cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>();
        private readonly ISilDataAccessManaged _data = cache.ServiceLocator.GetInstance<ISilDataAccessManaged>();

        public ICmObject Add(string className, ICmObject owner, string fieldName)
        {
            var field = _metadata.GetFieldId2(owner.ClassID, fieldName, true);
            var place = (CellarPropertyType)_metadata.GetFieldType(field) switch
            {
                CellarPropertyType.OwningAtomic => -2,
                CellarPropertyType.OwningCollection => -1,
                _ => _data.get_VecSize(owner.Hvo, field),
            };
            return cache.ServiceLocator.GetObject(_data.MakeNewObject(_metadata.GetClassId(className), owner.Hvo, field, place));
        }

        public void Fill(ICmObject obj)
        {
            // The type of an entry reference can't change any more when it has components
            foreach (var (field, name, type) in Fields(obj).OrderBy(f => f.Type != CellarPropertyType.Integer))
            {
                switch (type)
                {
                    case CellarPropertyType.String: _data.SetString(obj.Hvo, field, Text(name, cache.DefaultAnalWs)); break;
                    case CellarPropertyType.Unicode:
                        // Not a text, but the id of a writing system
                        var text = name == "WritingSystem" ? "en" : $"{name} of {obj.ClassName}";
                        if (name != "InternalPath") _data.SetUnicode(obj.Hvo, field, text, text.Length);
                        break;
                    case CellarPropertyType.MultiString or CellarPropertyType.MultiUnicode:
                        _data.SetMultiStringAlt(obj.Hvo, field, cache.DefaultAnalWs, Text(name, cache.DefaultAnalWs));
                        break;
                    case CellarPropertyType.Integer: _data.SetInt(obj.Hvo, field, name switch { "ItemClsid" => CmCustomItemTags.kClassId, "WsSelector" => -3, "HomographNumber" => 0, _ => 1 }); break;
                    case CellarPropertyType.Boolean: _data.SetBoolean(obj.Hvo, field, true); break;
                    case CellarPropertyType.Time: _data.SetDateTime(obj.Hvo, field, new DateTime(2001, 2, 3, 4, 5, 6, 789)); break;
                    case CellarPropertyType.GenDate: _data.SetGenDate(obj.Hvo, field, new GenDate(GenDate.PrecisionType.Before, 0, 0, 1900, true)); break;
                    case CellarPropertyType.Guid: _data.SetGuid(obj.Hvo, field, Guid.NewGuid()); break;
                    case CellarPropertyType.OwningAtomic when _metadata.GetDstClsId(field) == FsFeatStrucTags.kClassId:
                        if (_data.get_ObjectProp(obj.Hvo, field) == 0) Add("FsClosedValue", Add("FsFeatStruc", obj, name), "FeatureSpecs");
                        break;
                    // It already has the one it needs
                    case CellarPropertyType.ReferenceAtomic when _data.get_ObjectProp(obj.Hvo, field) != 0: break;
                    case CellarPropertyType.ReferenceAtomic: _data.SetObjProp(obj.Hvo, field, Targets(obj, field, name).First()); break;
                    case CellarPropertyType.ReferenceCollection or CellarPropertyType.ReferenceSequence:
                        // From the end, so the order isn't the same as that of the objects
                        var targets = Targets(obj, field, name).Take(2).Reverse().ToArray();
                        if (_data.get_VecSize(obj.Hvo, field) == 0) _data.Replace(obj.Hvo, field, 0, 0, targets, targets.Length);
                        break;
                }
            }
        }

        public void Clear(ICmObject obj)
        {
            foreach (var (field, name, type) in Fields(obj).OrderBy(f => f.Type == CellarPropertyType.Integer))
            {
                switch (type)
                {
                    case CellarPropertyType.String: _data.SetString(obj.Hvo, field, null); break;
                    case CellarPropertyType.Unicode when name is not ("InternalPath" or "WritingSystem"): _data.SetUnicode(obj.Hvo, field, "", 0); break;
                    // Without these, FW Lite has nothing to show
                    case CellarPropertyType.MultiString or CellarPropertyType.MultiUnicode when name is not ("Form" or "Name" or "Abbreviation"):
                        _data.SetMultiStringAlt(obj.Hvo, field, cache.DefaultAnalWs, null);
                        break;
                    case CellarPropertyType.Integer when name != "HomographNumber": _data.SetInt(obj.Hvo, field, 0); break;
                    case CellarPropertyType.Boolean: _data.SetBoolean(obj.Hvo, field, false); break;
                    case CellarPropertyType.GenDate: _data.SetGenDate(obj.Hvo, field, new GenDate()); break;
                    case CellarPropertyType.OwningAtomic when _metadata.GetDstClsId(field) == FsFeatStrucTags.kClassId: _data.SetObjProp(obj.Hvo, field, 0); break;
                    // These two would change or delete other objects
                    case CellarPropertyType.ReferenceAtomic when name is not ("MorphType" or "MorphoSyntaxAnalysis" or "PictureFile" or "Type"):
                        _data.SetObjProp(obj.Hvo, field, 0);
                        break;
                    case CellarPropertyType.ReferenceCollection or CellarPropertyType.ReferenceSequence when obj is not ILexReference:
                        _data.Replace(obj.Hvo, field, 0, _data.get_VecSize(obj.Hvo, field), [], 0);
                        break;
                }
            }
        }

        private IEnumerable<(int Field, string Name, CellarPropertyType Type)> Fields(ICmObject obj) =>
            _metadata.GetFields(obj.ClassID, true, (int)CellarPropertyTypeFilter.All).Where(field => field >= 200 && !_metadata.get_IsVirtual(field))
                .Select(field => (field, _metadata.GetFieldName(field), (CellarPropertyType)_metadata.GetFieldType(field)));

        private ITsString Text(string name, int ws) => TsStringUtils.MakeString($"{name} 'text' & <more>", ws);

        private IEnumerable<int> Targets(ICmObject obj, int field, string name)
        {
            var wanted = _metadata.GetDstClsId(field);
            // Where the model only says that it can be any object
            string? className = name switch
            {
                "ComponentLexemes" or "PrimaryLexemes" or "ShowComplexFormsIn" or "MainEntriesOrSenses" or "Targets" => "LexEntry",
                _ => null,
            };
            // Null when it isn't an item of a list, or liblcm doesn't say which one
            var list = obj.ReferenceTargetOwner(field) as ICmPossibilityList;
            if (list is { PossibilitiesOS.Count: 0 }) Add(_metadata.GetClassName(list.ItemClsid is 0 ? CmPossibilityTags.kClassId : list.ItemClsid), list, "Possibilities");
            var owners = new HashSet<ICmObject>();
            for (var owner = obj; owner is not null; owner = owner.Owner) owners.Add(owner);
            var targets = cache.ServiceLocator.GetInstance<ICmObjectRepository>().AllInstances(className is null ? wanted : _metadata.GetClassId(className))
                .Where(target => !owners.Contains(target) && (list is null || target is not ICmPossibility item || item.OwningList == list)).OrderBy(target => target.Guid).Select(target => target.Hvo).ToList();
            targets.Should().NotBeEmpty($"{name} of {obj.ClassName} needs something to refer to");
            return targets;
        }
    }
}
