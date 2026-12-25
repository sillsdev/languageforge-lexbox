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
    /// <summary>For a Guid that isn't a reference to an object.</summary>
    public bool IsValue { get; init; }
}

/// <summary>A field that FW Lite has too. The property is only used when FW Lite's value isn't the same.</summary>
[AttributeUsage(AttributeTargets.Property)]
public class InFwLiteAttribute : Attribute;

/// <summary>The LCM class with the custom fields that the <see cref="CustomFields"/> property holds.</summary>
[AttributeUsage(AttributeTargets.Class)]
public class LcmCustomFieldsAttribute(string className, CustomFieldEntityType entityType) : Attribute
{
    public string ClassName => className;
    public CustomFieldEntityType EntityType => entityType;
}

/// <summary>
/// The fields of a FLEx object. Null means empty, so an empty text, an empty list, a zero and a false are never stored. For a
/// field that FW Lite has too (<see cref="InFwLiteAttribute"/>), null means that FW Lite's value is the one.
/// </summary>
public abstract record LcmDetails
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> ReferenceProperties = new();

    /// <summary>
    /// The properties of fields that are empty in FLEx, although FW Lite has a value. Everything FW Lite has goes to FLEx when
    /// liblcm opens the project, so this is only for what can't.
    /// </summary>
    public List<string>? EmptyFields { get; init; }

    /// <summary>For changing properties of the copy. The values must not be changed themselves.</summary>
    public LcmDetails ShallowCopy() => this with { };

    /// <summary>Also copies the values.</summary>
    public LcmDetails DeepCopy()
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
        List<string> names => new List<string>(names),
        CustomFieldDate date => date with { },
        List<LcmReference> items => items.ConvertAll(item => item with { }),
        List<DomainQuestion> questions => questions.ConvertAll(question => question.Copy()),
        List<ExtendedNoteTranslation> translations => translations.ConvertAll(translation => translation.Copy()),
        CustomFields fields => fields.Copy(),
        FwFeatureStructure features => features.Copy(),
        _ => throw new NotSupportedException($"{value.GetType().Name} can't be copied"),
    };
}

/// <summary>
/// What FLEx has of a sense (LexSense). Null in a project that liblcm doesn't open straight from CRDT, and for a sense that liblcm doesn't have
/// yet. See backend/FwLite/LcmStore/README.md.
/// </summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
[LcmCustomFields("LexSense", CustomFieldEntityType.Sense)]
public record SenseDetails : LcmDetails
{
    /// <summary>
    /// The sense this one is a subsense of. Null for a sense of the entry itself. <see cref="Sense.Order"/> is the place among
    /// all the senses of the entry.
    /// </summary>
    public Guid? ParentSenseId { get; init; }
    [InFwLite, LcmField("Gloss")]
    public MultiString? Gloss { get; init; }
    [InFwLite, LcmField("Definition")]
    public RichMultiString? Definition { get; init; }
    [InFwLite, LcmField("SemanticDomains")]
    public List<Guid>? SemanticDomainIds { get; init; }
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
}

/// <summary>
/// The fields of a <see cref="GrammaticalInfo"/>. Which ones it can have depends on its class.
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
}

/// <summary>
/// What FLEx has of an entry (LexEntry). Null in a project that liblcm doesn't open straight from CRDT, and for an entry that
/// liblcm doesn't have yet. Its forms, etymologies and so on are entities of their own.
/// </summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
[LcmCustomFields("LexEntry", CustomFieldEntityType.Entry)]
public record EntryDetails : LcmDetails
{
    [InFwLite, LcmField("CitationForm")]
    public MultiString? CitationForm { get; init; }
    [InFwLite, LcmField("LiteralMeaning")]
    public RichMultiString? LiteralMeaning { get; init; }
    [InFwLite, LcmField("Comment")]
    public RichMultiString? Note { get; init; }
    [InFwLite, LcmField("HomographNumber")]
    public int? HomographNumber { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateCreated")]
    public DateTime? DateCreated { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateModified")]
    public DateTime? DateModified { get; init; }
    [LcmField("SummaryDefinition")]
    public RichMultiString? SummaryDefinition { get; init; }
    [LcmField("Restrictions")]
    public RichMultiString? Restrictions { get; init; }
    [LcmField("Bibliography")]
    public RichMultiString? Bibliography { get; init; }
    [LcmField("MainEntriesOrSenses")]
    public List<LcmReference>? MainEntriesOrSenses { get; init; }
    [LcmField("DialectLabels")]
    public List<LcmReference>? DialectLabels { get; init; }
    [LcmField("DoNotUseForParsing")]
    public bool? DoNotUseForParsing { get; init; }
    [LcmField("DoNotShowMainEntryIn")]
    public List<Guid>? DoNotShowMainEntryInIds { get; init; }
    /// <summary>The publications that leave this entry out, so all but the ones in <see cref="Entry.PublishIn"/>.</summary>
    [LcmField("DoNotPublishIn")]
    public List<Guid>? DoNotPublishInIds { get; init; }
    [LcmField("ImportResidue")]
    public RichString? ImportResidue { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
    public CustomFields? CustomFields { get; init; }
}

/// <summary>What FLEx has of an <see cref="ExampleSentence"/> (LexExampleSentence). Null like <see cref="Sense.Details"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
[LcmCustomFields("LexExampleSentence", CustomFieldEntityType.ExampleSentence)]
public record ExampleSentenceDetails : LcmDetails
{
    [InFwLite, LcmField("Example")]
    public RichMultiString? Sentence { get; init; }
    [InFwLite, LcmField("Reference")]
    public RichString? Reference { get; init; }
    /// <summary>The publications that leave this out.</summary>
    [LcmField("DoNotPublishIn")]
    public List<Guid>? DoNotPublishInIds { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
    public CustomFields? CustomFields { get; init; }
}

/// <summary>What FLEx has of a <see cref="Translation"/> of an example (CmTranslation). Null like <see cref="Sense.Details"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record TranslationDetails : LcmDetails
{
    [InFwLite, LcmField("Translation")]
    public RichMultiString? Text { get; init; }
    [LcmField("Type")]
    public Guid? TypeId { get; init; }
    [LcmField("Status")]
    public MultiString? Status { get; init; }
}

/// <summary>What FLEx has of a <see cref="Picture"/> (CmPicture). Null like <see cref="Sense.Details"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record PictureDetails : LcmDetails
{
    [InFwLite, LcmField("Caption")]
    public RichMultiString? Caption { get; init; }
    /// <summary>The <see cref="LinkedFile"/>. <see cref="Picture.MediaUri"/> repeats it for FW Lite.</summary>
    [LcmField("PictureFile")]
    public Guid? FileId { get; init; }
    [LcmField("Description")]
    public RichMultiString? Description { get; init; }
    [LcmField("LayoutPos")]
    public int? LayoutPosition { get; init; }
    [LcmField("ScaleFactor")]
    public int? ScaleFactor { get; init; }
    [LcmField("LocationRangeType")]
    public int? LocationRangeType { get; init; }
    [LcmField("LocationMin")]
    public int? LocationMin { get; init; }
    [LcmField("LocationMax")]
    public int? LocationMax { get; init; }
    /// <summary>The publications that leave this out.</summary>
    [LcmField("DoNotPublishIn")]
    public List<Guid>? DoNotPublishInIds { get; init; }
}

/// <summary>The fields of an <see cref="Allomorph"/>. Which ones it can have depends on its class.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
[LcmCustomFields("MoForm", CustomFieldEntityType.Allomorph)]
public record AllomorphDetails : LcmDetails
{
    [InFwLite, LcmField("Form")]
    public MultiString? Form { get; init; }
    [LcmField("MorphType")]
    public Guid? MorphTypeId { get; init; }
    [LcmField("IsAbstract")]
    public bool? IsAbstract { get; init; }
    [LcmField("PhoneEnv")]
    public List<Guid>? EnvironmentIds { get; init; }
    [LcmField("StemName")]
    public Guid? StemNameId { get; init; }
    [LcmField("InflectionClasses")]
    public List<Guid>? InflectionClassIds { get; init; }
    [LcmField("MsEnvFeatures")]
    public FwFeatureStructure? EnvironmentFeatures { get; init; }
    [LcmField("MsEnvPartOfSpeech")]
    public Guid? EnvironmentPartOfSpeechId { get; init; }
    [LcmField("Position")]
    public List<LcmReference>? Position { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
    public CustomFields? CustomFields { get; init; }
}

/// <summary>The fields of an <see cref="EntryReference"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record EntryReferenceDetails : LcmDetails
{
    /// <summary>What it is: 0 for a variant, 1 for a complex form.</summary>
    [LcmField("RefType")]
    public int? RefType { get; init; }
    /// <summary>Entries and senses.</summary>
    [LcmField("ComponentLexemes")]
    public List<LcmReference>? Components { get; init; }
    /// <summary>Those the complex form is shown under.</summary>
    [LcmField("PrimaryLexemes")]
    public List<LcmReference>? PrimaryComponents { get; init; }
    [LcmField("ShowComplexFormsIn")]
    public List<LcmReference>? ShowComplexFormsIn { get; init; }
    [LcmField("ComplexEntryTypes")]
    public List<LcmReference>? ComplexFormTypes { get; init; }
    [LcmField("VariantEntryTypes")]
    public List<LcmReference>? VariantTypes { get; init; }
    [LcmField("HideMinorEntry")]
    public int? HideMinorEntry { get; init; }
    [LcmField("Summary")]
    public RichMultiString? Summary { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
}

/// <summary>The fields of an <see cref="Etymology"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record EtymologyDetails : LcmDetails
{
    [LcmField("Language")]
    public List<LcmReference>? Languages { get; init; }
    [LcmField("Form")]
    public RichMultiString? Form { get; init; }
    [LcmField("Gloss")]
    public RichMultiString? Gloss { get; init; }
    [LcmField("PrecComment")]
    public RichMultiString? PrecedingComment { get; init; }
    [LcmField("Comment")]
    public RichMultiString? Comment { get; init; }
    [LcmField("Note")]
    public RichMultiString? Note { get; init; }
    [LcmField("Bibliography")]
    public RichMultiString? Bibliography { get; init; }
    [LcmField("LanguageNotes")]
    public RichMultiString? LanguageNotes { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
}

/// <summary>The fields of a <see cref="Pronunciation"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record PronunciationDetails : LcmDetails
{
    [LcmField("Form")]
    public MultiString? Form { get; init; }
    [LcmField("Location")]
    public Guid? LocationId { get; init; }
    [LcmField("CVPattern")]
    public RichString? CvPattern { get; init; }
    [LcmField("Tone")]
    public RichString? Tone { get; init; }
    /// <summary>The publications that leave this out.</summary>
    [LcmField("DoNotPublishIn")]
    public List<Guid>? DoNotPublishInIds { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
}

/// <summary>The fields of a <see cref="PronunciationMedia"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record PronunciationMediaDetails : LcmDetails
{
    [LcmField("Label")]
    public RichMultiString? Label { get; init; }
    [LcmField("MediaFile")]
    public Guid? FileId { get; init; }
}

/// <summary>The fields of an <see cref="ExtendedNote"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record ExtendedNoteDetails : LcmDetails
{
    [LcmField("ExtendedNoteType")]
    public Guid? TypeId { get; init; }
    [LcmField("Discussion")]
    public RichMultiString? Discussion { get; init; }
}

/// <summary>The fields of an <see cref="ExtendedNoteExample"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
[LcmCustomFields("LexExampleSentence", CustomFieldEntityType.ExampleSentence)]
public record ExtendedNoteExampleDetails : LcmDetails
{
    [LcmField("Example")]
    public RichMultiString? Sentence { get; init; }
    [LcmField("Reference")]
    public RichString? Reference { get; init; }
    /// <summary>Always changed as a whole.</summary>
    [LcmField("Translations")]
    public List<ExtendedNoteTranslation>? Translations { get; init; }
    /// <summary>The publications that leave this out.</summary>
    [LcmField("DoNotPublishIn")]
    public List<Guid>? DoNotPublishInIds { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
    public CustomFields? CustomFields { get; init; }
}

/// <summary>The fields of a <see cref="ListItem"/>. Which ones it can have depends on its class.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record ListItemDetails : LcmDetails
{
    [InFwLite, LcmField("Name")]
    public MultiString? Name { get; init; }
    [InFwLite, LcmField("Abbreviation")]
    public MultiString? Abbreviation { get; init; }
    [InFwLite, LcmField("Description")]
    public RichMultiString? Description { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateCreated")]
    public DateTime? DateCreated { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateModified")]
    public DateTime? DateModified { get; init; }
    [LcmField("SortSpec")]
    public int? SortSpec { get; init; }
    [LcmField("Restrictions")]
    public List<Guid>? RestrictionIds { get; init; }
    [LcmField("Confidence")]
    public Guid? ConfidenceId { get; init; }
    [LcmField("Status")]
    public Guid? StatusId { get; init; }
    [LcmField("Researchers")]
    public List<Guid>? ResearcherIds { get; init; }
    [LcmField("HelpId")]
    public string? HelpId { get; init; }
    [LcmField("ForeColor")]
    public int? ForeColor { get; init; }
    [LcmField("BackColor")]
    public int? BackColor { get; init; }
    [LcmField("UnderColor")]
    public int? UnderColor { get; init; }
    [LcmField("UnderStyle")]
    public int? UnderStyle { get; init; }
    [LcmField("Hidden")]
    public bool? IsHidden { get; init; }
    [LcmField("IsProtected")]
    public bool? IsProtected { get; init; }
    [InFwLite, LcmField("OcmCodes")]
    public string? OcmCodes { get; init; }
    [InFwLite, LcmField("LouwNidaCodes")]
    public string? LouwNidaCodes { get; init; }
    [LcmField("OcmRefs")]
    public List<Guid>? OcmReferenceIds { get; init; }
    [LcmField("RelatedDomains")]
    public List<Guid>? RelatedDomainIds { get; init; }
    /// <summary>Of a semantic domain. Always changed as a whole.</summary>
    [LcmField("Questions")]
    public List<DomainQuestion>? Questions { get; init; }
    /// <summary>Of a person or a location.</summary>
    [LcmField("Alias")]
    public MultiString? Alias { get; init; }
    [LcmField("Gender")]
    public int? Gender { get; init; }
    [LcmField("DateOfBirth")]
    public CustomFieldDate? DateOfBirth { get; init; }
    [LcmField("DateOfDeath")]
    public CustomFieldDate? DateOfDeath { get; init; }
    [LcmField("PlaceOfBirth")]
    public Guid? PlaceOfBirthId { get; init; }
    [LcmField("PlacesOfResidence")]
    public List<Guid>? PlaceOfResidenceIds { get; init; }
    [LcmField("Education")]
    public Guid? EducationId { get; init; }
    [LcmField("Positions")]
    public List<Guid>? PositionIds { get; init; }
    [LcmField("IsResearcher")]
    public bool? IsResearcher { get; init; }
    /// <summary>Of a type of entry or of lexical relation, seen from the other side.</summary>
    [LcmField("ReverseName")]
    public MultiString? ReverseName { get; init; }
    [LcmField("ReverseAbbreviation")]
    public MultiString? ReverseAbbreviation { get; init; }
    /// <summary>The same for a type of entry, where the LCM model has another name for it.</summary>
    [LcmField("ReverseAbbr")]
    public MultiString? EntryTypeReverseAbbreviation { get; init; }
    /// <summary>Of an irregularly inflected variant, as the ones below.</summary>
    [LcmField("GlossPrepend")]
    public MultiString? GlossPrepend { get; init; }
    [LcmField("GlossAppend")]
    public MultiString? GlossAppend { get; init; }
    [LcmField("InflFeats")]
    public FwFeatureStructure? InflectionFeatures { get; init; }
    [LcmField("Slots")]
    public List<Guid>? SlotIds { get; init; }
    /// <summary>Of a type of lexical relation: whether it is a pair, a tree and so on.</summary>
    [LcmField("MappingType")]
    public int? MappingType { get; init; }
    [InFwLite, LcmField("Prefix")]
    public string? Prefix { get; init; }
    [InFwLite, LcmField("Postfix")]
    public string? Postfix { get; init; }
    [InFwLite, LcmField("SecondaryOrder")]
    public int? SecondaryOrder { get; init; }
}

/// <summary>The fields of an <see cref="ItemList"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record ItemListDetails : LcmDetails
{
    [LcmField("Name")]
    public MultiString? Name { get; init; }
    [LcmField("Abbreviation")]
    public MultiString? Abbreviation { get; init; }
    [LcmField("Description")]
    public RichMultiString? Description { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateCreated")]
    public DateTime? DateCreated { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateModified")]
    public DateTime? DateModified { get; init; }
    [LcmField("Depth")]
    public int? Depth { get; init; }
    [LcmField("PreventChoiceAboveLevel")]
    public int? PreventChoiceAboveLevel { get; init; }
    [LcmField("IsSorted")]
    public bool? IsSorted { get; init; }
    [LcmField("IsClosed")]
    public bool? IsClosed { get; init; }
    [LcmField("PreventDuplicates")]
    public bool? PreventDuplicates { get; init; }
    [LcmField("PreventNodeChoices")]
    public bool? PreventNodeChoices { get; init; }
    [LcmField("HelpFile")]
    public string? HelpFile { get; init; }
    [LcmField("UseExtendedFields")]
    public bool? UseExtendedFields { get; init; }
    [LcmField("DisplayOption")]
    public int? DisplayOption { get; init; }
    [LcmField("ItemClsid")]
    public int? ItemClassId { get; init; }
    [LcmField("IsVernacular")]
    public bool? IsVernacular { get; init; }
    [LcmField("WritingSystem")]
    public string? WritingSystem { get; init; }
    [LcmField("WsSelector")]
    public int? WritingSystemSelector { get; init; }
    [LcmField("ListVersion", IsValue = true)]
    public Guid? ListVersion { get; init; }
}

/// <summary>The fields of a <see cref="LexicalRelation"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record LexicalRelationDetails : LcmDetails
{
    /// <summary>Entries and senses.</summary>
    [LcmField("Targets")]
    public List<LcmReference>? Members { get; init; }
    [LcmField("Name")]
    public MultiString? Name { get; init; }
    [LcmField("Comment")]
    public RichMultiString? Comment { get; init; }
    [LcmField("LiftResidue")]
    public string? LiftResidue { get; init; }
}

/// <summary>The fields of a <see cref="ReversalIndex"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record ReversalIndexDetails : LcmDetails
{
    [LcmField("WritingSystem")]
    public string? WritingSystem { get; init; }
    [LcmField("Name")]
    public MultiString? Name { get; init; }
    [LcmField("Description")]
    public RichMultiString? Description { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateCreated")]
    public DateTime? DateCreated { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateModified")]
    public DateTime? DateModified { get; init; }
}

/// <summary>The fields of a <see cref="ReversalEntry"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record ReversalEntryDetails : LcmDetails
{
    [LcmField("ReversalForm")]
    public MultiString? Form { get; init; }
    [LcmField("PartOfSpeech")]
    public Guid? PartOfSpeechId { get; init; }
    [LcmField("Senses")]
    public List<LcmReference>? Senses { get; init; }
}

/// <summary>The fields of a <see cref="LinkedFile"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record LinkedFileDetails : LcmDetails
{
    /// <summary>Under the folder of the linked files, or a whole path.</summary>
    [LcmField("InternalPath")]
    public string? InternalPath { get; init; }
    [LcmField("OriginalPath")]
    public string? OriginalPath { get; init; }
    [LcmField("Name")]
    public MultiString? Name { get; init; }
    [LcmField("Description")]
    public RichMultiString? Description { get; init; }
    [LcmField("Copyright")]
    public RichMultiString? Copyright { get; init; }
}

/// <summary>The fields of a <see cref="LinkedFileFolder"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record LinkedFileFolderDetails : LcmDetails
{
    [LcmField("Name")]
    public MultiString? Name { get; init; }
    [LcmField("Description")]
    public RichMultiString? Description { get; init; }
}

/// <summary>The fields of a <see cref="NotebookRecord"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
[LcmCustomFields("RnGenericRec", CustomFieldEntityType.NotebookRecord)]
public record NotebookRecordDetails : LcmDetails
{
    [LcmField("Title")]
    public RichString? Title { get; init; }
    [LcmField("Type")]
    public Guid? TypeId { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateCreated")]
    public DateTime? DateCreated { get; init; }
    /// <summary>In UTC.</summary>
    [LcmField("DateModified")]
    public DateTime? DateModified { get; init; }
    [LcmField("DateOfEvent")]
    public CustomFieldDate? DateOfEvent { get; init; }
    [LcmField("TimeOfEvent")]
    public List<Guid>? TimeOfEventIds { get; init; }
    [LcmField("Researchers")]
    public List<Guid>? ResearcherIds { get; init; }
    [LcmField("Sources")]
    public List<Guid>? SourceIds { get; init; }
    [LcmField("Locations")]
    public List<Guid>? LocationIds { get; init; }
    [LcmField("Confidence")]
    public Guid? ConfidenceId { get; init; }
    [LcmField("Status")]
    public Guid? StatusId { get; init; }
    [LcmField("Restrictions")]
    public List<Guid>? RestrictionIds { get; init; }
    [LcmField("AnthroCodes")]
    public List<Guid>? AnthropologyCodeIds { get; init; }
    [LcmField("PhraseTags")]
    public List<Guid>? PhraseTagIds { get; init; }
    [LcmField("SeeAlso")]
    public List<Guid>? SeeAlsoIds { get; init; }
    [LcmField("SupersededBy")]
    public List<Guid>? SupersededByIds { get; init; }
    [LcmField("SupportingEvidence")]
    public List<LcmReference>? SupportingEvidence { get; init; }
    [LcmField("CounterEvidence")]
    public List<LcmReference>? CounterEvidence { get; init; }
    [LcmField("Text")]
    public Guid? TextId { get; init; }
    [LcmField("Reminders")]
    public List<Guid>? ReminderIds { get; init; }
    [LcmField("CrossReferences")]
    public List<Guid>? CrossReferenceIds { get; init; }
    public CustomFields? CustomFields { get; init; }
}

/// <summary>The fields of a <see cref="NotebookParticipants"/>.</summary>
[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
public record NotebookParticipantsDetails : LcmDetails
{
    [LcmField("Participants")]
    public List<Guid>? PersonIds { get; init; }
    [LcmField("Role")]
    public Guid? RoleId { get; init; }
}

/// <summary>A question that helps to find words for a semantic domain (CmDomainQ).</summary>
public record DomainQuestion
{
    public Guid Id { get; init; }
    public MultiString Question { get; init; } = new();
    public MultiString ExampleWords { get; init; } = new();
    public RichMultiString ExampleSentences { get; init; } = new();

    public DomainQuestion Copy() => new() { Id = Id, Question = Question.Copy(), ExampleWords = ExampleWords.Copy(), ExampleSentences = ExampleSentences.Copy() };
}

/// <summary>A translation of an <see cref="ExtendedNoteExample"/> (CmTranslation).</summary>
public record ExtendedNoteTranslation
{
    public Guid Id { get; init; }
    public Guid? TypeId { get; init; }
    public RichMultiString Text { get; init; } = new();
    public MultiString Status { get; init; } = new();

    public ExtendedNoteTranslation Copy() => new() { Id = Id, TypeId = TypeId, Text = Text.Copy(), Status = Status.Copy() };
}
