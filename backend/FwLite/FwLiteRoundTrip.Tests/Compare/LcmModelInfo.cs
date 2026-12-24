using SIL.LCModel;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Infrastructure;

namespace FwLiteRoundTrip.Tests.Compare;

/// <summary>
/// The slice of the LCM metadata cache the comparer needs: class inheritance (so a blacklist entry on
/// CmPossibility covers PartOfSpeech) and field types (owning vs reference, sequence vs collection).
/// Plain data so comparer tests can build one by hand.
/// </summary>
public sealed class LcmModelInfo
{
    /// <summary>Custom fields are keyed with this prefix, matching how the comparer names <c>&lt;Custom name="X"&gt;</c>.</summary>
    public const string CustomPrefix = "custom:";

    private readonly Dictionary<string, string?> _baseClass;
    private readonly Dictionary<string, Dictionary<string, CellarPropertyType>> _fields;

    public LcmModelInfo(Dictionary<string, string?> baseClass, Dictionary<string, Dictionary<string, CellarPropertyType>> fields)
    {
        _baseClass = baseClass;
        _fields = fields;
    }

    /// <summary>The class itself, then each base class up to CmObject.</summary>
    public IEnumerable<string> Ancestry(string className)
    {
        string? current = className;
        while (current is not null)
        {
            yield return current;
            current = _baseClass.GetValueOrDefault(current);
        }
    }

    public CellarPropertyType? FieldType(string className, string fieldName)
    {
        foreach (var cls in Ancestry(className))
        {
            if (_fields.TryGetValue(cls, out var fields) && fields.TryGetValue(fieldName, out var type)) return type;
        }
        return null;
    }

    public static LcmModelInfo FromCache(LcmCache cache)
    {
        var mdc = cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>();
        var baseClass = new Dictionary<string, string?>();
        var fields = new Dictionary<string, Dictionary<string, CellarPropertyType>>();
        foreach (var clid in mdc.GetClassIds())
        {
            var name = mdc.GetClassName(clid);
            baseClass[name] = name == "CmObject" ? null : mdc.GetBaseClsName(clid); // throws for CmObject
            var own = new Dictionary<string, CellarPropertyType>();
            foreach (var flid in mdc.GetFields(clid, false, (int)CellarPropertyTypeFilter.All))
            {
                if (mdc.get_IsVirtual(flid)) continue;
                var fieldName = mdc.GetFieldName(flid);
                if (mdc.IsCustom(flid)) fieldName = CustomPrefix + fieldName;
                own[fieldName] = (CellarPropertyType)mdc.GetFieldType(flid);
            }
            fields[name] = own;
        }
        return new LcmModelInfo(baseClass, fields);
    }
}
