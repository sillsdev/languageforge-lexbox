using System.Text.Json;
using LcmCrdt.Changes;
using Microsoft.EntityFrameworkCore;
using MiniLcm.Models.FieldWorks;
using MiniLcm.Models.Lcm;
using SIL.Harmony.Changes;

namespace LcmCrdt.Tests.Changes;

public class EditFieldsChangeTests(MiniLcmApiFixture fixture) : IClassFixture<MiniLcmApiFixture>
{
    private static readonly Guid A = new("a0000000-0000-0000-0000-000000000000");
    private static readonly Guid B = new("b0000000-0000-0000-0000-000000000000");
    private static readonly Guid C = new("c0000000-0000-0000-0000-000000000000");

    private static RichMultiString Texts(params (string Ws, string Text)[] texts)
    {
        var result = new RichMultiString();
        foreach (var (ws, text) in texts) result.Add(ws, new RichString(text, ws));
        return result;
    }

    private static SenseDetails Full() => new()
    {
        ParentSenseId = A,
        GrammaticalInfoId = B,
        UsageNote = Texts(("en", "polite"), ("fr", "poli")),
        Source = new RichString("a book", "en"),
        UsageTypeIds = [A, B],
        DialectLabels = [new(A, 1), new(B, 2), new(A, 3, 1)],
        LiftResidue = "<lift/>",
        CustomFields = new()
        {
            [CustomFieldId.FromName(CustomFieldEntityType.Sense, "Line", CustomFieldType.SingleLineString)] = new(new RichString("text", "en")),
            [CustomFieldId.FromName(CustomFieldEntityType.Sense, "Lines", CustomFieldType.SingleLineRichMultiString)] = new(Texts(("en", "one"), ("fr", "un"))),
            [CustomFieldId.FromName(CustomFieldEntityType.Sense, "Number", CustomFieldType.Number)] = new(3m),
            [CustomFieldId.FromName(CustomFieldEntityType.Sense, "Items", CustomFieldType.MultiItemReference)] = new([A, C]),
        },
    };

    private static SenseDetails? Apply(SenseDetails? current, params SenseDetails?[] edits)
    {
        // Each edit was made by someone who started from the full one
        var sense = new Sense { Details = current };
        foreach (var edit in edits)
        {
            if (FieldEdits.Diff(Full(), edit) is { } diff) FieldEdits.Apply(sense, Roundtrip(new() { [nameof(Sense.Details)] = diff }));
        }
        return sense.Details;
    }

    private static Dictionary<string, JsonElement> Roundtrip(Dictionary<string, JsonElement> fields) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(fields))!;

    private static string Json(SenseDetails? details) => JsonSerializer.Serialize(details);

    [Fact]
    public void TheSameGivesNoEdit()
    {
        FieldEdits.Diff(Full(), Full()).Should().BeNull();
    }

    [Fact]
    public void CreateGivesBackWhatWasDiffed()
    {
        Json(FieldEdits.Create<SenseDetails>(FieldEdits.Diff(null, Full()))).Should().Be(Json(Full()));
    }

    [Fact]
    public void EverythingCanBeRemoved()
    {
        Json(Apply(Full(), new SenseDetails())).Should().Be(Json(new SenseDetails()));
    }

    [Fact]
    public void EmptyFieldsAreNotStored()
    {
        Json(new SenseDetails { ParentSenseId = A }).Should().Be($$"""{"ParentSenseId":"{{A}}"}""");
    }

    [Fact]
    public void AnEditOnlyHasWhatChanged()
    {
        var after = Full() with { UsageNote = Texts(("en", "polite"), ("fr", "courtois")), UsageTypeIds = [B, C], GrammaticalInfoId = null };
        var edit = FieldEdits.Diff(Full(), after)!.Value;
        edit.EnumerateObject().Select(property => property.Name).Should().BeEquivalentTo("UsageNote", "UsageTypeIds", "GrammaticalInfoId");
        edit.GetProperty("UsageNote").EnumerateObject().Should().ContainSingle().Which.Name.Should().Be("fr");
        edit.GetProperty("UsageTypeIds").GetRawText().Should().Be($$"""{"Set":["{{C}}"],"Removed":["{{A}}"]}""");
        edit.GetProperty("GrammaticalInfoId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public void EditsOfDifferentPartsAreBothKept()
    {
        var number = CustomFieldId.FromName(CustomFieldEntityType.Sense, "Number", CustomFieldType.Number);
        var lines = CustomFieldId.FromName(CustomFieldEntityType.Sense, "Lines", CustomFieldType.SingleLineRichMultiString);
        var one = Full() with { UsageNote = Texts(("en", "rude"), ("fr", "poli")), UsageTypeIds = [A, B, C], Source = null, CustomFields = Full().CustomFields };
        one.CustomFields!.Remove(number);
        var other = Full() with { UsageNote = Texts(("en", "polite")), UsageTypeIds = [B], LiftResidue = "changed", CustomFields = Full().CustomFields };
        other.CustomFields![lines] = new(Texts(("en", "one"), ("fr", "une")));

        var result = Apply(Full(), one, other)!;

        result.UsageNote.Should().BeEquivalentTo(Texts(("en", "rude")));
        result.UsageTypeIds.Should().BeEquivalentTo([B, C]);
        result.Source.Should().BeNull();
        result.LiftResidue.Should().Be("changed");
        result.CustomFields.Should().NotContainKey(number);
        ((RichMultiString)result.CustomFields![lines].Value!)["fr"].GetPlainText().Should().Be("une");
    }

    [Fact]
    public void ApplyingDoesNotChangeAnotherCopy()
    {
        var details = Full();
        Apply(details, new SenseDetails());
        Json(details).Should().Be(Json(Full()));
    }

    [Fact]
    public async Task AFieldThatThisVersionDoesNotKnowIsIgnored()
    {
        var entry = await fixture.Api.CreateEntry(new Entry { LexemeForm = { { "en", "unknown" } }, Senses = [new Sense { Gloss = { { "en", "x" } } }] });
        var senseId = entry.Senses[0].Id;
        using var json = JsonDocument.Parse("""{"UsageNote":{"en":null},"FromTheFuture":{"a":1},"LiftResidue":"x"}""");
        await fixture.DataModel.AddChange(Guid.NewGuid(), new EditFieldsChange<Sense>(senseId, new()
        {
            [nameof(Sense.Details)] = json.RootElement.Clone(),
            ["AlsoFromTheFuture"] = json.RootElement.Clone(),
        }));
        (await fixture.DbContext.Senses.AsNoTracking().SingleAsync(sense => sense.Id == senseId)).Details!.LiftResidue.Should().Be("x");
    }

    [Fact]
    public async Task AnEditDoesNotBringBackDeletedGrammaticalInfo()
    {
        var entry = await fixture.Api.CreateEntry(new Entry { LexemeForm = { { "en", "deleted" } } });
        var info = new GrammaticalInfo { Id = Guid.NewGuid(), EntryId = entry.Id, Kind = FwGrammaticalInfoKind.Stem, Details = new() { PartOfSpeechId = A } };
        await fixture.DataModel.AddChange(Guid.NewGuid(), new CreateGrammaticalInfoChange(info));
        (await Stored()).Should().BeEquivalentTo(info);

        await fixture.DataModel.AddChange(Guid.NewGuid(), new DeleteChange<GrammaticalInfo>(info.Id));
        await fixture.DataModel.AddChange(Guid.NewGuid(), new EditFieldsChange<GrammaticalInfo>(info.Id,
            new() { [nameof(GrammaticalInfo.Details)] = FieldEdits.Diff(info.Details, new() { PartOfSpeechId = B })!.Value }));
        (await Stored()).Should().BeNull();

        // An undo in liblcm saves all of it again
        await fixture.DataModel.AddChange(Guid.NewGuid(), new CreateGrammaticalInfoChange(info));
        (await Stored()).Should().BeEquivalentTo(info);

        Task<GrammaticalInfo?> Stored() => fixture.DbContext.GrammaticalInfo.AsNoTracking().SingleOrDefaultAsync(i => i.Id == info.Id);
    }
}
