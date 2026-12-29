using LcmCrdt;
using LcmCrdt.FieldWorks;
using LcmCrdt.MediaServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniLcm;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.SyncHelpers;
using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Infrastructure;

namespace LcmStore.Tests;

/// <summary>What liblcm keeps in files next to the project, what else is written to the database, and what can go wrong with those.</summary>
public sealed partial class LcmStoreTests
{
    private const string AudioWs = "en-Zxxx-x-audio";

    [Fact]
    public async Task WritingSystemsKeepTheirNameAndSortOrderOnAnotherDevice()
    {
        const string rules = "&b < a";
        await _lcm.InFwLite(async api =>
        {
            foreach (var before in (await api.GetWritingSystems()).Vernacular)
                await WritingSystemSync.Sync(before, before with { Name = "Our English", IcuCollationRules = rules }, api);
        });
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await EditInLcm(second, project =>
        {
            project.Cache.LangProject.DefaultVernacularWritingSystem.LanguageName.Should().Be("Our English");
            // Saves the object that has the lists of writing systems
            project.Cache.LangProject.WorldRegion.set_String(project.Cache.DefaultAnalWs, "somewhere");
        });

        var writingSystem = (await second.FromFwLite(api => api.GetWritingSystems())).Vernacular.Single();
        writingSystem.Name.Should().Be("Our English");
        writingSystem.IcuCollationRules.Should().Be(rules);
        await InLcm(second, async project =>
        {
            var inLcm = (await project.MiniLcm.GetWritingSystems()).Vernacular.Single();
            (inLcm.Name, inLcm.IcuCollationRules).Should().Be(("Our English", rules));
        });
    }

    private static async Task InLcm(Device device, Func<LcmProject, Task> check)
    {
        await using var project = await device.OpenWithLcm();
        await check(project);
    }

    [Fact]
    public async Task AWritingSystemHiddenInLcmDoesNotStopItFromOpening()
    {
        await _lcm.InFwLite(api => api.CreateWritingSystem(new WritingSystem { Id = Guid.NewGuid(), WsId = "fr", Name = "French", Abbreviation = "Fr", Font = "Arial", Type = WritingSystemType.Vernacular }));
        await EditInLcm(_lcm, project =>
        {
            var writingSystems = project.Cache.ServiceLocator.WritingSystems;
            writingSystems.CurrentVernacularWritingSystems.Remove(writingSystems.CurrentVernacularWritingSystems.Single(ws => ws.Id == "fr")).Should().BeTrue();
            writingSystems.VernacularWritingSystems.Should().Contain(ws => ws.Id == "fr");
        });
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await InLcm(second, project => project.Cache.ServiceLocator.WritingSystems.CurrentVernacularWritingSystems.Should().NotContain(ws => ws.Id == "fr"));
    }

    [Fact]
    public async Task ANewWritingSystemInLcmBringsItsTexts()
    {
        await EditInLcm(_lcm, project =>
        {
            project.Cache.ServiceLocator.WritingSystemManager.GetOrSet("de", out var german);
            project.Cache.ServiceLocator.WritingSystems.AddToCurrentAnalysisWritingSystems(german);
            LexSense(project, _senseId).Gloss.set_String(german.Handle, "Haus");
        });

        (await _lcm.FromFwLite(api => api.GetWritingSystems())).Analysis.Select(ws => ws.WsId.Code).Should().Equal("en", "de");
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single().Gloss["de"].Should().Be("Haus");
    }

    [Fact]
    public async Task FilesFromFwLiteKeepTheirUriInLcm()
    {
        var pictureId = Guid.NewGuid();
        MediaUri image = default, audio = default;
        await _lcm.InFwLite(async api =>
        {
            await api.CreateWritingSystem(new WritingSystem { Id = Guid.NewGuid(), WsId = AudioWs, Name = "English", Abbreviation = "Aud", Font = "Arial", Type = WritingSystemType.Vernacular });
            image = (await api.SaveFile(new MemoryStream([1, 2, 3]), new LcmFileMetadata("house.png", "image/png"))).MediaUri!.Value;
            audio = (await api.SaveFile(new MemoryStream([4, 5, 6]), new LcmFileMetadata("house.wav", "audio/wav"))).MediaUri!.Value;
            await api.CreatePicture(_entryId, _senseId, new Picture { Id = pictureId, MediaUri = image });
            var before = (await api.GetEntry(_entryId))!;
            var after = before.Copy();
            after.LexemeForm[AudioWs] = audio.ToString();
            await api.UpdateEntry(before, after);
        });
        // Gets the uris, but not the files
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        foreach (var (device, hasFiles) in new[] { (_lcm, true), (second, false) })
        {
            await EditInLcm(device, project =>
            {
                var file = LexSense(project, _senseId).PicturesOS.Single().PictureFileRA.AbsoluteInternalPath;
                File.Exists(file).Should().Be(hasFiles);
                var recording = LexEntry(project, _entryId).LexemeFormOA.Form.get_String(project.Cache.ServiceLocator.WritingSystemManager.GetWsFromStr(AudioWs)).Text;
                File.Exists(Path.Combine(project.Cache.LangProject.LinkedFilesRootDir, "AudioVisual", recording)).Should().Be(hasFiles);
                // So that both are written to MiniLcm again
                LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "edited");
                LexEntry(project, _entryId).CitationForm.set_String(project.Cache.DefaultVernWs, "houses");
            });
            await AssertUris(device);
        }
        await Settle(_lcm, second);
        await AssertUris(_lcm);
        await AssertUris(second);

        async Task AssertUris(Device device)
        {
            var entry = (await device.FromFwLite(api => api.GetEntry(_entryId)))!;
            entry.CitationForm["en"].Should().Be("houses");
            entry.LexemeForm[AudioWs].Should().Be(audio.ToString());
            entry.Senses.Single().Pictures.Should().ContainSingle().Which.MediaUri.Should().Be(image);
        }
    }

    [Fact]
    public async Task APictureFromLcmKeepsItsUriWhereItsFileIsMissing()
    {
        await EditInLcm(_lcm, project =>
        {
            var path = Path.Combine(project.Cache.LangProject.LinkedFilesRootDir, "Pictures", "tree.png");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1, 2, 3]);
            var picture = project.Cache.ServiceLocator.GetInstance<ICmPictureFactory>().Create();
            LexSense(project, _senseId).PicturesOS.Add(picture);
            picture.UpdatePicture(path, null, CmFolderTags.LocalPictures, 0);
        });
        var uri = await Uri(_lcm);
        uri.Should().NotBe(MediaUri.NotFound);
        var second = NewDevice("second");
        await second.SyncWith(_lcm);

        await EditInLcm(second, project => LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "edited"));

        (await Uri(second)).Should().Be(uri);

        async Task<MediaUri> Uri(Device device) => (await device.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single().Pictures.Single().MediaUri;
    }

    [Fact]
    public async Task ACustomFieldMadeWhileItIsOpenIsRead()
    {
        await using var project = await _lcm.OpenWithLcm();
        (await project.MiniLcm.GetCustomFieldDefinitions().ToArrayAsync()).Should().BeEmpty();
        Change(project, services => services.GetInstance<IFwMetaDataCacheManaged>()
            .AddCustomField("LexEntry", "Remark", CellarPropertyType.MultiUnicode, 0, "", SIL.LCModel.DomainServices.WritingSystemServices.kwsAnal, Guid.Empty));

        project.Save();

        (await project.MiniLcm.GetCustomFieldDefinitions().ToArrayAsync()).Should().ContainSingle().Which.Label.Should().Be("Remark");
    }

    [Fact]
    public async Task TheProjectCanBeSavedAfterUpdatingTheFieldWorksData()
    {
        await using (var project = await _lcm.OpenWithLcm())
        {
            (await project.UpdateFieldWorksData()).Should().BePositive();
            Change(project, _ => LexSense(project, _senseId).Gloss.set_String(project.Cache.DefaultAnalWs, "after that"));
            project.Save();
        }
        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single().Gloss["en"].Should().Be("after that");
        await InLcm(_lcm, project => project.ChangesFromOthers.Should().Be(0));
    }

    [Fact]
    public async Task AChangeByFwLiteWhileItIsBeingOpenedIsNotMissed()
    {
        await _lcm.WithScope(async services =>
        {
            using var store = new CrdtObjectStore(services, _lcm.Project);
            store.Open(_lcm.Project.DbPath, false, 0);
            await _lcm.InFwLite(api => api.CreateEntry(new Entry { LexemeForm = { { "en", "new" } } }));

            store.Invoking(s => s.FinishOpening(() => Task.CompletedTask)).Should().Throw<InvalidOperationException>().WithMessage("Another program changed*");
            return true;
        });

        await InLcm(_lcm, project => project.ChangesFromOthers.Should().BePositive());
    }

    [Fact]
    public async Task AFailedImportLeavesNothingBehind()
    {
        var device = NewDevice("other");
        var source = device.NewFwData();
        // A file where the folder should come
        Directory.CreateDirectory(Path.Combine(device.LcmFolder, source.Name));
        var blocker = Path.Combine(device.LcmFolder, source.Name, "WritingSystemStore");
        await File.WriteAllTextAsync(blocker, "");

        await device.Invoking(d => d.Import(source)).Should().ThrowAsync<IOException>();

        File.Delete(blocker);
        await device.Import(source);
        await InLcm(device, project => project.ChangesFromOthers.Should().Be(0));
    }

    /// <summary>Another entry's sense that has the same grammatical info as <see cref="_senseId"/>, as real projects have.</summary>
    private async Task<(Guid EntryId, Guid SenseId, Guid InfoId)> ShareInfoWithAnotherEntry()
    {
        (Guid, Guid, Guid) ids = default;
        await EditInLcm(_lcm, project =>
        {
            var services = project.Cache.ServiceLocator;
            var entry = services.GetInstance<ILexEntryFactory>().Create();
            entry.LexemeFormOA = services.GetInstance<IMoStemAllomorphFactory>().Create();
            var info = LexSense(project, _senseId).MorphoSyntaxAnalysisRA;
            ids = (entry.Guid, AddSense(project, entry, "other", info).Guid, info.Guid);
        });
        return ids;
    }

    [Fact]
    public async Task ANewPartOfSpeechFromFwLiteLeavesTheSenseOfAnotherEntryAlone()
    {
        await CreateVerb();
        var (entryId, otherId, infoId) = await ShareInfoWithAnotherEntry();

        await _lcm.InFwLite(api => api.SetSensePartOfSpeech(_senseId, _verbId));

        await InLcm(_lcm, project =>
        {
            PartOfSpeechOf(project, _senseId).Should().Be(_verbId);
            PartOfSpeechOf(project, otherId).Should().Be(_nounId);
            LexSense(project, otherId).MorphoSyntaxAnalysisRA.Guid.Should().Be(infoId);
            LexSense(project, otherId).MorphoSyntaxAnalysisRA.Owner.Guid.Should().Be(_entryId);
        });
        (await _lcm.FromFwLite(api => api.GetEntry(entryId)))!.Senses.Single().PartOfSpeechId.Should().Be(_nounId);
        await AssertSameInBoth(_lcm);
    }

    [Fact]
    public async Task ANewPartOfSpeechFromLcmReachesTheSenseOfAnotherEntry()
    {
        await CreateVerb();
        var (entryId, _, infoId) = await ShareInfoWithAnotherEntry();

        await EditInLcm(_lcm, project =>
            ((IMoStemMsa)project.Cache.ServiceLocator.GetObject(infoId)).PartOfSpeechRA = LcmPartOfSpeech(project, _verbId));

        (await _lcm.FromFwLite(api => api.GetEntry(_entryId)))!.Senses.Single().PartOfSpeechId.Should().Be(_verbId);
        (await _lcm.FromFwLite(api => api.GetEntry(entryId)))!.Senses.Single().PartOfSpeechId.Should().Be(_verbId);
        await AssertSameInBoth(_lcm);
    }
}
