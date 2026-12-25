using System.Runtime.CompilerServices;
using FwLiteProjectSync;
using LcmCrdt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using MiniLcm.Models;
using SIL.Harmony.Db;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Core.Text;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;

namespace LcmStore.Tests;

public sealed partial class LcmStoreTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine("work", $"{Guid.NewGuid():N}"[..12]);
    private readonly List<Device> _devices = [];
    private Device _lcm = null!;
    private readonly Guid _entryId = Guid.NewGuid();
    private readonly Guid _senseId = Guid.NewGuid();
    private readonly Guid _nounId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        _lcm = NewDevice("lcm");
        var source = _lcm.NewFwData();
        using (var api = _lcm.FwDataFactory.GetFwDataMiniLcmApi(source, true))
        {
            await api.CreatePartOfSpeech(new PartOfSpeech { Id = _nounId, Name = { { "en", "Noun" } } });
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
                        PartOfSpeechId = _nounId,
                        ExampleSentences = [new ExampleSentence { Id = Guid.NewGuid(), Sentence = { { "en", new RichString("a big house", "en") } } }]
                    }
                ]
            });
        }
        await _lcm.Import(source);
    }

    public async Task DisposeAsync()
    {
        foreach (var device in _devices) await device.DisposeAsync();
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (IOException)
        {
            // SQLite can still have a file open
        }
    }

    private Device NewDevice([CallerArgumentExpression(nameof(name))] string name = "device")
    {
        var device = new Device(Path.Combine(_folder, name.Trim('"')));
        _devices.Add(device);
        return device;
    }

    private static void Change(LcmProject project, Action<ILcmServiceLocator> change) =>
        NonUndoableUnitOfWorkHelper.Do(project.Cache.ActionHandlerAccessor, () => change(project.Cache.ServiceLocator));

    private static ITsString Text(LcmProject project, string text) => TsStringUtils.MakeString(text, project.Cache.DefaultAnalWs);

    private static ILexEntry LexEntry(LcmProject project, Guid id) => project.Cache.ServiceLocator.GetInstance<ILexEntryRepository>().GetObject(id);

    private static ILexSense LexSense(LcmProject project, Guid id) => project.Cache.ServiceLocator.GetInstance<ILexSenseRepository>().GetObject(id);

    private static Task<int> CountCommits(Device device) => device.WithScope(async services =>
    {
        await using var db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
        return await ((ICrdtDbContext)db).Commits.CountAsync();
    });

    /// <summary>Both views of the device's project have the same MiniLcm data.</summary>
    private static async Task AssertSameInBoth(Device device)
    {
        await using var project = await device.OpenWithLcm();
        var expected = await project.MiniLcm.GetAllEntries().ToArrayAsync();
        var actual = await device.FromFwLite(async api => await api.GetAllEntries().ToArrayAsync());
        // The sync helpers are what decides whether they are the same
        var recorder = new RecordingMiniLcmApi(new WriteIgnoringMiniLcmApi(project.MiniLcm));
        await new MiniLcmData(null, [], [], [], [], [], actual).SyncTo(new MiniLcmData(null, [], [], [], [], [], expected), recorder);
        recorder.RunRecords.Should().BeEmpty();
        actual.Select(e => e.Id).Should().BeEquivalentTo(expected.Select(e => e.Id));
    }

    [Fact]
    public async Task ImportKeepsEverything()
    {
        var source = new FwDataMiniLcmBridge.FwDataProject("store-test", Path.Combine(_lcm.Folder, "fwdata"));
        string expected;
        using (var api = _lcm.FwDataFactory.GetFwDataMiniLcmApi(source, false)) expected = _lcm.Export(api.Cache, "from-fwdata");
        await using var project = await _lcm.OpenWithLcm();
        var export = _lcm.Export(project.Cache, "from-crdt");

        var differences = FwDataDiff.Compare(expected, export, project.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>());

        FwDataDiff.CountObjects(export).Should().BeGreaterThan(1000);
        differences.Should().BeEmpty();
        project.ChangesFromOthers.Should().Be(0);
    }

    [Fact]
    public async Task OpeningChangesNothing()
    {
        var before = await CountCommits(_lcm);
        await (await _lcm.OpenWithLcm()).DisposeAsync();
        await (await _lcm.OpenWithLcm()).DisposeAsync();
        (await CountCommits(_lcm)).Should().Be(before);
    }

    [Fact]
    public async Task ASaveIsThereWhenItIsOpenedAgain()
    {
        await using (var project = await _lcm.OpenWithLcm())
        {
            Change(project, services =>
            {
                var field = services.GetInstance<IFwMetaDataCacheManaged>().AddCustomField("LexEntry", "Remark", CellarPropertyType.String, 0, "", WritingSystemServices.kwsAnal, Guid.Empty);
                var entry = LexEntry(project, _entryId);
                project.Cache.DomainDataByFlid.SetString(entry.Hvo, field, Text(project, "custom"));
                entry.Bibliography.set_String(project.Cache.DefaultAnalWs, "a book");
                var text = services.GetInstance<ITextFactory>().Create();
                text.ContentsOA = services.GetInstance<IStTextFactory>().Create();
                text.ContentsOA.AddNewTextPara("Normal");
                ((IStTxtPara)text.ContentsOA.ParagraphsOS[0]).Contents = Text(project, "Once upon a time.");
            });
            project.Save();
        }
        await using (var project = await _lcm.OpenWithLcm())
        {
            var entry = LexEntry(project, _entryId);
            entry.Bibliography.AnalysisDefaultWritingSystem.Text.Should().Be("a book");
            var field = project.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>().GetFieldId("LexEntry", "Remark", false);
            project.Cache.DomainDataByFlid.get_StringProp(entry.Hvo, field).Text.Should().Be("custom");
            var text = project.Cache.ServiceLocator.GetInstance<ITextRepository>().AllInstances().Should().ContainSingle().Subject;
            ((IStTxtPara)text.ContentsOA.ParagraphsOS[0]).Contents.Text.Should().Be("Once upon a time.");
        }
    }

    [Fact]
    public async Task FwLiteSeesWhatLcmSaves()
    {
        Guid newEntryId, newSenseId;
        await using (var project = await _lcm.OpenWithLcm())
        {
            ILexEntry? entry = null;
            ILexSense? sense = null;
            Change(project, services =>
            {
                var old = LexSense(project, _senseId);
                old.Gloss.set_String(project.Cache.DefaultAnalWs, "a place to live");
                sense = services.GetInstance<ILexSenseFactory>().Create();
                LexEntry(project, _entryId).SensesOS.Insert(0, sense);
                sense.Gloss.set_String(project.Cache.DefaultAnalWs, "family");
                entry = services.GetInstance<ILexEntryFactory>().Create();
                entry.LexemeFormOA = services.GetInstance<IMoStemAllomorphFactory>().Create();
                entry.LexemeFormOA.Form.set_String(project.Cache.DefaultVernWs, "tree");
            });
            newEntryId = entry!.Guid;
            newSenseId = sense!.Guid;
            project.Save();
        }

        await _lcm.InFwLite(async api =>
        {
            var house = await api.GetEntry(_entryId);
            house!.Senses.Select(s => s.Id).Should().Equal(newSenseId, _senseId);
            house.Senses.Select(s => s.Gloss["en"]).Should().Equal("family", "a place to live");
            (await api.GetEntry(newEntryId))!.LexemeForm["en"].Should().Be("tree");
        });
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ADeletedEntryIsDeletedInFwLite()
    {
        await using (var project = await _lcm.OpenWithLcm())
        {
            Change(project, _ => LexEntry(project, _entryId).Delete());
            project.Save();
        }
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId))).Should().BeNull();
        await using (var project = await _lcm.OpenWithLcm())
            project.Cache.ServiceLocator.GetInstance<ILexEntryRepository>().TryGetObject(_entryId, out _).Should().BeFalse();
    }

    [Fact]
    public async Task AnUndoneDeletionComesBackInBoth()
    {
        await using (var project = await _lcm.OpenWithLcm())
        {
            UndoableUnitOfWorkHelper.Do("undo", "redo", project.Cache.ActionHandlerAccessor, () => LexEntry(project, _entryId).Delete());
            project.Save();
            project.Cache.ActionHandlerAccessor.Undo();
            project.Save();
        }
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Should().ContainSingle().Which.Gloss["en"].Should().Be("building");
        await using (var project = await _lcm.OpenWithLcm())
            LexEntry(project, _entryId).SensesOS.Should().ContainSingle().Which.ExamplesOS.Should().ContainSingle();
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task LcmSeesWhatFwLiteChanges()
    {
        var newEntryId = Guid.NewGuid();
        var verbId = Guid.NewGuid();
        await _lcm.InFwLite(async api =>
        {
            await api.CreatePartOfSpeech(new PartOfSpeech { Id = verbId, Name = { { "en", "Verb" } } });
            var sense = (await api.GetEntry(_entryId))!.Senses.Single();
            var changed = sense.Copy();
            changed.Gloss["en"] = "changed in FW Lite";
            await api.UpdateSense(_entryId, sense, changed);
            await api.SetSensePartOfSpeech(_senseId, verbId);
            await api.CreateEntry(new Entry { Id = newEntryId, LexemeForm = { { "en", "new" } }, Senses = [new Sense { Gloss = { { "en", "recent" } } }] });
        });

        await using (var project = await _lcm.OpenWithLcm())
        {
            project.ChangesFromOthers.Should().BePositive();
            var sense = LexSense(project, _senseId);
            sense.Gloss.AnalysisDefaultWritingSystem.Text.Should().Be("changed in FW Lite");
            ((IMoStemMsa)sense.MorphoSyntaxAnalysisRA).PartOfSpeechRA.Guid.Should().Be(verbId);
            LexEntry(project, newEntryId).SensesOS.Single().Gloss.AnalysisDefaultWritingSystem.Text.Should().Be("recent");
        }
        // It's saved, so nothing is left to do the next time
        await using (var project = await _lcm.OpenWithLcm())
        {
            project.ChangesFromOthers.Should().Be(0);
            LexEntry(project, newEntryId).LexemeFormOA.Form.VernacularDefaultWritingSystem.Text.Should().Be("new");
        }
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task AnEntryDeletedInFwLiteIsDeletedInLcm()
    {
        await _lcm.InFwLite(api => api.DeleteEntry(_entryId));
        await using var project = await _lcm.OpenWithLcm();
        project.Cache.ServiceLocator.GetInstance<ILexEntryRepository>().TryGetObject(_entryId, out _).Should().BeFalse();
        project.Cache.ServiceLocator.GetInstance<ILexSenseRepository>().TryGetObject(_senseId, out _).Should().BeFalse();
    }

    [Fact]
    public async Task LcmAndFwLiteOnTwoDevicesMerge()
    {
        var fwLite = NewDevice("fwlite");
        await fwLite.SyncWith(_lcm);

        await fwLite.InFwLite(async api =>
        {
            var sense = (await api.GetEntry(_entryId))!.Senses.Single();
            var changed = sense.Copy();
            changed.Definition["en"] = new RichString("from FW Lite", "en");
            await api.UpdateSense(_entryId, sense, changed);
        });
        await using (var project = await _lcm.OpenWithLcm())
        {
            Change(project, _ =>
            {
                LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "from LCM");
                LexSense(project, _senseId).EncyclopedicInfo.set_String(project.Cache.DefaultAnalWs, "only LCM has this");
            });
            project.Save();
        }
        await fwLite.SyncWith(_lcm);

        var merged = (await fwLite.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single();
        merged.Gloss["en"].Should().Be("from LCM");
        merged.Definition["en"].GetPlainText().Should().Be("from FW Lite");
        await using (var project = await _lcm.OpenWithLcm())
        {
            var sense = LexSense(project, _senseId);
            sense.Gloss.AnalysisDefaultWritingSystem.Text.Should().Be("from LCM");
            sense.Definition.AnalysisDefaultWritingSystem.Text.Should().Be("from FW Lite");
            sense.EncyclopedicInfo.AnalysisDefaultWritingSystem.Text.Should().Be("only LCM has this");
        }
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task TwoLcmDevicesAndFwLiteEndUpTheSame()
    {
        var second = NewDevice("second");
        var fwLite = NewDevice("fwlite");
        await second.SyncWith(_lcm);
        await fwLite.SyncWith(_lcm);

        var complexFormId = Guid.NewGuid();
        await fwLite.InFwLite(async api =>
        {
            await api.CreateEntry(new Entry { Id = complexFormId, LexemeForm = { { "en", "house party" } }, Senses = [new Sense { Gloss = { { "en", "event" } } }] });
            await api.CreateComplexFormComponent(ComplexFormComponent.FromEntries(
                (await api.GetEntry(complexFormId))!, (await api.GetEntry(_entryId))!));
        });
        await EditWithLcm(_lcm, project =>
        {
            LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "first");
            LexEntry(project, _entryId).Bibliography.set_String(project.Cache.DefaultAnalWs, "from the first");
        });
        await EditWithLcm(second, project =>
        {
            LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "second");
            LexEntry(project, _entryId).Restrictions.set_String(project.Cache.DefaultAnalWs, "from the second");
        });

        // Both LCM devices get FW Lite's entry and complex form, and each makes the FLEx objects for it.
        await _lcm.SyncWith(fwLite);
        await second.SyncWith(fwLite);
        await EditWithLcm(_lcm, _ => { });
        await EditWithLcm(second, _ => { });
        for (var i = 0; i < 3; i++)
        {
            await fwLite.SyncWith(_lcm);
            await fwLite.SyncWith(second);
            await fwLite.SyncWith(_lcm);
            await EditWithLcm(_lcm, _ => { });
            await EditWithLcm(second, _ => { });
        }

        var commits = await CountCommits(fwLite);
        (await CountCommits(_lcm)).Should().Be(commits, "opening it once more must not lead to new changes for ever");
        (await CountCommits(second)).Should().Be(commits);

        await using var one = await _lcm.OpenWithLcm();
        await using var two = await second.OpenWithLcm();
        FwDataDiff.Compare(_lcm.Export(one.Cache, "one"), second.Export(two.Cache, "two"), one.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>())
            .Should().BeEmpty();
        var entry = LexEntry(one, _entryId);
        entry.Bibliography.AnalysisDefaultWritingSystem.Text.Should().Be("from the first");
        entry.Restrictions.AnalysisDefaultWritingSystem.Text.Should().Be("from the second");
        LexSense(one, _senseId).Gloss.AnalysisDefaultWritingSystem.Text.Should().Be("second");
        LexEntry(one, complexFormId).EntryRefsOS.Should().ContainSingle().Which.ComponentLexemesRS.Should().ContainSingle();
        LexEntry(one, complexFormId).SensesOS.Should().ContainSingle();
        (await fwLite.FromFwLite(api => api.GetEntry(complexFormId)))!.Components.Should().ContainSingle();

        static async Task EditWithLcm(Device device, Action<LcmProject> edit)
        {
            await using var project = await device.OpenWithLcm();
            Change(project, _ => edit(project));
            project.Save();
        }
    }

    [Fact]
    public async Task AFailedSaveChangesNothingAndCanBeRepeated()
    {
        var before = await CountCommits(_lcm);
        await using var project = await _lcm.OpenWithLcm();
        Change(project, _ =>
        {
            LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "saved later");
            LexEntry(project, _entryId).Bibliography.set_String(project.Cache.DefaultAnalWs, "saved later");
        });
        await _lcm.WithScope(async services =>
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
            // The save writes the LCM objects first, so this fails when half of it is done
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER fail_sense BEFORE UPDATE ON \"Sense\" BEGIN SELECT RAISE(ABORT, 'test'); END");
            return true;
        });

        project.Invoking(p => p.Save()).Should().Throw<Exception>();
        (await CountCommits(_lcm)).Should().Be(before);

        await _lcm.WithScope(async services =>
        {
            await using var db = await services.GetRequiredService<IDbContextFactory<LcmCrdtDbContext>>().CreateDbContextAsync();
            return await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_sense");
        });
        project.Save();
        await project.DisposeAsync();

        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single().Gloss["en"].Should().Be("saved later");
        await using var again = await _lcm.OpenWithLcm();
        LexEntry(again, _entryId).Bibliography.AnalysisDefaultWritingSystem.Text.Should().Be("saved later");
    }

    [Fact]
    public async Task OnlyOneCanHaveItOpen()
    {
        await using var project = await _lcm.OpenWithLcm();
        await _lcm.Invoking(device => device.OpenWithLcm()).Should().ThrowAsync<LcmFileLockedException>();
    }

    [Fact]
    public async Task AChangeByFwLiteWhileItIsOpenIsNotOverwritten()
    {
        await using (var project = await _lcm.OpenWithLcm())
        {
            await _lcm.InFwLite(async api =>
            {
                var sense = (await api.GetEntry(_entryId))!.Senses.Single();
                var changed = sense.Copy();
                changed.Gloss["en"] = "FW Lite";
                await api.UpdateSense(_entryId, sense, changed);
            });
            Change(project, _ => LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "LCM"));
            project.Invoking(p => p.Save()).Should().Throw<InvalidOperationException>();
        }
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single().Gloss["en"].Should().Be("FW Lite");
    }

    [Fact]
    public async Task AProjectWithoutLcmDataIsNotForLcm()
    {
        (await _lcm.LcmProjects.HasLcmData(_lcm.Project)).Should().BeTrue();
        var fwLite = NewDevice("fwlite");
        var project = await fwLite.CreateEmptyProject();
        (await fwLite.LcmProjects.HasLcmData(project)).Should().BeFalse();
        await fwLite.Invoking(device => device.OpenWithLcm()).Should().ThrowAsync<InvalidOperationException>();
    }
}
