using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Serialization;
using MiniLcm.Models.FieldWorks;

namespace MiniLcm.Models.Lcm;

/// <summary>The field of the LCM class that a property holds. The property's type says what kind of field it is.</summary>
[AttributeUsage(AttributeTargets.Property)]
public class LcmFieldAttribute(string name) : Attribute
{
    public string Name => name;
}

/// <summary>
/// Fields of a FLEx object that FW Lite has no property for. Null means empty, so an empty text or list is never stored.
/// </summary>
public abstract record LcmDetails
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> ReferenceProperties = new();

    /// <summary>For changing properties of the copy. The values must not be changed themselves.</summary>
    public LcmDetails ShallowCopy() => this with { };

    /// <summary>Also copies the values.</summary>
    protected LcmDetails DeepCopy()
    {
        var copy = this with { };
        var properties = ReferenceProperties.GetOrAdd(GetType(), type =>
            [.. type.GetProperties().Where(p => p.CanWrite && !p.PropertyType.IsValueType && p.PropertyType != typeof(string))]);
        foreach (var property in properties)
        {
            if (property.GetValue(this) is { } value) property.SetValue(copy, CopyValue(value));
        }
        return copy;
    }

    private static object CopyValue(object value) => value switch
    {
        MultiString text => text.Copy(),
        RichMultiString text => text.Copy(),
        RichString text => text.Copy(),
        List<Guid> ids => new List<Guid>(ids),
        List<LcmReference> items => items.ConvertAll(item => item with { }),
        CustomFields fields => fields.Copy(),
        FwFeatureStructure features => features.Copy(),
        _ => throw new NotSupportedException($"{value.GetType().Name} can't be copied"),
    };
}

/// <summary>
/// What FLEx has of a sense (LexSense) that <see cref="Sense"/> has no property for. When FW Lite gets support for a field, it
/// moves to a property there. Only set in a project that liblcm opens straight from CRDT, see backend/FwLite/LcmStore/README.md.
/// </summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record SenseDetails : LcmDetails
{
    /// <summary>
    /// The sense this one is a subsense of. Null for a sense of the entry itself. <see cref="Sense.Order"/> is the place among
    /// all the senses of the entry.
    /// </summary>
    public Guid? ParentSenseId { get; init; }
    /// <summary>The <see cref="GrammaticalInfo"/>, which other senses of the entry can have too.</summary>
    [LcmField("MorphoSyntaxAnalysis")]
    public Guid? GrammaticalInfoId { get; init; }
    [LcmField("Exemplar")]
    public RichMultiString? Exemplar { get; init; }
    [LcmField("ScientificName")]
    public RichString? ScientificName { get; init; }
    [LcmField("Restrictions")]
    public RichMultiString? Restrictions { get; init; }
    [LcmField("EncyclopedicInfo")]
    public RichMultiString? EncyclopedicInfo { get; init; }
    [LcmField("UsageNote")]
    public RichMultiString? UsageNote { get; init; }
    [LcmField("GeneralNote")]
    public RichMultiString? GeneralNote { get; init; }
    [LcmField("AnthroNote")]
    public RichMultiString? AnthropologyNote { get; init; }
    [LcmField("DiscourseNote")]
    public RichMultiString? DiscourseNote { get; init; }
    [LcmField("GrammarNote")]
    public RichMultiString? GrammarNote { get; init; }
    [LcmField("PhonologyNote")]
    public RichMultiString? PhonologyNote { get; init; }
    [LcmField("SemanticsNote")]
    public RichMultiString? SemanticsNote { get; init; }
    [LcmField("SocioLinguisticsNote")]
    public RichMultiString? SociolinguisticsNote { get; init; }
    [LcmField("Bibliography")]
    public RichMultiString? Bibliography { get; init; }
    [LcmField("Source")]
    public RichString? Source { get; init; }
    [LcmField("UsageTypes")]
    public List<Guid>? UsageTypeIds { get; init; }
    [LcmField("DialectLabels")]
    public List<LcmReference>? DialectLabels { get; init; }
    [LcmField("DomainTypes")]
    public List<Guid>? DomainTypeIds { get; init; }
    [LcmField("SenseType")]
    public Guid? SenseTypeId { get; init; }
    [LcmField("Status")]
    public Guid? StatusId { get; init; }
    [LcmField("AnthroCodes")]
    public List<Guid>? AnthropologyCodeIds { get; init; }
    [LcmField("ThesaurusItems")]
    public List<Guid>? ThesaurusItemIds { get; init; }
    [LcmField("Appendixes")]
    public List<Guid>? AppendixIds { get; init; }
    /// <summary>The publications that leave this sense out.</summary>
    [LcmField("DoNotPublishIn")]
    public List<Guid>? DoNotPublishInIds { get; init; }
    [LcmField("ImportResidue")]
    public RichString? ImportResidue { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
    public CustomFields? CustomFields { get; init; }

    public SenseDetails Copy() => (SenseDetails)DeepCopy();
}

/// <summary>
/// The fields of a <see cref="GrammaticalInfo"/>. Which ones it can have depends on <see cref="GrammaticalInfo.Kind"/>.
/// </summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record GrammaticalInfoDetails : LcmDetails
{
    /// <summary>The category of anything but a derivational affix.</summary>
    [LcmField("PartOfSpeech")]
    public Guid? PartOfSpeechId { get; init; }
    /// <summary>The category a derivational affix attaches to.</summary>
    [LcmField("FromPartOfSpeech")]
    public Guid? FromPartOfSpeechId { get; init; }
    /// <summary>The category a derivational affix makes.</summary>
    [LcmField("ToPartOfSpeech")]
    public Guid? ToPartOfSpeechId { get; init; }
    /// <summary>The categories a clitic attaches to.</summary>
    [LcmField("FromPartsOfSpeech")]
    public List<Guid>? FromPartOfSpeechIds { get; init; }
    [LcmField("Slots")]
    public List<Guid>? SlotIds { get; init; }
    /// <summary>Always changed as a whole, because FLEx looks at the features together.</summary>
    [LcmField("MsFeatures")]
    public FwFeatureStructure? Features { get; init; }
    [LcmField("InflFeats")]
    public FwFeatureStructure? InflectionFeatures { get; init; }
    [LcmField("FromMsFeatures")]
    public FwFeatureStructure? FromFeatures { get; init; }
    [LcmField("ToMsFeatures")]
    public FwFeatureStructure? ToFeatures { get; init; }
    [LcmField("InflectionClass")]
    public Guid? InflectionClassId { get; init; }
    [LcmField("FromInflectionClass")]
    public Guid? FromInflectionClassId { get; init; }
    [LcmField("ToInflectionClass")]
    public Guid? ToInflectionClassId { get; init; }
    [LcmField("FromStemName")]
    public Guid? FromStemNameId { get; init; }
    [LcmField("Stratum")]
    public Guid? StratumId { get; init; }
    [LcmField("AffixCategory")]
    public Guid? AffixCategoryId { get; init; }
    /// <summary>FLEx calls these exception features.</summary>
    [LcmField("ProdRestrict")]
    public List<Guid>? ExceptionFeatureIds { get; init; }
    [LcmField("FromProdRestrict")]
    public List<Guid>? FromExceptionFeatureIds { get; init; }
    [LcmField("ToProdRestrict")]
    public List<Guid>? ToExceptionFeatureIds { get; init; }
    [LcmField("Components")]
    public List<LcmReference>? Components { get; init; }
    [LcmField("GlossBundle")]
    public List<LcmReference>? GlossBundle { get; init; }
    [LcmField("GlossString")]
    public string? GlossString { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }

    public GrammaticalInfoDetails Copy() => (GrammaticalInfoDetails)DeepCopy();
}
