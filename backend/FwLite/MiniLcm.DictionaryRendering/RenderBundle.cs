using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniLcm.DictionaryRendering;

/// <summary>
/// Everything a render needs that is not lexical data: the project's writing systems and settings, the model's
/// class and field list, the Dictionary Configuration as FLEx loaded it for the project, the class names its
/// stylesheet uses, and the inline CSS of character styles. Made at Publish beside the stylesheet.
/// </summary>
public sealed class RenderBundle
{
    public required ProjectFacts Project { get; set; }
    public required Dictionary<string, ClassDefinition> Schema { get; set; }
    public required ConfigurationFacts Configuration { get; set; }
    public Dictionary<string, string> ClassNames { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> RunStyles { get; set; } = [];
    /// <summary>The credit and licence read from each picture's file at Publish, by the picture's guid, and whether its file was there at all. Only pictures with something to say.</summary>
    public Dictionary<Guid, PictureFacts> Pictures { get; set; } = [];
    /// <summary>
    /// Where each headword falls in the vernacular writing system's sort order, settled at Publish with the writing
    /// system's own collation rules. Strings that sort as equal share a rank.
    /// </summary>
    public Dictionary<string, int> SortRanks { get; set; } = [];

    public static RenderBundle Load(string path)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var bundle = JsonSerializer.Deserialize<RenderBundle>(File.ReadAllText(path), options)!;
        var byId = bundle.Configuration.Nodes.ToDictionary(n => n.Id);
        foreach (var node in bundle.Configuration.Nodes)
        {
            node.ParentNode = node.Parent is { } parent ? byId[parent] : null;
            node.ReferencedNode = node.Referenced is { } referenced ? byId[referenced] : null;
            node.ChildNodes = node.Children?.Select(id => byId[id]).ToList();
        }
        bundle.Configuration.PartNodes = bundle.Configuration.Parts.Select(id => byId[id]).ToList();
        return bundle;
    }
}

public sealed class PictureFacts
{
    /// <summary>The picture's file was not there at Publish. FLEx leaves such a picture out.</summary>
    public bool Missing { get; set; }
    public string? Creator { get; set; }
    /// <summary>Already escaped once, as FLEx's own function returns it.</summary>
    public string? CopyrightAndLicense { get; set; }
}

public sealed class ProjectFacts
{
    public string DefaultVernacular { get; set; } = "";
    public string DefaultAnalysis { get; set; } = "";
    public string DefaultPronunciation { get; set; } = "";
    public string UserWritingSystem { get; set; } = "en";
    public List<string> CurrentVernacular { get; set; } = [];
    public List<string> CurrentAnalysis { get; set; } = [];
    public List<string> CurrentPronunciation { get; set; } = [];
    /// <summary>Every vernacular writing system of the project, current or not.</summary>
    public List<string> Vernacular { get; set; } = [];
    public List<string> Analysis { get; set; } = [];
    public string LinkedFilesRoot { get; set; } = "";
    public Guid LexDb { get; set; }
    public Guid? Publication { get; set; }
    public List<WritingSystemFacts> WritingSystems { get; set; } = [];
    public HomographFacts Homographs { get; set; } = new();

    // The type lists FLEx merges into a configuration when it loads one. Null: MiniLcm does not provide the list yet,
    // so the configuration's own options are kept and the gap is reported.
    /// <summary>Every complex form type, subtypes included.</summary>
    public List<Guid>? ComplexFormTypes { get; set; }
    /// <summary>Every variant type, subtypes included, and whether it is an inflectional variant type.</summary>
    public List<VariantTypeFacts>? VariantTypes { get; set; }
    /// <summary>The lexical relation types, top level only, as FLEx reads them.</summary>
    public List<RelationTypeFacts>? LexicalRelationTypes { get; set; }
    public bool HasExtendedNoteTypeList { get; set; }
    /// <summary>Every extended note type, subtypes included.</summary>
    public List<Guid>? ExtendedNoteTypes { get; set; }
}

public sealed record VariantTypeFacts(Guid Id, bool Inflectional);

public sealed record RelationTypeFacts(Guid Id, int MappingType);

public sealed class WritingSystemFacts
{
    public string Id { get; set; } = "";
    public string? Abbreviation { get; set; }
    public bool RightToLeft { get; set; }
    public List<string>? Digits { get; set; }
}

public sealed class HomographFacts
{
    public bool NumberBefore { get; set; }
    public bool ShowNumberMain { get; set; } = true;
    public bool ShowNumberCrossRef { get; set; } = true;
    public bool ShowNumberReversalCrossRef { get; set; } = true;
    public bool ShowSenseNumberCrossRef { get; set; } = true;
    public bool ShowSenseNumberReversalCrossRef { get; set; } = true;
    public string? WritingSystem { get; set; }
    public List<string> CustomNumbers { get; set; } = [];
}

public sealed class ConfigurationFacts
{
    public string Label { get; set; } = "";
    public bool IsRootBased { get; set; }
    public List<int> Parts { get; set; } = [];
    public List<ConfigNode> Nodes { get; set; } = [];
    [JsonIgnore] public List<ConfigNode> PartNodes { get; set; } = [];
}

/// <summary>One node of the Dictionary Configuration, with what FLEx derived for it from liblcm's types.</summary>
public sealed class ConfigNode
{
    public int Id { get; set; }
    public string? Label { get; set; }
    public string? LabelSuffix { get; set; }
    /// <summary>The label as FLEx shows it: with a duplicate's suffix, and a grouping node's in brackets.</summary>
    [JsonIgnore] public string? DisplayLabel
    {
        get
        {
            var label = LabelSuffix == null ? Label : $"{Label} ({LabelSuffix})";
            return Options is { Kind: "grouping" } ? $"[{label}]" : label;
        }
    }
    public string Field { get; set; } = "";
    public string? SubField { get; set; }
    public bool Enabled { get; set; }
    public bool Custom { get; set; }
    public string? CustomOwnerClass { get; set; }
    public bool Headword { get; set; }
    public bool MainEntry { get; set; }
    public string? CssClassNameOverride { get; set; }
    public int? Parent { get; set; }
    public int? Referenced { get; set; }
    public List<int>? Children { get; set; }
    public string Class { get; set; } = "";
    public string ClassAttribute { get; set; } = "";
    public string? ItemClassAttribute { get; set; }
    public bool Block { get; set; }
    public string PropertyType { get; set; } = "InvalidProperty";
    public NodeOptions? Options { get; set; }

    [JsonIgnore] public ConfigNode? ParentNode { get; set; }
    [JsonIgnore] public ConfigNode? ReferencedNode { get; set; }
    [JsonIgnore] public List<ConfigNode>? ChildNodes { get; set; }
    /// <summary>The children to generate: those of the shared node this one refers to, or its own.</summary>
    [JsonIgnore] public List<ConfigNode>? Kids => ReferencedNode != null ? ReferencedNode.ChildNodes : ChildNodes;
    public override string ToString() => $"{Field}{(SubField == null ? "" : "." + SubField)} ({Label})";
}

public sealed class NodeOptions
{
    public string Kind { get; set; } = "";
    public string? NumberingStyle { get; set; }
    public string? ParentSenseNumberingStyle { get; set; }
    public bool NumberEvenASingleSense { get; set; }
    public bool ShowSharedGrammarInfoFirst { get; set; }
    public bool Paragraph { get; set; }
    public string? ListId { get; set; }
    public bool ListAndPara { get; set; }
    public bool DisplayAbbreviations { get; set; }
    public List<NodeOption> Options { get; set; } = [];
    [JsonIgnore] public bool IsSense => Kind == "sense";
    [JsonIgnore] public bool IsList => Kind == "list";
    [JsonIgnore] public bool IsWritingSystem => Kind == "writingSystem";
}

public sealed class NodeOption
{
    public string Id { get; set; } = "";
    public bool Enabled { get; set; }
}
