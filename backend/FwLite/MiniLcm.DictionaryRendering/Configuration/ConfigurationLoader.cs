using System.Text;
using System.Text.RegularExpressions;
using MiniLcm.DictionaryRendering.Schema;
using MiniLcm.Models;

namespace MiniLcm.DictionaryRendering.Configuration;

/// <summary>
/// Turns a <see cref="DictionaryConfiguration"/> into the nodes the renderer walks, doing what FLEx does when it loads
/// a configuration (DictionaryConfigurationModel.Load) and what its generator works out for each node by reflection.
/// </summary>
public static partial class ConfigurationLoader
{
    private const string UnspecifiedComplexFormType = "a0000000-dd15-4a03-9032-b40faaa9a754";
    private const string UnspecifiedVariantType = "b0000000-c40e-433e-80b5-31da08771344";
    private const string UnspecifiedExtendedNoteType = "c0000000-dd15-4a03-9032-b40faaa9a754";

    /// <summary>liblcm's names for its "magic" writing systems (WritingSystemServices.MagicWsIdToWsName).</summary>
    private static readonly HashSet<string> MagicWritingSystems =
    [
        "analysis", "vernacular", "all vernacular", "all analysis", "analysis vernacular", "vernacular analysis",
        "best analysis", "best vernacular", "best analorvern", "best vernoranal", "pronunciation", "best pronunciation",
        "all pronunciation", "reversal", "all reversal", "vern in para", "best vernornamed",
    ];

    /// <summary>A node as FLEx holds it while loading: mutable, linked to its parent and its shared item.</summary>
    private sealed class Node
    {
        public required string Field { get; init; }
        public string? SubField { get; init; }
        public string? Label { get; init; }
        public string? LabelSuffix { get; init; }
        public bool IsDuplicate { get; init; }
        public bool IsCustomField { get; init; }
        public bool Enabled { get; set; }
        public string? CssClassNameOverride { get; init; }
        public string? ReferenceItem { get; init; }
        public NodeOptions? Options { get; init; }
        public string? OptionsKind { get; init; }
        public List<Node>? Children { get; init; }
        public Node? Parent { get; set; }
        public Node? ReferencedNode { get; set; }
        public List<Node>? ReferencedOrDirectChildren => ReferencedNode == null ? Children : ReferencedNode.Children;
        public bool IsSharedItem => Parent is { ReferencedNode: not null };
    }

    public static ConfigurationFacts Load(DictionaryConfiguration configuration, ProjectFacts project, ICollection<string>? unsupported = null)
    {
        unsupported ??= [];
        var parts = configuration.Parts.Select(n => Convert(n, configuration.Id)).ToList();
        var shared = configuration.SharedItems.Select(n => Convert(n, configuration.Id)).ToList();
        SpecifyParentsAndReferences(parts, shared);
        var isHybrid = !configuration.IsRootBased && parts[0].Children is { } mainChildren && mainChildren.Any(c => c.Field == "Subentries");
        MergeTypes(parts.Concat(shared), project, isHybrid, unsupported);
        foreach (var node in parts.Concat(shared).SelectMany(Descendants))
        {
            if (node.Options is { IsSense: true, NumberingStyle: "%O" } senseOptions)
                senseOptions.NumberingStyle = "%d";
            if (node.Options is { IsWritingSystem: true } wsOptions && node.OptionsKind is { } wsType)
                UpdateWritingSystemOptions(wsOptions, wsType, project);
        }
        return Facts(configuration, parts);
    }

    private static IEnumerable<Node> Descendants(Node node) =>
        (node.Children ?? []).SelectMany(Descendants).Prepend(node);

    private static Node Convert(DictionaryConfigurationNode node, string configurationId)
    {
        var (options, wsType) = ConvertOptions(node.Options);
        return new Node
        {
            Field = node.Field ?? throw new InvalidDataException($"Dictionary configuration '{configurationId}' has a node with no field"),
            SubField = node.SubField,
            Label = node.Name,
            LabelSuffix = node.NameSuffix,
            IsDuplicate = node.IsDuplicate,
            IsCustomField = node.IsCustomField,
            Enabled = node.IsEnabled,
            CssClassNameOverride = node.CssClassNameOverride,
            ReferenceItem = node.ReferenceItem,
            Options = options,
            OptionsKind = wsType,
            Children = node.Children.Select(c => Convert(c, configurationId)).ToList(),
        };
    }

    /// <returns>The renderer's options, and for writing system options the writing system type.</returns>
    private static (NodeOptions?, string?) ConvertOptions(DictionaryNodeOptions? options)
    {
        static List<NodeOption> Copy(List<DictionaryOption> list) => list.Select(o => new NodeOption { Id = o.Id, Enabled = o.IsEnabled }).ToList();
        return options switch
        {
            null => (null, null),
            DictionarySenseOptions sense => (new NodeOptions
            {
                Kind = "sense",
                NumberingStyle = sense.NumberingStyle,
                ParentSenseNumberingStyle = sense.ParentSenseNumberingStyle,
                NumberEvenASingleSense = sense.NumberEvenASingleSense,
                ShowSharedGrammarInfoFirst = sense.ShowSharedGrammarInfoFirst,
                Paragraph = sense.DisplayEachSenseInAParagraph,
            }, null),
            DictionaryListOptions list => (new NodeOptions
            {
                Kind = "list",
                ListId = list.ListId.ToString(),
                ListAndPara = list is DictionaryListAndParaOptions,
                Paragraph = (list as DictionaryListAndParaOptions)?.DisplayEachInAParagraph ?? false,
                Options = Copy(list.Options),
            }, null),
            DictionaryWritingSystemOptions ws => (new NodeOptions
            {
                Kind = "writingSystem",
                DisplayAbbreviations = ws.DisplayWritingSystemAbbreviations,
                Paragraph = (ws as DictionaryWritingSystemAndParaOptions)?.DisplayEachInAParagraph ?? false,
                Options = Copy(ws.Options),
            }, ws.WritingSystemType.ToString()),
            DictionaryPictureOptions => (new NodeOptions { Kind = "picture" }, null),
            DictionaryGroupingOptions grouping => (new NodeOptions { Kind = "grouping", Paragraph = grouping.DisplayEachInAParagraph }, null),
            // FLEx's export names options it has no case for by their class.
            DictionaryReferringSenseOptions => (new NodeOptions { Kind = "DictionaryNodeReferringSenseOptions" }, null),
            _ => throw new NotSupportedException($"Dictionary node options '{options.GetType().Name}' are not handled"),
        };
    }

    /// <summary>DictionaryConfigurationModel.SpecifyParentsAndReferences, with LinkReferencedNode.</summary>
    private static void SpecifyParentsAndReferences(List<Node> nodes, List<Node> sharedItems, bool sharedPass = false)
    {
        var rolling = new List<Node>(nodes);
        while (rolling.Count > 0)
        {
            var node = rolling[0];
            rolling.RemoveAt(0);
            if (!string.IsNullOrEmpty(node.ReferenceItem))
            {
                node.ReferencedNode = sharedItems.FirstOrDefault(s => s.Label == node.ReferenceItem && s.Field == node.Field && s.SubField == node.SubField)
                    ?? throw new InvalidDataException($"Could not find Referenced Node named '{node.ReferenceItem}' for field '{node.Field}.{node.SubField}'");
                node.ReferencedNode.Enabled = true;
                node.ReferencedNode.Parent ??= node;
            }
            if (node.Children == null)
                continue;
            foreach (var child in node.Children)
                child.Parent = node;
            rolling.AddRange(node.Children);
        }
        if (!sharedPass)
            SpecifyParentsAndReferences(sharedItems, sharedItems, sharedPass: true);
    }

    // ---- DictionaryConfigurationController.MergeTypesIntoDictionaryModel ----

    private static void MergeTypes(IEnumerable<Node> nodes, ProjectFacts project, bool isHybrid, ICollection<string> unsupported)
    {
        foreach (var node in nodes.SelectMany(Descendants))
        {
            if (node.Options is not { IsList: true } list)
                continue;
            switch (list.ListId)
            {
                case "Complex":
                    FixOptions(list.Options, Types(project.ComplexFormTypes, UnspecifiedComplexFormType, "complex form types", unsupported), node, project, false);
                    break;
                case "Variant":
                    FixOptions(list.Options, Types(project.VariantTypes?.Select(t => t.Id).ToList(), UnspecifiedVariantType, "variant types", unsupported),
                        node, project, IsFilteringInflectionalVariantTypes(node, isHybrid));
                    break;
                case "Entry":
                case "Sense":
                    FixOptions(list.Options, Types(project.LexicalRelationTypes?.Select(t => t.Id).ToList(), null, "lexical relation types", unsupported), node, project, false);
                    break;
                case "Minor":
                    var complex = Types(project.ComplexFormTypes, UnspecifiedComplexFormType, "complex form types", unsupported);
                    var variant = Types(project.VariantTypes?.Select(t => t.Id).ToList(), UnspecifiedVariantType, "variant types", unsupported);
                    FixOptions(list.Options, complex == null || variant == null ? null : complex.Union(variant).ToList(), node, project, false);
                    break;
                case "Note":
                    // FLEx merges in the project's note types and the unspecified one; a project with no note type list
                    // has none, so every option goes.
                    var noteTypes = Types(project.ExtendedNoteTypes, UnspecifiedExtendedNoteType, "extended note types", unsupported);
                    FixOptions(list.Options, noteTypes == null ? null : project.HasExtendedNoteTypeList ? noteTypes : [], node, project, false);
                    break;
            }
        }
    }

    /// <summary>The project's types for a list, with the "unspecified" one FLEx adds; null when MiniLcm doesn't provide the list.</summary>
    private static List<Guid>? Types(List<Guid>? types, string? unspecified, string what, ICollection<string> unsupported)
    {
        if (types == null)
        {
            unsupported.Add("configuration load: " + what);
            return null;
        }
        return unspecified == null ? types : [.. types, Guid.Parse(unspecified)];
    }

    private static bool IsFilteringInflectionalVariantTypes(Node node, bool isHybrid)
    {
        if (!isHybrid)
            return false;
        if (node.IsDuplicate)
            return true;
        return ReallyReallyAllSiblings(node) is { } siblings && siblings.Any(sibling => sibling.Field == node.Field);
    }

    private static List<Node>? ReallyReallyAllSiblings(Node node)
    {
        if (node.Parent == null)
            return null;
        var siblings = node.Parent.Children!;
        if (node.Parent.Options is { Kind: "grouping" })
            siblings = (node.Parent.IsSharedItem ? node.Parent.Parent!.Parent!.ReferencedOrDirectChildren : node.Parent.Parent!.ReferencedOrDirectChildren)!;
        var all = new List<Node>(siblings);
        foreach (var sibling in siblings.Where(s => s.Options is { Kind: "grouping" }))
        {
            if (sibling.ReferencedOrDirectChildren != null)
                all.AddRange(sibling.ReferencedOrDirectChildren);
        }
        return all;
    }

    /// <summary>DictionaryConfigurationController.FixOptionsAccordingToCurrentTypes. Null types: leave the options as they are.</summary>
    private static void FixOptions(List<NodeOption> options, List<Guid>? possibilities, Node node, ProjectFacts project, bool filterInflectionalVariantTypes)
    {
        if (possibilities == null)
            return;
        var isDuplicate = node.IsDuplicate;
        var current = options.Select(o => Guid.TryParse(o.Id, out var g) ? g : (Guid?)null).OfType<Guid>().ToHashSet();
        if (filterInflectionalVariantTypes)
        {
            foreach (var type in possibilities.Where(type => !current.Contains(type)))
            {
                var inflectional = type != Guid.Parse(UnspecifiedVariantType)
                    && project.VariantTypes!.FirstOrDefault(v => v.Id == type) is { Inflectional: true };
                options.Add(new NodeOption { Id = type.ToString(), Enabled = inflectional ^ !isDuplicate });
            }
        }
        else
        {
            foreach (var type in possibilities)
            {
                if (options.Any(o => o.Id == type + ":f" || o.Id == type + ":r"))
                    continue;
                var relationType = project.LexicalRelationTypes?.FirstOrDefault(t => t.Id == type);
                if (relationType != null && IsAsymmetric(relationType.MappingType))
                {
                    options.Add(new NodeOption { Id = type + ":f", Enabled = !isDuplicate });
                    options.Add(new NodeOption { Id = type + ":r", Enabled = !isDuplicate });
                }
                else if (!current.Contains(type))
                {
                    options.Add(new NodeOption { Id = type.ToString(), Enabled = !isDuplicate });
                }
            }
        }
        for (var i = options.Count - 1; i >= 0; i--)
        {
            var id = options[i].Id;
            if (!Guid.TryParse(id[..Math.Min(id.Length, 36)], out var guid) || !possibilities.Contains(guid))
                options.RemoveAt(i);
        }
    }

    /// <summary>LexRefTypeTags.IsAsymmetric: asymmetric pairs, trees and unidirectional kinds.</summary>
    private static bool IsAsymmetric(int mappingType) => mappingType is 2 or 3 or 7 or 8 or 12 or 13 or 15 or 16 or 17;

    // ---- DictionaryConfigurationController.UpdateWsOptions ----

    private static void UpdateWritingSystemOptions(NodeOptions options, string wsType, ProjectFacts project)
    {
        List<string> available = wsType switch
        {
            "Vernacular" => [.. project.Vernacular],
            "Analysis" => [.. project.Analysis],
            "Both" => [.. project.Vernacular, .. project.Analysis],
            "Pronunciation" => [.. project.CurrentPronunciation],
            "Reversal" => [.. project.Analysis],
            _ => [],
        };
        // liblcm's list starts with the magic writing system's number, which never matches an option and is never added.
        foreach (var ws in available.Where(ws => options.Options.All(o => o.Id != ws)).ToList())
            options.Options.Add(new NodeOption { Id = ws });
        for (var i = options.Options.Count - 1; i >= 0; i--)
        {
            var option = options.Options[i];
            if (available.Contains(option.Id) || MagicWritingSystems.Contains(option.Id))
                continue;
            if (option.Enabled)
                available.Add(option.Id);
            else
                options.Options.RemoveAt(i);
        }
        if (options.Options.Count > 0 && options.Options.All(o => !o.Enabled))
            options.Options[0].Enabled = true;
    }

    // ---- what the renderer is given: reachable nodes, with what FLEx derives for each ----

    private static ConfigurationFacts Facts(DictionaryConfiguration configuration, List<Node> parts)
    {
        var ids = new Dictionary<Node, int>(ReferenceEqualityComparer.Instance);
        var all = new List<Node>();
        void Number(Node node)
        {
            if (ids.ContainsKey(node))
                return;
            ids[node] = all.Count;
            all.Add(node);
            if (!node.Enabled)
                return;
            if (node.ReferencedNode != null)
                Number(node.ReferencedNode);
            foreach (var child in node.Children ?? [])
            {
                if (child.Enabled || KeptThoughDisabled(child))
                    Number(child);
            }
        }
        foreach (var part in parts)
            Number(part);

        var nodes = all.Select(node => new ConfigNode
        {
            Id = ids[node],
            Label = node.Label,
            // FLEx's class name for a duplicate rewrites the suffix to the class's form, before any export.
            LabelSuffix = node.IsDuplicate ? NotCssSafe().Replace(node.LabelSuffix ?? "", "-") : node.LabelSuffix,
            Field = node.Field,
            SubField = node.SubField,
            Enabled = node.Enabled,
            Custom = node.IsCustomField,
            CustomOwnerClass = node.IsCustomField ? LcmTypes.Baked.CustomFieldOwnerClass(Lineage(node)) : null,
            Headword = node.CssClassNameOverride is "headword" or "mainheadword" or "headword-classified",
            MainEntry = node.CssClassNameOverride is "entry" or "mainentrycomplex" or "reversalindexentry",
            CssClassNameOverride = string.IsNullOrEmpty(node.CssClassNameOverride) ? null : node.CssClassNameOverride,
            Parent = node.Parent != null && ids.TryGetValue(node.Parent, out var parent) ? parent : null,
            Referenced = node.ReferencedNode != null && ids.TryGetValue(node.ReferencedNode, out var referenced) ? referenced : null,
            Children = node.Children == null ? null : node.Children.Where(c => node.Enabled && ids.ContainsKey(c)).Select(c => ids[c]).ToList(),
            Class = ClassAttribute(node),
            ClassAttribute = node.ReferencedNode == null ? ClassAttribute(node) : $"{ClassAttribute(node)} {ClassAttribute(node.ReferencedNode)}",
            ItemClassAttribute = node.ReferencedNode == null ? ItemClassAttribute(node) : $"{ItemClassAttribute(node)} {ItemClassAttribute(node.ReferencedNode)}",
            Block = node.Field == "LexEntry" || node.Options is { Kind: "picture" },
            PropertyType = LcmTypes.Baked.PropertyTypeFor(Lineage(node)),
            Options = node.Options,
        }).ToList();
        var byId = nodes.ToDictionary(n => n.Id);
        foreach (var node in nodes)
        {
            node.ParentNode = node.Parent is { } p ? byId[p] : null;
            node.ReferencedNode = node.Referenced is { } r ? byId[r] : null;
            node.ChildNodes = node.Children?.Select(id => byId[id]).ToList();
        }
        return new ConfigurationFacts
        {
            Label = configuration.Name ?? configuration.Id,
            IsRootBased = configuration.IsRootBased,
            Parts = parts.Select(p => ids[p]).ToList(),
            Nodes = nodes,
            PartNodes = parts.Select(p => byId[ids[p]]).ToList(),
        };
    }

    /// <summary>The node and its ancestors, root first, leaving out grouping nodes as FLEx's type walk does.</summary>
    private static List<(string, string?, bool)> Lineage(Node node)
    {
        var lineage = new List<(string, string?, bool)> { (node.Field, node.SubField, node.IsCustomField) };
        for (var next = node.Parent; next != null; next = next.Parent)
        {
            if (next.Options is not { Kind: "grouping" })
                lineage.Add((next.Field, next.SubField, next.IsCustomField));
        }
        lineage.Reverse();
        return lineage;
    }

    /// <summary>
    /// Nodes FLEx consults even when they are switched off: the entry type under a list of variants or complex forms,
    /// the classified headword, and a picture's licence.
    /// </summary>
    private static bool KeptThoughDisabled(Node node) =>
        node.Field is "VariantEntryTypesRS" or "ComplexEntryTypesRS" or "EntryTypes" or "OwningEntry"
        || node.CssClassNameOverride == "headword-classified" || node.Label == "Copyright & License";

    /// <summary>CssGenerator.GetClassAttributeForConfig.</summary>
    private static string ClassAttribute(Node node)
    {
        var classAttribute = (ClassAttributeBase(node) + DuplicateSuffix(node)).ToLower().Normalize(NormalizationForm.FormC);
        return char.IsDigit(classAttribute[0]) ? "cf" + classAttribute : classAttribute;
    }

    /// <summary>CssGenerator.GetClassAttributeForCollectionItem: the singular of the node's class.</summary>
    private static string ItemClassAttribute(Node node)
    {
        var plural = ClassAttributeBase(node).ToLower();
        string singular;
        if (plural.EndsWith("ies", StringComparison.Ordinal))
            singular = plural[..^3] + "y";
        else if (plural.EndsWith("analyses", StringComparison.Ordinal))
            singular = plural[..^2] + "is";
        else if (plural.EndsWith("sses", StringComparison.Ordinal))
            singular = plural[..^2];
        else
            singular = plural[..^1];
        return (singular + DuplicateSuffix(node).ToLower()).Normalize(NormalizationForm.FormC);
    }

    private static string ClassAttributeBase(Node node)
    {
        if (!string.IsNullOrEmpty(node.CssClassNameOverride))
            return node.CssClassNameOverride;
        return (node.Options is { Kind: "grouping" } ? "grouping_" : "") + node.Field.Replace(' ', '-')
            + (string.IsNullOrEmpty(node.SubField) ? "" : "_" + node.SubField);
    }

    private static string DuplicateSuffix(Node node) =>
        node.IsDuplicate ? "_" + NotCssSafe().Replace(node.LabelSuffix ?? "", "-") : "";

    [GeneratedRegex("[^a-zA-Z0-9+]")]
    private static partial Regex NotCssSafe();
}
