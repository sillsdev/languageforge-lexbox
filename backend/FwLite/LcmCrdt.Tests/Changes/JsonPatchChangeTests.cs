using System.Text.Json;
using LcmCrdt.Changes;
using LcmCrdt.Changes.CustomJsonPatches;
using LcmCrdt.Changes.ExampleSentences;
using SIL.Harmony.Changes;
using SystemTextJsonPatch;
using SystemTextJsonPatch.Operations;

namespace LcmCrdt.Tests.Changes;

public class JsonPatchChangeTests
{
    [Fact]
    public void NewChangeDirect_ThrowsForRemoveAtIndex()
    {
        var patch = new JsonPatchDocument<Entry>();
        patch.Operations.Add(new Operation<Entry>("remove", "/senses/1", null, null));
        var act = () => new JsonPatchChange<Entry>(Guid.NewGuid(), patch);
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void NewChangeIPatchDoc_ThrowsForRemoveAtIndex()
    {
        var patch = new JsonPatchDocument<Entry>();
        patch.Operations.Add(new Operation<Entry>("remove", "/senses/1", null, null));
        var act = () => new JsonPatchChange<Entry>(Guid.NewGuid(), patch);
        act.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData("/Senses/0")]
    [InlineData("/Senses/10")]
    [InlineData("/Senses/-0")] // the patch library parses signed indexes too
    [InlineData("/Senses/-1")]
    [InlineData("/Senses/-")]
    [InlineData("/Senses/+1")]
    [InlineData("/Senses/0/Gloss/es-419")]
    [InlineData("/Senses/-0/Gloss/es-419")]
    public void NewChange_ThrowsForRemoveWithIndexInPath(string path)
    {
        var act = () => new JsonPatchChange<Entry>(Guid.NewGuid(), RemovePatch<Entry>(path));
        act.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData("es-419")]
    [InlineData("qaa-x-minority2")]
    public async Task CanRemoveMultiStringValue_WhenWritingSystemEndsInDigit(string ws)
    {
        var entry = new Entry { LexemeForm = { { "en", "apple" }, { ws, "manzana" } } };
        var change = new JsonPatchChange<Entry>(entry.Id, RemovePatch<Entry>($"/LexemeForm/{ws}"));

        // other clients validate the change again when they deserialize it
        var json = JsonSerializer.Serialize(change, TestJsonOptions.Harmony());
        var received = JsonSerializer.Deserialize<JsonPatchChange<Entry>>(json, TestJsonOptions.Harmony())!;
        await received.ApplyChange(entry, null!);

        entry.LexemeForm.Values.Should().ContainSingle().Which.Key.Code.Should().Be("en");
    }

    public static TheoryData<IChange, string> ChangesWithAPatch() => new()
    {
        { new JsonPatchChange<Entry>(Guid.NewGuid(), RemovePatch<Entry>("/Marker")), "/Senses/0" },
        { new JsonPatchChange<Entry>(Guid.NewGuid(), RemovePatch<Entry>("/Marker")), "/Senses/-" },
        { new JsonPatchExampleSentenceChange(Guid.NewGuid(), RemovePatch<ExampleSentence>("/Marker")), "/Translations/0" },
        { new UpdateTranslationChange(Guid.NewGuid(), Guid.NewGuid(), RemovePatch<Translation>("/Marker")), "/Text/0" },
        { new UpdateSensePictureChange(Guid.NewGuid(), Guid.NewGuid(), RemovePatch<Picture>("/Marker")), "/Caption/0" },
    };

    [Theory]
    [MemberData(nameof(ChangesWithAPatch))]
    public void StoredChangeStaysReadable_WhenItsPathWouldBeRejectedOnCreate(IChange change, string rejectedPath)
    {
        var options = TestJsonOptions.Sync();
        var storedJson = JsonSerializer.Serialize(change, options).Replace("/Marker", rejectedPath);
        storedJson.Should().Contain(rejectedPath);

        var read = JsonSerializer.Deserialize<IChange>(storedJson, options);

        read.Should().BeOfType(change.GetType());
        JsonSerializer.Serialize(read, options).Should().Be(storedJson);
    }

    private static JsonPatchDocument<T> RemovePatch<T>(string path) where T : class
    {
        var patch = new JsonPatchDocument<T>();
        patch.Operations.Add(new Operation<T>("remove", path, null, null));
        return patch;
    }
}
