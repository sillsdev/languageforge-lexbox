using System.Text.Json;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models.FieldWorks;
using SIL.Harmony.Changes;

namespace LcmCrdt.Tests.Changes;

public class FieldWorksDataChangeTests(MiniLcmApiFixture fixture) : IClassFixture<MiniLcmApiFixture>
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private async Task<Entry> CreateEntry(string form) => await fixture.Api.CreateEntry(new Entry { LexemeForm = { { "en", form } } });

    private static FieldWorksData DataFor(Entry entry, Dictionary<string, JsonElement> data) => new()
    {
        Id = FieldWorksData.IdFor(FieldWorksDataType.Entry, entry.Id),
        Type = FieldWorksDataType.Entry,
        ObjectId = entry.Id,
        OwnerId = entry.Id,
        Data = data,
    };

    private async Task AddChange(IChange change) => await fixture.DataModel.AddChange(Guid.NewGuid(), change);

    private async Task<FieldWorksData?> Stored(FieldWorksData data) =>
        await fixture.DbContext.FieldWorksData.SingleOrDefaultAsync(d => d.Id == data.Id);

    [Fact]
    public async Task EditsToDifferentPropertiesAreBothKept()
    {
        var original = DataFor(await CreateEntry("both"), new() { ["A"] = Json("a"), ["B"] = Json("b"), ["C"] = Json("c") });
        await AddChange(new CreateFieldWorksDataChange(original));

        // Two clients that both started from the original.
        var one = original.Copy();
        one.Data["A"] = Json("changed");
        var other = original.Copy();
        other.Data.Remove("B");
        other.Data["D"] = Json("new");
        await AddChange(EditFieldWorksDataChange.Diff(original, one)!);
        await AddChange(EditFieldWorksDataChange.Diff(original, other)!);

        var stored = await Stored(original);
        stored!.Data.ToDictionary(p => p.Key, p => p.Value.GetString())
            .Should().BeEquivalentTo(new Dictionary<string, string> { ["A"] = "changed", ["C"] = "c", ["D"] = "new" });
    }

    [Fact]
    public void DiffOfEqualDataIsNull()
    {
        var data = DataFor(new Entry { Id = Guid.NewGuid() }, new() { ["A"] = Json(new { X = 1 }) });
        EditFieldWorksDataChange.Diff(data, data.Copy()).Should().BeNull();
    }

    [Fact]
    public async Task IsDeletedWithItsOwner()
    {
        var entry = await CreateEntry("owner");
        var data = DataFor(entry, new() { ["A"] = Json("a") });
        await AddChange(new CreateFieldWorksDataChange(data));
        (await Stored(data)).Should().NotBeNull();

        await fixture.Api.DeleteEntry(entry.Id);

        (await Stored(data)).Should().BeNull();
    }

    [Fact]
    public async Task IsNotCreatedForADeletedOwner()
    {
        var entry = await CreateEntry("gone");
        await fixture.Api.DeleteEntry(entry.Id);
        var data = DataFor(entry, new() { ["A"] = Json("a") });

        await AddChange(new CreateFieldWorksDataChange(data));

        (await Stored(data)).Should().BeNull();
    }

    [Fact]
    public async Task DeletingAReferencedEntryRemovesTheReference()
    {
        var target = await CreateEntry("target");
        var kept = Guid.NewGuid();
        var data = DataFor(await CreateEntry("referrer"), new()
        {
            ["Single"] = Json(target.Id),
            ["Refs"] = Json(new[] { new { ComponentIds = new[] { kept, target.Id }, Primary = target.Id, Text = "same" } }),
        });
        await AddChange(new CreateFieldWorksDataChange(data));

        await fixture.Api.DeleteEntry(target.Id);

        var stored = await Stored(data);
        stored!.Data.Should().NotContainKey("Single");
        JsonElement.DeepEquals(stored.Data["Refs"], Json(new[] { new { ComponentIds = new[] { kept }, Text = "same" } }))
            .Should().BeTrue(stored.Data["Refs"].GetRawText());
    }
}
