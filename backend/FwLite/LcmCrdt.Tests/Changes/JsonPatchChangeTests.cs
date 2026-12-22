using System.Text.Json;
using LcmCrdt.Changes;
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

    private static JsonPatchDocument<T> RemovePatch<T>(string path) where T : class
    {
        var patch = new JsonPatchDocument<T>();
        patch.Operations.Add(new Operation<T>("remove", path, null, null));
        return patch;
    }
}
