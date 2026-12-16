using System.Text.Json.Serialization;

namespace MiniLcm.Models;

/// <summary>
/// A FLEx Dictionary Configuration: which fields a dictionary (or reversal index) view shows and how.
/// Mirrors a <c>.fwdictconfig</c> file as the user saved it, not FLEx's loaded state: shared items stay shared,
/// <see cref="DictionaryConfigurationNode.ReferenceItem"/> stays a name, and custom-field nodes stay as written.
/// Strings that are absent in the file are null, so "absent" and "empty" stay distinguishable as FLEx sees them.
/// </summary>
public class DictionaryConfiguration
{
    /// <summary>The configuration's folder and file name without extension, e.g. <c>Dictionary/Root</c>.</summary>
    public required string Id { get; set; }
    public required DictionaryConfigurationType Type { get; set; }
    /// <summary>True when this is FLEx's shipped default because the project has no file of its own with this id.</summary>
    public bool IsShippedDefault { get; set; }

    public string? Name { get; set; }
    public int Version { get; set; }
    public DateOnly? LastModified { get; set; }
    public bool AllPublications { get; set; }
    /// <summary>Publication names, as FLEx stores them.</summary>
    public List<string> Publications { get; set; } = [];
    /// <summary>Reversal index configurations only: the reversal writing system.</summary>
    public string? WritingSystem { get; set; }
    public bool IsRootBased { get; set; }
    public DictionaryHomographConfiguration? HomographConfiguration { get; set; }
    public DictionaryPictureConfiguration? Pictures { get; set; }
    public List<DictionaryConfigurationNode> Parts { get; set; } = [];
    public List<DictionaryConfigurationNode> SharedItems { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DictionaryConfigurationType
{
    Dictionary,
    ReversalIndex,
}

public class DictionaryConfigurationNode
{
    public string? Name { get; set; }
    public string? NameSuffix { get; set; }
    public bool IsEnabled { get; set; }
    public bool IsDuplicate { get; set; }
    public bool IsCustomField { get; set; }
    public bool HideCustomFields { get; set; }
    public string? Style { get; set; }
    public DictionaryStyleType StyleType { get; set; }
    public string? Before { get; set; }
    public string? Between { get; set; }
    public string? After { get; set; }
    /// <summary>A liblcm property name, e.g. <c>SensesOS</c> or <c>MLHeadWord</c>.</summary>
    public string? Field { get; set; }
    public string? SubField { get; set; }
    public string? CssClassNameOverride { get; set; }
    public DictionaryNodeOptions? Options { get; set; }
    public List<DictionaryConfigurationNode> Children { get; set; } = [];
    /// <summary>The <see cref="Name"/> of a node in <see cref="DictionaryConfiguration.SharedItems"/> whose children this node shows.</summary>
    public string? ReferenceItem { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DictionaryStyleType
{
    Default,
    Character,
    Paragraph,
}

public class DictionaryHomographConfiguration
{
    public bool ShowHwNumInReversalCrossRef { get; set; }
    public bool ShowHwNumInCrossRef { get; set; }
    public bool ShowHwNumber { get; set; }
    public bool ShowSenseNumberReversal { get; set; }
    public bool ShowSenseNumber { get; set; }
    public bool HomographNumberBefore { get; set; }
    public string? HomographWritingSystem { get; set; }
    /// <summary>Written by some FLEx versions; a comma-separated list of the digits to use, empty for the default.</summary>
    public string? CustomHomographNumbers { get; set; }
}

public class DictionaryPictureConfiguration
{
    public DictionaryAlignment Alignment { get; set; } = DictionaryAlignment.Right;
    public double Width { get; set; } = 1.0;
    public double Height { get; set; } = 1.0;
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DictionaryAlignment
{
    Right,
    Left,
    Center,
}

/// <summary>The options element of a node. Its <c>kind</c> names the element it came from.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DictionaryWritingSystemOptions), "writingSystem")]
[JsonDerivedType(typeof(DictionaryWritingSystemAndParaOptions), "writingSystemAndPara")]
[JsonDerivedType(typeof(DictionaryReferringSenseOptions), "referringSense")]
[JsonDerivedType(typeof(DictionaryListOptions), "list")]
[JsonDerivedType(typeof(DictionaryListAndParaOptions), "complexForm")]
[JsonDerivedType(typeof(DictionarySenseOptions), "sense")]
[JsonDerivedType(typeof(DictionaryPictureOptions), "picture")]
[JsonDerivedType(typeof(DictionaryGroupingOptions), "grouping")]
public abstract class DictionaryNodeOptions;

public class DictionaryOption
{
    public required string Id { get; set; }
    public bool IsEnabled { get; set; }
}

/// <summary><c>WritingSystemOptions</c>: which writing systems a field shows.</summary>
public class DictionaryWritingSystemOptions : DictionaryNodeOptions
{
    public DictionaryWritingSystemType WritingSystemType { get; set; }
    public bool DisplayWritingSystemAbbreviations { get; set; }
    public List<DictionaryOption> Options { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DictionaryWritingSystemType
{
    Vernacular,
    Analysis,
    Both,
    Pronunciation,
    Reversal,
}

/// <summary><c>WritingSystemAndParaOptions</c>.</summary>
public class DictionaryWritingSystemAndParaOptions : DictionaryWritingSystemOptions
{
    public bool DisplayEachInAParagraph { get; set; }
}

/// <summary><c>ReferringSenseOptions</c>.</summary>
public class DictionaryReferringSenseOptions : DictionaryNodeOptions
{
    public DictionaryWritingSystemOptions? WritingSystemOptions { get; set; }
}

/// <summary><c>ListTypeOptions</c>: which items of a FLEx list (entry types, relation types, note types…) to show.</summary>
public class DictionaryListOptions : DictionaryNodeOptions
{
    public DictionaryListId ListId { get; set; }
    public List<DictionaryOption> Options { get; set; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DictionaryListId
{
    None,
    Minor,
    Complex,
    Variant,
    Sense,
    Entry,
    Note,
}

/// <summary><c>ComplexFormOptions</c>.</summary>
public class DictionaryListAndParaOptions : DictionaryListOptions
{
    public bool DisplayEachInAParagraph { get; set; }
}

/// <summary><c>SenseOptions</c>: sense numbering and layout.</summary>
public class DictionarySenseOptions : DictionaryNodeOptions
{
    public string? NumberStyle { get; set; }
    public string? BeforeNumber { get; set; }
    public string? NumberingStyle { get; set; }
    public string? ParentSenseNumberingStyle { get; set; }
    public string? AfterNumber { get; set; }
    public bool NumberEvenASingleSense { get; set; }
    public bool ShowSharedGrammarInfoFirst { get; set; }
    public bool DisplayEachSenseInAParagraph { get; set; }
    public bool DisplayFirstSenseInline { get; set; }
}

/// <summary><c>PictureOptions</c>.</summary>
public class DictionaryPictureOptions : DictionaryNodeOptions
{
    public float MinimumHeight { get; set; }
    public float MinimumWidth { get; set; }
    public float MaximumHeight { get; set; }
    public float MaximumWidth { get; set; }
    public DictionaryAlignment PictureLocation { get; set; }
    public bool StackMultiplePictures { get; set; }
}

/// <summary><c>GroupingOptions</c>.</summary>
public class DictionaryGroupingOptions : DictionaryNodeOptions
{
    public string? Description { get; set; }
    public bool DisplayEachInAParagraph { get; set; }
}
