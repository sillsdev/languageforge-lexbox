using MiniLcm.Models;
using SIL.LCModel;
using SIL.LCModel.Application;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.LCModel.Infrastructure;

namespace FwDataMiniLcmBridge.Api;

/// <summary>
/// Reads the custom fields a FLEx project defines on entries, senses, examples and allomorphs, and their values. The
/// definitions are read once: only liblcm changes them. Who does that has to call <see cref="FwDataMiniLcmApi.ForgetCustomFields"/>.
/// </summary>
internal sealed class CustomFieldReader(FwDataMiniLcmApi api)
{
    private sealed record Field(int Flid, CellarPropertyType LcmType, CustomFieldDefinition Definition);

    private static readonly Dictionary<CustomFieldEntityType, int> LcmClasses = new()
    {
        [CustomFieldEntityType.Entry] = LexEntryTags.kClassId,
        [CustomFieldEntityType.Sense] = LexSenseTags.kClassId,
        [CustomFieldEntityType.ExampleSentence] = LexExampleSentenceTags.kClassId,
        [CustomFieldEntityType.Allomorph] = MoFormTags.kClassId,
    };

    private readonly Lazy<Dictionary<CustomFieldEntityType, List<Field>>> _fields = new(() =>
    {
        var mdc = api.Cache.ServiceLocator.GetInstance<IFwMetaDataCacheManaged>();
        return LcmClasses.ToDictionary(pair => pair.Key, pair => mdc
            .GetFields(pair.Value, false, (int)CellarPropertyTypeFilter.All)
            .Where(mdc.IsCustom)
            .Select(flid => ReadDefinition(mdc, pair.Key, flid))
            .ToList());
    });

    public IEnumerable<CustomFieldDefinition> Definitions => _fields.Value.Values.SelectMany(fields => fields.Select(f => f.Definition));

    public CustomFields Read(CustomFieldEntityType entityType, ICmObject obj)
    {
        var values = new CustomFields();
        foreach (var field in _fields.Value[entityType])
        {
            if (ReadValue(field, obj) is { } value) values[field.Definition.Id] = value;
        }
        return values;
    }

    private static Field ReadDefinition(IFwMetaDataCacheManaged mdc, CustomFieldEntityType entityType, int flid)
    {
        var lcmType = (CellarPropertyType)mdc.GetFieldType(flid);
        var type = lcmType switch
        {
            CellarPropertyType.String => CustomFieldType.SingleLineString,
            CellarPropertyType.MultiUnicode => CustomFieldType.SingleLineMultiString,
            CellarPropertyType.MultiString => CustomFieldType.SingleLineRichMultiString,
            CellarPropertyType.OwningAtomic => CustomFieldType.MultiLineText,
            CellarPropertyType.Integer => CustomFieldType.Number,
            CellarPropertyType.GenDate => CustomFieldType.Date,
            CellarPropertyType.ReferenceAtomic => CustomFieldType.SingleItemReference,
            CellarPropertyType.ReferenceCollection or CellarPropertyType.ReferenceSequence => CustomFieldType.MultiItemReference,
            _ => CustomFieldType.Unknown,
        };
        var name = mdc.GetFieldName(flid);
        var listId = mdc.GetFieldListRoot(flid);
        return new Field(flid, lcmType, new CustomFieldDefinition
        {
            Id = CustomFieldId.FromName(entityType, name, type),
            EntityType = entityType,
            Label = mdc.GetFieldLabel(flid) is { Length: > 0 } label ? label : name,
            Description = mdc.GetFieldHelp(flid) ?? "",
            WritingSystem = type is CustomFieldType.SingleLineString or CustomFieldType.SingleLineMultiString
                or CustomFieldType.SingleLineRichMultiString or CustomFieldType.MultiLineText
                ? (CustomFieldWritingSystem)Math.Max(0, -mdc.GetFieldWs(flid)) is var ws && Enum.IsDefined(ws) ? ws : CustomFieldWritingSystem.Unknown
                : null,
            ListId = listId == Guid.Empty ? null : listId,
        });
    }

    private CustomFieldValue? ReadValue(Field field, ICmObject obj)
    {
        var data = (ISilDataAccessManaged)api.Cache.DomainDataByFlid;
        switch (field.LcmType)
        {
            case CellarPropertyType.String:
                return api.ToRichString(data.get_StringProp(obj.Hvo, field.Flid)) is { } text ? new CustomFieldValue(text) : default(CustomFieldValue?);
            case CellarPropertyType.MultiUnicode:
                return api.FromLcmMultiString(data.get_MultiStringProp(obj.Hvo, field.Flid)) is { Values.Count: > 0 } multi ? new CustomFieldValue(multi) : default(CustomFieldValue?);
            case CellarPropertyType.MultiString:
                return api.FromLcmRichMultiString(data.get_MultiStringProp(obj.Hvo, field.Flid)) is { Count: > 0 } rich ? new CustomFieldValue(rich) : default(CustomFieldValue?);
            case CellarPropertyType.Integer:
                // FLEx stores 0 for a number never filled in
                return data.get_IntProp(obj.Hvo, field.Flid) is var number and not 0 ? new CustomFieldValue((decimal)number) : default(CustomFieldValue?);
            case CellarPropertyType.GenDate:
                return data.get_GenDateProp(obj.Hvo, field.Flid) is { IsEmpty: false } date
                    ? new CustomFieldValue(new CustomFieldDate(date.Year, date.Month, date.Day, (CustomFieldDatePrecision)date.Precision, !date.IsAD))
                    : default(CustomFieldValue?);
            case CellarPropertyType.ReferenceAtomic:
                return data.get_ObjectProp(obj.Hvo, field.Flid) is var hvo and not 0 ? new CustomFieldValue(GuidOf(hvo)) : default(CustomFieldValue?);
            case CellarPropertyType.ReferenceCollection:
            case CellarPropertyType.ReferenceSequence:
                return data.VecProp(obj.Hvo, field.Flid) is { Length: > 0 } hvos ? new CustomFieldValue(hvos.Select(GuidOf).ToArray()) : default(CustomFieldValue?);
            default:
                // MultiLineText: the definition says the field is there, but there's no value type for it yet
                return null;
        }
    }

    private Guid GuidOf(int hvo) => api.Cache.ServiceLocator.GetObject(hvo).Guid;
}
