using System.Text.Json.Serialization;
using MiniLcm.Models.Lcm;
using SIL.Harmony;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;

namespace LcmCrdt.Changes;

/// <summary>Creates or changes the project's <see cref="LcmProjectInfo"/>.</summary>
public class SaveLcmProjectInfoChange : Change<LcmProjectInfo>, ISelfNamedType<SaveLcmProjectInfoChange>
{
    public SaveLcmProjectInfoChange() : base(LcmProjectInfo.ProjectInfoId)
    {
    }

    [JsonConstructor]
    private SaveLcmProjectInfoChange(Guid entityId) : base(entityId)
    {
    }

    /// <summary>The highest one wins: a project never goes back to an older model.</summary>
    public int ModelVersion { get; set; }

    /// <summary>By <see cref="LcmCustomField.Key"/>, only those that changed. Null deletes the field.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, LcmCustomField?>? CustomFields { get; set; }

    public override async ValueTask<LcmProjectInfo> NewEntity(Commit commit, IChangeContext context)
    {
        var entity = new LcmProjectInfo { Id = EntityId };
        await ApplyChange(entity, context);
        return entity;
    }

    public override ValueTask ApplyChange(LcmProjectInfo entity, IChangeContext context)
    {
        entity.ModelVersion = Math.Max(entity.ModelVersion, ModelVersion);
        foreach (var (key, field) in CustomFields ?? [])
        {
            if (field is null) entity.CustomFields.Remove(key);
            else entity.CustomFields[key] = field;
        }
        return ValueTask.CompletedTask;
    }
}
