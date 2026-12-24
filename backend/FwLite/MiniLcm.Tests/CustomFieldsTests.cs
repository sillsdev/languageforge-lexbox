using System.Text.Json;
using MiniLcm.Models;

namespace MiniLcm.Tests;

public class CustomFieldsTests
{
    private static CustomFieldId Field(CustomFieldType type, string name = "My_field") =>
        CustomFieldId.FromName(CustomFieldEntityType.Entry, name, type);

    public static TheoryData<CustomFieldType, CustomFieldValue> Values => new()
    {
        { CustomFieldType.SingleLineString, new RichString("plain", "en") },
        // looks like an item reference in JSON
        { CustomFieldType.SingleLineString, new RichString("9f0d6d5c-7d5b-4a55-8d8f-2f7c1c1f0a11", "en") },
        { CustomFieldType.SingleLineMultiString, new MultiString { ["en"] = "one", ["fr"] = "un" } },
        { CustomFieldType.SingleLineRichMultiString, new RichMultiString { ["en"] = new RichString("one", "en") } },
        { CustomFieldType.Number, 42m },
        { CustomFieldType.Date, new CustomFieldDate(1850, Precision: CustomFieldDatePrecision.Before) },
        { CustomFieldType.SingleItemReference, new Guid("9f0d6d5c-7d5b-4a55-8d8f-2f7c1c1f0a11") },
        { CustomFieldType.MultiItemReference, new[] { new Guid("9f0d6d5c-7d5b-4a55-8d8f-2f7c1c1f0a11") } },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void ValuesKeepTheirTypeThroughJson(CustomFieldType type, CustomFieldValue value)
    {
        var id = Field(type);

        var json = JsonSerializer.Serialize(new CustomFields { [id] = value });
        var read = JsonSerializer.Deserialize<CustomFields>(json)!;

        json.Should().Contain($"\"My_field_{id.Id}_{type}\"");
        read.Should().ContainKey(id);
        read[id].Value.Should().BeOfType(value.Value!.GetType());
        read[id].Value.Should().BeEquivalentTo(value.Value);
    }

    [Fact]
    public void IdRoundTripsThroughItsString()
    {
        var id = Field(CustomFieldType.Date, "a_b c_");

        var parsed = CustomFieldId.Parse(id.ToString());

        parsed.Id.Should().Be(id.Id);
        parsed.Name.Should().Be("a_b c_");
        parsed.Type.Should().Be(CustomFieldType.Date);
    }

    [Fact]
    public void OnlyTheGuidCountsForEquality()
    {
        var id = Field(CustomFieldType.Number);

        (id with { Name = "renamed", Type = CustomFieldType.Date }).Should().Be(id);
    }

    [Fact]
    public void TheSameNameOnAnotherEntityTypeIsAnotherField()
    {
        CustomFieldId.FromName(CustomFieldEntityType.Sense, "Note", CustomFieldType.Number)
            .Should().NotBe(CustomFieldId.FromName(CustomFieldEntityType.Entry, "Note", CustomFieldType.Number));
    }

    [Theory]
    [InlineData("")]
    [InlineData("name")]
    [InlineData("name_Number")]
    [InlineData("name_not-a-guid_Number")]
    public void RejectsStringsThatAreNotIds(string value)
    {
        CustomFieldId.TryParse(value, out _).Should().BeFalse();
    }
}
