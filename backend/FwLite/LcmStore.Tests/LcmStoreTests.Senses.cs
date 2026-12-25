using FwLiteProjectSync;
using LcmCrdt;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

/// <summary>Senses and their grammatical info, which are kept in FW Lite's own entities. See <see cref="EntityStore"/>.</summary>
public sealed partial class LcmStoreTests
{
    private readonly Guid _verbId = Guid.NewGuid();

    private Task CreateVerb() => _lcm.InFwLite(api => api.CreatePartOfSpeech(new PartOfSpeech { Id = _verbId, Name = { { "en", "Verb" } } }));

    private static async Task EditInLcm(Device device, Action<LcmProject> edit)
    {
        await using var project = await device.OpenWithLcm();
        Change(project, _ => edit(project));
        project.Save();
    }

    private static async Task InLcm(Device device, Action<LcmProject> check)
    {
        await using var project = await device.OpenWithLcm();
        check(project);
    }

    /// <summary>Everything liblcm has is the same after it's saved and opened again.</summary>
    private static async Task AssertComesBack(Device device, Action<LcmProject> edit)
    {
        string expected;
        await using (var project = await device.OpenWithLcm())
        {
            Change(project, _ => edit(project));
            project.Save();
            expected = device.Export(project.Cache, "saved");
        }
        await using var opened = await device.OpenWithLcm();
        opened.ChangesFromOthers.Should().Be(0);
        FwDataDiff.Compare(expected, device.Export(opened.Cache, "opened"), opened.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>()).Should().BeEmpty();
    }

    private static Task<T> Query<T>(Device device, Func<LcmCrdtDbContext, Task<T>> query) => device.WithScope(async services =>
    {
        await using var db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
        return await query(db);
    });

    private static Task<Sense> StoredSense(Device device, Guid id) => Query(device, db => db.Senses.SingleAsync(sense => sense.Id == id));

    private static ILexSense AddSense(LcmProject project, ILexEntry entry, string gloss, IMoMorphSynAnalysis? msa = null)
    {
        var sense = project.Cache.ServiceLocator.GetInstance<ILexSenseFactory>().Create();
        entry.SensesOS.Add(sense);
        sense.Gloss.set_String(project.Cache.DefaultAnalWs, gloss);
        if (msa is not null) sense.MorphoSyntaxAnalysisRA = msa;
        return sense;
    }

    private static IPartOfSpeech LcmPartOfSpeech(LcmProject project, Guid id) => project.Cache.ServiceLocator.GetInstance<IPartOfSpeechRepository>().GetObject(id);

    private static Guid? PartOfSpeechOf(LcmProject project, Guid senseId) => ((IMoStemMsa?)LexSense(project, senseId).MorphoSyntaxAnalysisRA)?.PartOfSpeechRA?.Guid;

    /// <summary>Opens the project on both devices until neither has anything new for the other.</summary>
    private static async Task Settle(Device one, Device two)
    {
        for (var i = 0; i < 2; i++)
        {
            await two.SyncWith(one);
            await InLcm(one, _ => { });
            await InLcm(two, _ => { });
        }
        await two.SyncWith(one);
        var commits = await CountCommits(one);
        await InLcm(one, _ => { });
        await InLcm(two, _ => { });
        (await CountCommits(one)).Should().Be(commits, "opening it once more must not lead to new changes for ever");
        (await CountCommits(two)).Should().Be(commits);

        await using var first = await one.OpenWithLcm();
        await using var second = await two.OpenWithLcm();
        FwDataDiff.Compare(one.Export(first.Cache, "one"), two.Export(second.Cache, "two"), first.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>()).Should().BeEmpty();
    }

    [Fact]
    public async Task SensesAreOnlyStoredAsSenses()
    {
        (await Query(_lcm, db => db.LcmObjects.CountAsync(obj => obj.ClassName == "LexSense" || obj.ClassName == "MoStemMsa"))).Should().Be(0);
        var info = await Query(_lcm, db => db.GrammaticalInfo.SingleAsync());
        info.OwnerId.Should().Be(_entryId);
        info.Details.PartOfSpeechId.Should().Be(_nounId);
        (await StoredSense(_lcm, _senseId)).Details.Should().Be(new SenseDetails { GrammaticalInfoId = info.Id });
    }

    [Fact]
    public async Task EveryFieldOfASenseComesBack()
    {
        var fields = new Dictionary<string, int>();
        await AssertComesBack(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var metadata = services.GetInstance<IFwMetaDataCacheManaged>();
            var data = services.GetInstance<ISilDataAccessManaged>();
            var sense = LexSense(project, _senseId);
            foreach (var (type, name) in new[]
            {
                (CellarPropertyType.String, "Line"), (CellarPropertyType.MultiUnicode, "Lines"), (CellarPropertyType.MultiString, "Rich lines"),
                (CellarPropertyType.Integer, "Number"), (CellarPropertyType.GenDate, "Date"),
            }) fields[name] = metadata.AddCustomField("LexSense", name, type, 0, "", WritingSystemServices.kwsAnal, Guid.Empty);
            foreach (var (type, name) in new[]
            {
                (CellarPropertyType.ReferenceAtomic, "One item"), (CellarPropertyType.ReferenceCollection, "Items"),
            }) fields[name] = metadata.AddCustomField("LexSense", name, type, CmPossibilityTags.kClassId, "", 0, project.Cache.LangProject.LexDbOA.UsageTypesOA.Guid);

            var bold = Text(project, "some bold text").GetBldr();
            bold.SetIntPropValues(5, 9, (int)FwTextPropType.ktptBold, (int)FwTextPropVar.ktpvEnum, (int)FwTextToggleVal.kttvForceOn);
            // An e with an accent as two characters, which is how liblcm has it in memory
            var accent = Text(project, "café & <tag>  with  spaces ");
            foreach (var text in new[] { sense.AnthroNote, sense.Bibliography, sense.DiscourseNote, sense.EncyclopedicInfo, sense.Exemplar, sense.GeneralNote, sense.GrammarNote,
                sense.PhonologyNote, sense.Restrictions, sense.SemanticsNote, sense.SocioLinguisticsNote, sense.UsageNote })
            {
                text.set_String(project.Cache.DefaultAnalWs, bold.GetString());
            }
            sense.Gloss.set_String(project.Cache.DefaultAnalWs, accent);
            sense.Definition.set_String(project.Cache.DefaultAnalWs, accent);
            sense.ScientificName = accent;
            sense.Source = bold.GetString();
            sense.ImportResidue = accent;

            var lexDb = project.Cache.LangProject.LexDbOA;
            var types = AddItems(project, lexDb.UsageTypesOA, 2);
            foreach (var type in types) sense.UsageTypesRC.Add(type);
            foreach (var item in AddItems(project, lexDb.DomainTypesOA, 2)) sense.DomainTypesRC.Add(item);
            sense.SenseTypeRA = AddItems(project, lexDb.SenseTypesOA, 1)[0];
            sense.StatusRA = AddItems(project, project.Cache.LangProject.StatusOA, 1)[0];
            foreach (var item in AddItems(project, lexDb.PublicationTypesOA, 1)) sense.DoNotPublishInRC.Add(item);
            if (lexDb.DialectLabelsOA is null) lexDb.DialectLabelsOA = services.GetInstance<ICmPossibilityListFactory>().Create();
            var dialects = AddItems(project, lexDb.DialectLabelsOA, 3);
            foreach (var item in dialects.AsEnumerable().Reverse()) sense.DialectLabelsRS.Add(item);

            data.SetString(sense.Hvo, fields["Line"], bold.GetString());
            data.SetMultiStringAlt(sense.Hvo, fields["Lines"], project.Cache.DefaultAnalWs, accent);
            data.SetMultiStringAlt(sense.Hvo, fields["Rich lines"], project.Cache.DefaultAnalWs, bold.GetString());
            data.SetInt(sense.Hvo, fields["Number"], -42);
            data.SetGenDate(sense.Hvo, fields["Date"], new GenDate(GenDate.PrecisionType.Approximate, 0, 0, 1800, false));
            data.SetObjProp(sense.Hvo, fields["One item"], types[0].Hvo);
            data.Replace(sense.Hvo, fields["Items"], 0, 0, [.. types.Select(type => type.Hvo)], types.Count);
        });

        var details = (await StoredSense(_lcm, _senseId)).Details!;
        details.CustomFields.Should().HaveCount(7);
        details.DialectLabels.Should().HaveCount(3);
        details.UsageNote!["en"].Spans.Should().HaveCount(3);

        // And all of them can be emptied again
        await AssertComesBack(_lcm, project =>
        {
            var sense = LexSense(project, _senseId);
            sense.UsageNote.set_String(project.Cache.DefaultAnalWs, (ITsString?)null);
            sense.Source = null;
            sense.DialectLabelsRS.RemoveAt(1);
            sense.UsageTypesRC.Clear();
            sense.StatusRA = null;
            project.Cache.DomainDataByFlid.SetInt(sense.Hvo, fields["Number"], 0);
            project.Cache.DomainDataByFlid.SetObjProp(sense.Hvo, fields["One item"], 0);
        });
        details = (await StoredSense(_lcm, _senseId)).Details!;
        details.UsageNote.Should().BeNull();
        details.UsageTypeIds.Should().BeNull();
        details.DialectLabels.Should().HaveCount(2);
        details.CustomFields.Should().HaveCount(5);

        // liblcm writes such a date in another way when it comes from the store, which must not look like a loss
        await EditInLcm(_lcm, project => project.Cache.ServiceLocator.GetInstance<ISilDataAccessManaged>()
            .SetGenDate(LexSense(project, _senseId).Hvo, fields["Date"], new GenDate(GenDate.PrecisionType.Exact, 0, 0, 80, true)));
        await EditInLcm(_lcm, project => LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "old"));
        (await StoredSense(_lcm, _senseId)).Details!.CustomFields!.Values.Select(value => value.Value).OfType<CustomFieldDate>()
            .Should().Equal(new CustomFieldDate(80));
    }

    private static List<ICmPossibility> AddItems(LcmProject project, ICmPossibilityList list, int count)
    {
        var items = new List<ICmPossibility>();
        for (var i = 0; i < count; i++)
        {
            var item = project.Cache.ServiceLocator.GetInstance<ICmPossibilityFactory>().Create();
            list.PossibilitiesOS.Add(item);
            item.Name.set_String(project.Cache.DefaultAnalWs, $"item {i}");
            items.Add(item);
        }
        return items;
    }

    [Fact]
    public async Task EveryKindOfGrammaticalInfoComesBack()
    {
        await CreateVerb();
        await AssertComesBack(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var (noun, verb) = (LcmPartOfSpeech(project, _nounId), LcmPartOfSpeech(project, _verbId));
            var inflectionClass = services.GetInstance<IMoInflClassFactory>().Create();
            noun.InflectionClassesOC.Add(inflectionClass);
            var slot = services.GetInstance<IMoInflAffixSlotFactory>().Create();
            noun.AffixSlotsOC.Add(slot);
            var feature = services.GetInstance<IFsClosedFeatureFactory>().Create();
            project.Cache.LangProject.MsFeatureSystemOA.FeaturesOC.Add(feature);
            var symbol = services.GetInstance<IFsSymFeatValFactory>().Create();
            feature.ValuesOC.Add(symbol);

            var entry = LexEntry(project, _entryId);
            var stem = (IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA;
            stem.InflectionClassRA = inflectionClass;
            stem.FromPartsOfSpeechRC.Add(verb);
            stem.MsFeaturesOA = services.GetInstance<IFsFeatStrucFactory>().Create();
            FillFeatures(stem.MsFeaturesOA);

            var inflectional = services.GetInstance<IMoInflAffMsaFactory>().Create();
            entry.MorphoSyntaxAnalysesOC.Add(inflectional);
            inflectional.PartOfSpeechRA = noun;
            inflectional.SlotsRC.Add(slot);
            inflectional.InflFeatsOA = services.GetInstance<IFsFeatStrucFactory>().Create();
            FillFeatures(inflectional.InflFeatsOA);
            AddSense(project, entry, "inflectional", inflectional);

            var derivational = services.GetInstance<IMoDerivAffMsaFactory>().Create();
            entry.MorphoSyntaxAnalysesOC.Add(derivational);
            derivational.FromPartOfSpeechRA = noun;
            derivational.ToPartOfSpeechRA = verb;
            derivational.FromInflectionClassRA = inflectionClass;
            derivational.ToMsFeaturesOA = services.GetInstance<IFsFeatStrucFactory>().Create();
            FillFeatures(derivational.ToMsFeaturesOA);
            AddSense(project, entry, "derivational", derivational);

            var unclassified = services.GetInstance<IMoUnclassifiedAffixMsaFactory>().Create();
            entry.MorphoSyntaxAnalysesOC.Add(unclassified);
            unclassified.PartOfSpeechRA = noun;
            AddSense(project, entry, "unclassified", unclassified);

            // This has grammatical info without an entry
            var rule = services.GetInstance<IMoExoCompoundFactory>().Create();
            project.Cache.LangProject.MorphologicalDataOA.CompoundRulesOS.Add(rule);
            rule.LeftMsaOA = services.GetInstance<IMoStemMsaFactory>().Create();
            rule.LeftMsaOA.PartOfSpeechRA = noun;
            rule.LeftMsaOA.MsFeaturesOA = services.GetInstance<IFsFeatStrucFactory>().Create();
            FillFeatures(rule.LeftMsaOA.MsFeaturesOA);

            void FillFeatures(IFsFeatStruc features)
            {
                var value = services.GetInstance<IFsClosedValueFactory>().Create();
                features.FeatureSpecsOC.Add(value);
                value.FeatureRA = feature;
                value.ValueRA = symbol;
                var complex = services.GetInstance<IFsComplexValueFactory>().Create();
                features.FeatureSpecsOC.Add(complex);
                var inner = services.GetInstance<IFsFeatStrucFactory>().Create();
                complex.ValueOA = inner;
                var innerValue = services.GetInstance<IFsClosedValueFactory>().Create();
                inner.FeatureSpecsOC.Add(innerValue);
                innerValue.FeatureRA = feature;
            }
        });
        (await Query(_lcm, db => db.GrammaticalInfo.CountAsync())).Should().Be(4);
        await AssertSameInBoth(_lcm);

        // Only a value deep inside of it changes, so that is all liblcm saves
        await AssertComesBack(_lcm, project =>
        {
            var stem = (IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA;
            var complex = stem.MsFeaturesOA.FeatureSpecsOC.OfType<IFsComplexValue>().Single();
            var value = (IFsClosedValue)((IFsFeatStruc)complex.ValueOA).FeatureSpecsOC.Single();
            value.ValueRA = ((IFsClosedFeature)value.FeatureRA).ValuesOC.Single();
        });
    }

    [Fact]
    public async Task ANewPartOfSpeechFromFwLiteIsOnlyForThatSense()
    {
        await CreateVerb();
        Guid otherId = default, bundleId = default;
        await EditInLcm(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var shared = (IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA;
            shared.FromPartsOfSpeechRC.Add(LcmPartOfSpeech(project, _verbId));
            otherId = AddSense(project, LexEntry(project, _entryId), "family", shared).Guid;

            var wordform = services.GetInstance<IWfiWordformFactory>().Create(TsStringUtils.MakeString("house", project.Cache.DefaultVernWs));
            var analysis = services.GetInstance<IWfiAnalysisFactory>().Create();
            wordform.AnalysesOC.Add(analysis);
            var bundle = services.GetInstance<IWfiMorphBundleFactory>().Create();
            analysis.MorphBundlesOS.Add(bundle);
            bundle.SenseRA = LexSense(project, _senseId);
            bundle.MsaRA = shared;
            bundleId = bundle.Guid;
        });

        await _lcm.InFwLite(api => api.SetSensePartOfSpeech(_senseId, _verbId));

        await InLcm(_lcm, project =>
        {
            PartOfSpeechOf(project, _senseId).Should().Be(_verbId);
            PartOfSpeechOf(project, otherId).Should().Be(_nounId);
            var msa = (IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA;
            msa.FromPartsOfSpeechRC.Should().ContainSingle("the rest of the grammatical info is copied");
            project.Cache.ServiceLocator.GetInstance<IWfiMorphBundleRepository>().GetObject(bundleId).MsaRA.Should().Be(msa);
        });
        var infoId = (await StoredSense(_lcm, _senseId)).Details!.GrammaticalInfoId;
        (await Query(_lcm, db => db.GrammaticalInfo.SingleAsync(info => info.Id == infoId))).Details.PartOfSpeechId.Should().Be(_verbId);
        await AssertSameInBoth(_lcm);

        // The other one gets the same, so they share it again
        await _lcm.InFwLite(api => api.SetSensePartOfSpeech(otherId, _verbId));
        await InLcm(_lcm, project => PartOfSpeechOf(project, otherId).Should().Be(_verbId));
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ANewPartOfSpeechFromLcmIsForAllItsSenses()
    {
        await CreateVerb();
        Guid otherId = default;
        await EditInLcm(_lcm, project => otherId = AddSense(project, LexEntry(project, _entryId), "family", LexSense(project, _senseId).MorphoSyntaxAnalysisRA).Guid);
        await EditInLcm(_lcm, project => ((IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA).PartOfSpeechRA = LcmPartOfSpeech(project, _verbId));

        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Select(sense => sense.PartOfSpeechId).Should().Equal(_verbId, _verbId);
        await InLcm(_lcm, project => project.ChangesFromOthers.Should().Be(0));
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ASenseGivenOtherGrammaticalInfoDoesNotGetAChangeToTheOldOne()
    {
        await CreateVerb();
        Guid otherId = default, newInfoId = default;
        await EditInLcm(_lcm, project => otherId = AddSense(project, LexEntry(project, _entryId), "family", LexSense(project, _senseId).MorphoSyntaxAnalysisRA).Guid);
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await EditInLcm(_lcm, project => ((IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA).PartOfSpeechRA = LcmPartOfSpeech(project, _verbId));
        await EditInLcm(second, project =>
        {
            var msa = project.Cache.ServiceLocator.GetInstance<IMoStemMsaFactory>().Create();
            LexEntry(project, _entryId).MorphoSyntaxAnalysesOC.Add(msa);
            msa.PartOfSpeechRA = LcmPartOfSpeech(project, _nounId);
            LexSense(project, _senseId).MorphoSyntaxAnalysisRA = msa;
            newInfoId = msa.Guid;
        });
        await Settle(_lcm, second);

        await InLcm(_lcm, project =>
        {
            LexSense(project, _senseId).MorphoSyntaxAnalysisRA.Guid.Should().Be(newInfoId);
            PartOfSpeechOf(project, _senseId).Should().Be(_nounId);
            PartOfSpeechOf(project, otherId).Should().Be(_verbId);
        });
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ANewSenseWithANewPartOfSpeechIsOneSave()
    {
        Guid senseId = default, partOfSpeechId = default;
        await EditInLcm(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var partOfSpeech = services.GetInstance<IPartOfSpeechFactory>().Create();
            project.Cache.LangProject.PartsOfSpeechOA.PossibilitiesOS.Add(partOfSpeech);
            partOfSpeech.Name.set_String(project.Cache.DefaultAnalWs, "Adjective");
            var msa = services.GetInstance<IMoStemMsaFactory>().Create();
            LexEntry(project, _entryId).MorphoSyntaxAnalysesOC.Add(msa);
            msa.PartOfSpeechRA = partOfSpeech;
            var sense = AddSense(project, LexEntry(project, _entryId), "homely", msa);
            sense.Source = Text(project, "a book");
            (senseId, partOfSpeechId) = (sense.Guid, partOfSpeech.Guid);
        });
        (await _lcm.FromFwLite(api => api.GetSense(_entryId, senseId)))!.PartOfSpeechId.Should().Be(partOfSpeechId);
        await InLcm(_lcm, project =>
        {
            project.ChangesFromOthers.Should().Be(0);
            LexSense(project, senseId).Source.Text.Should().Be("a book");
            PartOfSpeechOf(project, senseId).Should().Be(partOfSpeechId);
        });
    }

    [Fact]
    public async Task DeletedGrammaticalInfoStaysDeletedWhenSomeoneElseEditsIt()
    {
        await CreateVerb();
        var second = NewDevice("second");
        await second.SyncWith(_lcm);
        var infoId = (await StoredSense(_lcm, _senseId)).Details!.GrammaticalInfoId;

        await EditInLcm(_lcm, project => LexSense(project, _senseId).Delete());
        await EditInLcm(second, project => ((IMoStemMsa)LexSense(project, _senseId).MorphoSyntaxAnalysisRA).FromPartsOfSpeechRC.Add(LcmPartOfSpeech(project, _verbId)));
        await Settle(_lcm, second);

        (await Query(_lcm, db => db.GrammaticalInfo.CountAsync(info => info.Id == infoId))).Should().Be(0);
        (await Query(_lcm, db => db.Senses.CountAsync())).Should().Be(0);
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task MergingEntriesInLcmKeepsTheSenses()
    {
        Guid otherEntryId = default, otherSenseId = default;
        await EditInLcm(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var entry = services.GetInstance<ILexEntryFactory>().Create();
            entry.LexemeFormOA = services.GetInstance<IMoStemAllomorphFactory>().Create();
            entry.LexemeFormOA.Form.set_String(project.Cache.DefaultVernWs, "home");
            var msa = services.GetInstance<IMoStemMsaFactory>().Create();
            entry.MorphoSyntaxAnalysesOC.Add(msa);
            var sense = AddSense(project, entry, "where the heart is", msa);
            sense.Source = Text(project, "a song");
            (otherEntryId, otherSenseId) = (entry.Guid, sense.Guid);
        });

        await AssertComesBack(_lcm, project => LexEntry(project, _entryId).MergeObject(LexEntry(project, otherEntryId), true));

        (await _lcm.FromFwLite(api => api.GetEntry(otherEntryId))).Should().BeNull();
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Select(sense => sense.Id).Should().Equal(_senseId, otherSenseId);
        await InLcm(_lcm, project =>
        {
            LexSense(project, otherSenseId).Source.Text.Should().Be("a song");
            LexSense(project, otherSenseId).MorphoSyntaxAnalysisRA.Owner.Guid.Should().Be(_entryId);
        });
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task TheRestOfADerivationStaysWhenFwLiteChangesWhereItAttaches()
    {
        await CreateVerb();
        Guid senseId = default, infoId = default;
        await EditInLcm(_lcm, project =>
        {
            var msa = project.Cache.ServiceLocator.GetInstance<IMoDerivAffMsaFactory>().Create();
            LexEntry(project, _entryId).MorphoSyntaxAnalysesOC.Add(msa);
            msa.FromPartOfSpeechRA = LcmPartOfSpeech(project, _nounId);
            msa.ToPartOfSpeechRA = LcmPartOfSpeech(project, _nounId);
            senseId = AddSense(project, LexEntry(project, _entryId), "like a ...", msa).Guid;
            infoId = msa.Guid;
        });

        await _lcm.InFwLite(api => api.SetSensePartOfSpeech(senseId, _verbId));

        await InLcm(_lcm, project =>
        {
            var msa = (IMoDerivAffMsa)LexSense(project, senseId).MorphoSyntaxAnalysisRA;
            msa.Guid.Should().Be(infoId, "no other sense has it");
            msa.FromPartOfSpeechRA.Guid.Should().Be(_verbId);
            msa.ToPartOfSpeechRA.Guid.Should().Be(_nounId);
        });
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ASenseWithoutGrammaticalInfoGetsItFromFwLite()
    {
        await CreateVerb();
        Guid senseId = default;
        await EditInLcm(_lcm, project => senseId = AddSense(project, LexEntry(project, _entryId), "family").Guid);
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await _lcm.InFwLite(api => api.SetSensePartOfSpeech(senseId, _verbId));
        await second.SyncWith(_lcm);
        // Both make it before they know of the other
        await InLcm(_lcm, project => PartOfSpeechOf(project, senseId).Should().Be(_verbId));
        await InLcm(second, project => PartOfSpeechOf(project, senseId).Should().Be(_verbId));
        await Settle(_lcm, second);

        (await Query(_lcm, db => db.GrammaticalInfo.CountAsync())).Should().Be(2);
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task SubsensesKeepTheirPlace()
    {
        Guid first = default, second = default, nested = default, other = default;
        await AssertComesBack(_lcm, project =>
        {
            var factory = project.Cache.ServiceLocator.GetInstance<ILexSenseFactory>();
            var sense = LexSense(project, _senseId);
            sense.SensesOS.Add(factory.Create());
            sense.SensesOS.Add(factory.Create());
            sense.SensesOS[0].SensesOS.Add(factory.Create());
            (first, second, nested) = (sense.SensesOS[0].Guid, sense.SensesOS[1].Guid, sense.SensesOS[0].SensesOS[0].Guid);
            other = AddSense(project, LexEntry(project, _entryId), "other").Guid;
        });
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Select(sense => sense.Id).Should().Equal(_senseId, first, nested, second, other);

        await AssertComesBack(_lcm, project =>
        {
            LexSense(project, _senseId).SensesOS.Insert(0, LexSense(project, second));
            LexSense(project, other).SensesOS.Add(LexSense(project, nested));
        });
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Select(sense => sense.Id).Should().Equal(_senseId, second, first, other, nested);
        await InLcm(_lcm, project => LexSense(project, nested).Owner.Guid.Should().Be(other));
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task SubsensesOfASenseDeletedInFwLiteMoveUp()
    {
        Guid child = default, grandchild = default;
        await EditInLcm(_lcm, project =>
        {
            var factory = project.Cache.ServiceLocator.GetInstance<ILexSenseFactory>();
            var sense = LexSense(project, _senseId);
            sense.SensesOS.Add(factory.Create());
            sense.SensesOS[0].SensesOS.Add(factory.Create());
            sense.SensesOS[0].SensesOS[0].Source = Text(project, "a book");
            (child, grandchild) = (sense.SensesOS[0].Guid, sense.SensesOS[0].SensesOS[0].Guid);
        });
        await _lcm.InFwLite(api => api.DeleteSense(_entryId, child));

        await InLcm(_lcm, project =>
        {
            LexSense(project, _senseId).SensesOS.Should().ContainSingle().Which.Guid.Should().Be(grandchild);
            LexSense(project, grandchild).Source.Text.Should().Be("a book");
        });
        (await StoredSense(_lcm, grandchild)).Details!.ParentSenseId.Should().Be(_senseId);
        await InLcm(_lcm, project => project.ChangesFromOthers.Should().Be(0));
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ASenseDeletedInFwLiteTakesItsGrammaticalInfoAlong()
    {
        await _lcm.InFwLite(api => api.DeleteSense(_entryId, _senseId));
        await InLcm(_lcm, project => LexEntry(project, _entryId).MorphoSyntaxAnalysesOC.Should().BeEmpty());
        (await Query(_lcm, db => db.GrammaticalInfo.CountAsync())).Should().Be(0);
        await AssertSameInBoth(_lcm);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASenseMovedToANewEntryInFwLiteKeepsWhatOnlyLcmHas(bool isShared)
    {
        Guid otherId = default;
        await EditInLcm(_lcm, project =>
        {
            var sense = LexSense(project, _senseId);
            sense.Source = Text(project, "a book");
            sense.ExamplesOS[0].Reference = Text(project, "page 1");
            otherId = AddSense(project, LexEntry(project, _entryId), "other", isShared ? sense.MorphoSyntaxAnalysisRA : null).Guid;
        });
        var newEntryId = Guid.NewGuid();
        await _lcm.InFwLite(async api =>
        {
            await api.CreateEntry(new Entry { Id = newEntryId, LexemeForm = { { "en", "building" } } });
            await api.MoveSense(newEntryId, _senseId, new BetweenPosition(null, null), MoveKind.Reparent);
        });

        await InLcm(_lcm, AssertMoved);
        await InLcm(_lcm, project =>
        {
            project.ChangesFromOthers.Should().Be(0);
            AssertMoved(project);
        });
        await AssertSameInBoth(_lcm);

        // This time liblcm has the entry already
        await _lcm.InFwLite(api => api.MoveSense(_entryId, _senseId, new BetweenPosition(otherId, null), MoveKind.Reparent));
        newEntryId = _entryId;
        await InLcm(_lcm, AssertMoved);
        await AssertSameInBoth(_lcm);

        void AssertMoved(LcmProject project)
        {
            var sense = LexSense(project, _senseId);
            sense.Entry.Guid.Should().Be(newEntryId);
            sense.Source.Text.Should().Be("a book");
            sense.ExamplesOS.Should().ContainSingle().Which.Reference.Text.Should().Be("page 1");
            PartOfSpeechOf(project, _senseId).Should().Be(_nounId);
            sense.MorphoSyntaxAnalysisRA.Owner.Should().Be(sense.Entry);
            if (isShared) PartOfSpeechOf(project, otherId).Should().Be(_nounId);
        }
    }

    /// <summary>Real projects have this, and opening one may not change it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASenseThatAlwaysHadGrammaticalInfoOfAnotherEntryKeepsIt(bool isShared)
    {
        Guid otherId = default, infoId = default;
        await EditInLcm(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var entry = services.GetInstance<ILexEntryFactory>().Create();
            entry.LexemeFormOA = services.GetInstance<IMoStemAllomorphFactory>().Create();
            var info = LexSense(project, _senseId).MorphoSyntaxAnalysisRA;
            if (!isShared)
            {
                // No sense of the entry that owns it has this one
                info = services.GetInstance<IMoStemMsaFactory>().Create();
                LexEntry(project, _entryId).MorphoSyntaxAnalysesOC.Add(info);
            }
            (otherId, infoId) = (AddSense(project, entry, "other", info).Guid, info.Guid);
        });
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        // The second one compares everything, as it has never been open there
        foreach (var device in new[] { _lcm, second })
        {
            await InLcm(device, project =>
            {
                project.ChangesFromOthers.Should().Be(0);
                LexSense(project, otherId).MorphoSyntaxAnalysisRA.Guid.Should().Be(infoId);
                LexSense(project, otherId).MorphoSyntaxAnalysisRA.Owner.Guid.Should().Be(_entryId);
            });
        }
    }

    [Fact]
    public async Task TwoPeopleChangingDifferentPartsOfASenseKeepBoth()
    {
        await EditInLcm(_lcm, project =>
        {
            project.Cache.ServiceLocator.WritingSystemManager.GetOrSet("fr", out var french);
            project.Cache.ServiceLocator.WritingSystems.AddToCurrentAnalysisWritingSystems(french);
        });
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await EditInLcm(_lcm, project =>
        {
            LexSense(project, _senseId).Source = Text(project, "a book");
            LexSense(project, _senseId).UsageNote.set_String(project.Cache.DefaultAnalWs, "polite");
        });
        await EditInLcm(second, project =>
        {
            var french = project.Cache.ServiceLocator.WritingSystemManager.GetWsFromStr("fr");
            LexSense(project, _senseId).ScientificName = Text(project, "Domus");
            LexSense(project, _senseId).UsageNote.set_String(french, TsStringUtils.MakeString("poli", french));
        });
        await Settle(_lcm, second);

        await InLcm(_lcm, project =>
        {
            var sense = LexSense(project, _senseId);
            sense.Source.Text.Should().Be("a book");
            sense.ScientificName.Text.Should().Be("Domus");
            sense.UsageNote.StringCount.Should().Be(2);
        });
    }

    [Fact]
    public async Task ADeletedSenseIsWholeAgainAfterAnUndo()
    {
        await EditInLcm(_lcm, project => LexSense(project, _senseId).Source = Text(project, "a book"));
        string expected;
        await using (var project = await _lcm.OpenWithLcm())
        {
            expected = _lcm.Export(project.Cache, "before");
            UndoableUnitOfWorkHelper.Do("undo", "redo", project.Cache.ActionHandlerAccessor, () => LexSense(project, _senseId).Delete());
            project.Save();
            (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Should().BeEmpty();
            project.Cache.ActionHandlerAccessor.Undo();
            project.Save();
        }
        await using (var project = await _lcm.OpenWithLcm())
        {
            FwDataDiff.Compare(expected, _lcm.Export(project.Cache, "after"), project.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>())
                .Where(difference => !difference.Contains("DateModified")).Should().BeEmpty();
            LexSense(project, _senseId).MorphoSyntaxAnalysisRA.Should().NotBeNull();
        }
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ASaveThatWouldLoseSomethingFails()
    {
        var before = await CountCommits(_lcm);
        await using var project = await _lcm.OpenWithLcm();
        var field = 0;
        Change(project, services => field = services.GetInstance<IFwMetaDataCacheManaged>()
            .AddCustomField("LexSense", "Times", CellarPropertyType.Time, 0, "", 0, Guid.Empty));
        Change(project, _ => project.Cache.DomainDataByFlid.SetTime(LexSense(project, _senseId).Hvo, field, 1));

        project.Invoking(p => p.Save()).Should().Throw<Exception>().Which.ToString().Should().Contain("custom field");
        (await CountCommits(_lcm)).Should().Be(before);
    }
}
