using System.Text.Json.Serialization;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;
using SystemTextJsonPatch;

namespace LcmCrdt.Changes.ExampleSentences;

public class UpdateTranslationChange : EditChange<ExampleSentence>, ISelfNamedType<UpdateTranslationChange>
{
    public UpdateTranslationChange(Guid entityId, Guid translationId, JsonPatchDocument<Translation> patch) : base(entityId)
    {
        TranslationId = translationId;
        JsonPatchValidator.ValidatePatchDocument(patch);
        Patch = patch;
    }

    [JsonConstructor]
    private UpdateTranslationChange(Guid entityId) : base(entityId)
    {
    }

    public Guid TranslationId { get; init; }
    public JsonPatchDocument<Translation> Patch { get; init; } = new();

    public override ValueTask ApplyChange(ExampleSentence entity, IChangeContext context)
    {
        var translation = entity.Translations.FirstOrDefault(t => t.Id == TranslationId);
        if (translation == null && TranslationId == entity.DefaultFirstTranslationId)
        {
            translation = entity.Translations.FirstOrDefault(t => Translation.IsMissingTranslationId(t.Id));
        }
        if (translation == null) return ValueTask.CompletedTask;
        Patch.ApplyTo(translation);
        return ValueTask.CompletedTask;
    }
}
