using System.Text.Json;
using LcmCrdt.Changes;
using LcmCrdt.FieldWorks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MiniLcm.Models.FieldWorks;
using SIL.Harmony.Changes;
using SIL.Harmony.Config;

namespace LcmCrdt.Tests.Changes;

public class FieldWorksDataChangeTests(MiniLcmApiFixture fixture) : IClassFixture<MiniLcmApiFixture>
{
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private async Task<Entry> CreateEntry(string form) => await fixture.Api.CreateEntry(new Entry { LexemeForm = { { "en", form } } });

    private static FieldWorksData DataFor(Entry entry, Dictionary<string, JsonElement> data) => new()
    {
        Id = FieldWorksData.IdFor(FieldWorksDataType.Entry, entry.Id),
        Type = nameof(FieldWorksDataType.Entry),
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
    public async Task ATypeFromALaterVersionIsKept()
    {
        var data = DataFor(await CreateEntry("later version"), new() { ["A"] = Json("a") });
        data.Type = "SomethingNew";
        var options = fixture.GetService<IOptions<HarmonyConfig>>().Value.JsonSerializerOptions;
        var json = JsonSerializer.Serialize<IChange>(new CreateFieldWorksDataChange(data), options);

        await AddChange(JsonSerializer.Deserialize<IChange>(json, options)!);

        (await Stored(data))!.Type.Should().Be("SomethingNew");
    }

    [Fact]
    public void DeletingAnObjectRemovesItsOwnDataWhole()
    {
        var (gone, kept, objectId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var data = new FieldWorksData
        {
            ObjectId = objectId,
            Data = new() { ["Items"] = Json(new object[] { new { Id = gone, Name = "gone" }, new { Id = kept, Name = "kept" } }), ["One"] = Json(new { Id = gone }) }
        };

        data.RemoveReference(gone, DateTimeOffset.UtcNow);

        data.DeletedAt.Should().BeNull();
        data.Data.Should().NotContainKey("One");
        JsonElement.DeepEquals(data.Data["Items"], Json(new[] { new { Id = kept, Name = "kept" } })).Should().BeTrue(data.Data["Items"].GetRawText());

        data.RemoveReference(objectId, DateTimeOffset.UtcNow);
        data.DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public void DataCanBeReadWithoutARequiredReference()
    {
        var serializer = new FieldWorksDataSerializer();
        var data = serializer.Write(new FwMediaFile { Id = Guid.NewGuid(), FolderId = Guid.NewGuid() });
        data.Remove(nameof(FwMediaFile.FolderId)).Should().BeTrue();

        serializer.Read<FwMediaFile>(data).FolderId.Should().Be(Guid.Empty);
    }

    [Theory]
    [InlineData(CustomFieldDatePrecision.Before)]
    [InlineData(CustomFieldDatePrecision.Exact)]
    [InlineData(CustomFieldDatePrecision.Approximate)]
    [InlineData(CustomFieldDatePrecision.After)]
    public void ADateKeepsItsPrecision(CustomFieldDatePrecision precision)
    {
        var serializer = new FieldWorksDataSerializer();
        var id = CustomFieldId.FromName(CustomFieldEntityType.Entry, "Found", CustomFieldType.Date);
        var entry = new FwEntry { CustomFields = new CustomFields { [id] = new(new CustomFieldDate(1850, Precision: precision)) } };

        var read = serializer.Read<FwEntry>(serializer.Write(entry));

        read.CustomFields[id].Value.Should().Be(new CustomFieldDate(1850, Precision: precision));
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
