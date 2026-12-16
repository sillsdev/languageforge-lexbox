using System.Text.RegularExpressions;
using FlexDictionaryGenerator;
using MiniLcm.DictionaryRendering.Configuration;
using Xunit.Abstractions;

namespace MiniLcm.DictionaryRendering.Parity.Tests;

/// <summary>
/// MiniLcm's configuration loading against FLEx's: every configuration, loaded both ways for Sena 3 and described one
/// line per node. A difference here is a load difference, before any entry is rendered. Differences the reported gaps
/// explain (custom fields, type lists MiniLcm doesn't provide) are listed; any other difference fails.
/// </summary>
[Trait("Category", "Parity")]
public partial class ConfigurationParityTests(Sena3ParityFixture fixture, ITestOutputHelper output) : IClassFixture<Sena3ParityFixture>
{
    public static TheoryData<string> Ids =>
        new() { "Dictionary/Hybrid", "Dictionary/Lexeme", "Dictionary/Root", "ReversalIndex/AllReversalIndexes" };

    /// <summary>The list options FLEx merges each gap's types into.</summary>
    private static readonly Dictionary<string, string[]> ListsByGap = new()
    {
        ["configuration load: variant types"] = ["Variant", "Minor"],
        ["configuration load: lexical relation types"] = ["Entry", "Sense"],
        ["configuration load: extended note types"] = ["Note"],
        ["configuration load: complex form types"] = ["Complex", "Minor"],
    };

    [Theory]
    [MemberData(nameof(Ids))]
    public async Task LoadsAsFlexDoes(string id)
    {
        var configuration = (await fixture.Api.GetDictionaryConfiguration(id))!;
        var project = await ProjectFactsReader.Read(fixture.Api);
        var unsupported = new HashSet<string>();
        var ours = ByPath(Describe(ConfigurationLoader.Load(configuration, project, unsupported)));
        var flex = ByPath(ConfigurationDescription.Describe(fixture.Api.Cache, FlexDictionary.ConfigurationPath(fixture.Api.Cache, id)));
        var gapLists = unsupported.SelectMany(gap => ListsByGap.GetValueOrDefault(gap) ?? []).ToHashSet();

        var explained = new List<string>();
        var unexplained = new List<string>();
        foreach (var path in flex.Keys.Union(ours.Keys))
        {
            flex.TryGetValue(path, out var expected);
            ours.TryGetValue(path, out var actual);
            if (expected == actual)
                continue;
            var report = $"FLEx: {expected ?? "(none)"}\nours: {actual ?? "(none)"}";
            if (Explained(expected, actual, gapLists))
                explained.Add(report);
            else
                unexplained.Add(report);
        }
        foreach (var line in unexplained.Take(15))
            output.WriteLine(line + "\n");
        output.WriteLine($"{id}: {flex.Count} nodes; {unexplained.Count} unexplained differences, {explained.Count} explained by: " +
                         string.Join("; ", unsupported.Order().Append("custom fields")));
        unexplained.Should().BeEmpty();
    }

    /// <summary>
    /// A custom field node missing on our side (custom fields are not in MiniLcm yet), a difference in a node's children
    /// that is only custom field nodes, or one in the options of a list whose types MiniLcm doesn't provide.
    /// </summary>
    private static bool Explained(string? expected, string? actual, HashSet<string> gapLists)
    {
        if (actual == null)
            return expected!.Contains(" custom=True ");
        if (expected == null)
            return false;
        string Strip(string line)
        {
            var listId = ListId().Match(line);
            if (listId.Success && gapLists.Contains(listId.Groups[1].Value))
                line = OptionList().Replace(line, "[…]");
            return Children().Replace(line, "children={…}");
        }
        return Strip(expected) == Strip(actual) && ChildrenOf(actual).All(ChildrenOf(expected).Contains);
    }

    private static string[] ChildrenOf(string line) => Children().Match(line).Groups[1].Value.Split('|');

    private static Dictionary<string, string> ByPath(List<string> lines) =>
        lines.Skip(1).GroupBy(line => line[..(line.IndexOf("» ", StringComparison.Ordinal) + 1)])
            .ToDictionary(g => g.Key, g => string.Join("\n", g));

    private static List<string> Describe(ConfigurationFacts facts)
    {
        string? Path(ConfigNode? node) => node == null ? null
            : node.ParentNode == null ? node.DisplayLabel : Path(node.ParentNode) + " > " + node.DisplayLabel;
        var lines = new List<string> { $"label={facts.Label} rootBased={facts.IsRootBased} parts={string.Join(",", facts.PartNodes.Select(Path))}" };
        foreach (var n in facts.Nodes)
        {
            var o = n.Options;
            lines.Add(ConfigurationDescription.Line(Path(n), n.Field, n.SubField, n.Enabled, n.Custom, n.Headword, n.MainEntry,
                n.CssClassNameOverride, Path(n.ReferencedNode), n.ChildNodes?.Select(c => c.DisplayLabel), n.Class, n.ClassAttribute, n.ItemClassAttribute,
                n.Block, n.PropertyType, o == null ? null : ConfigurationDescription.OptionsLine(o.Kind, o.NumberingStyle, o.ParentSenseNumberingStyle,
                    o.NumberEvenASingleSense, o.ShowSharedGrammarInfoFirst, o.Paragraph, o.ListId, o.ListAndPara, o.DisplayAbbreviations,
                    o.Options.Select(x => (x.Id, x.Enabled)))));
        }
        return lines;
    }

    [GeneratedRegex(@" list=(\w+) ")]
    private static partial Regex ListId();

    [GeneratedRegex(@"\[[^\[\]]*\]\}$")]
    private static partial Regex OptionList();

    [GeneratedRegex(@"children=\{([^{}]*)\}")]
    private static partial Regex Children();
}
