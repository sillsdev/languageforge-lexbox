namespace MiniLcm.Models.Lcm;

/// <summary>The definition of a custom field, with the meanings liblcm gives to them.</summary>
public record LcmCustomField(
    string ClassName,
    string Name,
    string? Label,
    string Type,
    int DestinationClass,
    int WritingSystemSelector,
    string? HelpString,
    Guid ListRoot)
{
    /// <summary>What identifies it in <see cref="LcmProjectInfo.CustomFields"/>.</summary>
    public static string Key(string className, string name) => $"{className}/{name}";
}

/// <summary>What liblcm needs to know to read the project's <see cref="LcmObject"/>s. There is one in a project.</summary>
public class LcmProjectInfo : IObjectWithId<LcmProjectInfo>
{
    public static readonly Guid ProjectInfoId = new("c2f7a2f4-6f0a-4a55-9b0b-6f7f2a0b8d11");

    public Guid Id { get; set; }
    /// <summary>The version of the LCM model the objects are in.</summary>
    public int ModelVersion { get; set; }
    public Dictionary<string, LcmCustomField> CustomFields { get; set; } = [];
    public DateTimeOffset? DeletedAt { get; set; }

    public Guid[] GetReferences() => [];

    public void RemoveReference(Guid id, DateTimeOffset time)
    {
    }

    public LcmProjectInfo Copy()
    {
        return new LcmProjectInfo
        {
            Id = Id,
            ModelVersion = ModelVersion,
            CustomFields = CustomFields.ToDictionary(field => field.Key, field => field.Value with { }),
            DeletedAt = DeletedAt,
        };
    }
}
