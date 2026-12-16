using System.Text.Json;
using FwDataMiniLcmBridge.Api;
using FwDataMiniLcmBridge.Tests.Fixtures;
using MiniLcm.Media;
using MiniLcm.Models;
using MiniLcm.Models.FieldWorks;
using SIL.LCModel;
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
        var fwWritingSystems = writingSystems.Should().BeOfType<FwWritingSystems>().Subject;
        writingSystems.Vernacular.Concat(writingSystems.Analysis).Should().NotBeEmpty().And.AllBeOfType<FwWritingSystem>();
        fwWritingSystems.AllVernacular.Select(ws => ws.WsId).Should().Contain(writingSystems.Vernacular.Select(ws => ws.WsId));
        fwWritingSystems.AllAnalysis.Select(ws => ws.WsId).Should().Contain(writingSystems.Analysis.Select(ws => ws.WsId));
        (await _api.GetWritingSystem("en", WritingSystemType.Vernacular)).Should().BeOfType<FwWritingSystem>();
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
    public async Task SerializedAsEntry_MatchesAPlainEntry()
    {
        // Sync snapshots, the viewer and every other caller declare Entry, so the JSON must not change.
        var entry = await _api.GetEntry(_entryId);
        var plain = entry!.Copy();
        plain.Should().BeOfType<Entry>();

        JsonSerializer.Serialize<Entry>(entry).Should().Be(JsonSerializer.Serialize(plain));
    }
}
