using System.Text.Json;
using System.Text.Json.Serialization;
using SIL.Harmony.Changes;
using SIL.Harmony.Core;
using SIL.Harmony.Entities;
using SystemTextJsonPatch;
using SystemTextJsonPatch.Internal;
using SystemTextJsonPatch.Operations;

namespace LcmCrdt.Changes;

public class JsonPatchChange<T> : EditChange<T>, IPolyType where T : class
{
    public static string TypeName => "jsonPatch:" + typeof(T).Name;

    public JsonPatchChange(Guid entityId, JsonPatchDocument<T> patchDocument) : base(entityId)
    {
        PatchDocument = patchDocument;
        JsonPatchValidator.ValidatePatchDocument(PatchDocument);
    }

    // Doesn't validate: a stored change must stay readable, or one bad path blocks sync.
    [JsonConstructor]
    protected JsonPatchChange(Guid entityId) : base(entityId)
    {
    }

    public JsonPatchDocument<T> PatchDocument { get; init; } = new();

    public override ValueTask ApplyChange(T entity, IChangeContext context)
    {
        PatchDocument.ApplyTo(entity);
        return ValueTask.CompletedTask;
    }
}

internal static class JsonPatchValidator
{

    /// <summary>
    /// prevents the use of indexes in the path, as this will cause major problems with CRDTs.
    /// </summary>
    public static void ValidatePatchDocument(IJsonPatchDocument patchDocument)
    {
        foreach (var operation in patchDocument.GetOperations())
        {
            var path = new ParsedPath(operation.Path);
            // "-" is the last item, whichever that is on each client.
            // int.TryParse is how the patch library recognizes an index, so this also catches signed ones like "-0".
            // A key that only ends in a digit is fine, e.g. the writing system in /LexemeForm/es-419.
            if (operation.OperationType == OperationType.Remove && (path.LastSegment == "-" || path.Segments.Any(s => int.TryParse(s, out _))))
            {
                throw new NotSupportedException("remove at index not supported, op " + JsonSerializer.Serialize(operation));
            }

            // we want to make sure that the path is not an index, as a shortcut we just check the first character is not a digit, because it's invalid for fields to start with a digit.
            //however this could be overriden with a json path name
            if (path.Segments.Any(s => char.IsDigit(s[0])))
            {
                throw new NotSupportedException($"no path operation can be made with an index, path: {operation.Path}");
            }
        }
    }
}
