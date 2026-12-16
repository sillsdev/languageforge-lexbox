using System;
using System.Collections.Generic;
using System.Linq;
using SIL.FieldWorks.XWorks;
using SIL.LCModel;

namespace FlexDictionaryGenerator
{
	/// <summary>
	/// A Dictionary Configuration as FLEx holds it after loading it for a project, one line per node: the nodes a render
	/// can reach, numbered depth first, with what FLEx's generator works out for each from liblcm's types. The parity
	/// tests describe MiniLcm's loaded configuration in the same format and compare the two.
	/// </summary>
	public static class ConfigurationDescription
	{
		public static List<string> Describe(LcmCache cache, string configurationPath)
		{
			var model = new DictionaryConfigurationModel(configurationPath, cache);
			var ids = new Dictionary<ConfigurableDictionaryNode, int>(ReferenceEqualityComparer.Instance);
			var all = new List<ConfigurableDictionaryNode>();
			void Number(ConfigurableDictionaryNode node)
			{
				if (ids.ContainsKey(node))
					return;
				ids[node] = all.Count;
				all.Add(node);
				if (!node.IsEnabled)
					return;
				if (node.ReferencedNode != null)
					Number(node.ReferencedNode);
				foreach (var child in node.Children ?? new List<ConfigurableDictionaryNode>())
				{
					if (child.IsEnabled || KeptThoughDisabled(child))
						Number(child);
				}
			}
			foreach (var part in model.Parts)
				Number(part);

			// Working out a duplicate node's class rewrites its label suffix to the class's form ("Inflectional-Variants").
			// FLEx's stylesheet does that for every node before an export, so do it for all of them first.
			foreach (var node in all)
				CssGenerator.GetClassAttributeForConfig(node);
			string Path(ConfigurableDictionaryNode node) => node == null || !ids.ContainsKey(node) ? null
				: node.Parent == null || !ids.ContainsKey(node.Parent) ? node.DisplayLabel : Path(node.Parent) + " > " + node.DisplayLabel;
			var lines = new List<string> { $"label={model.Label} rootBased={model.IsRootBased} parts={string.Join(",", model.Parts.Select(Path))}" };
			foreach (var node in all)
			{
				string propertyType;
				try
				{
					propertyType = ConfiguredLcmGenerator.GetPropertyTypeForConfigurationNode(node, (Type)null, cache).ToString();
				}
				catch (Exception)
				{
					propertyType = "InvalidProperty";
				}
				string itemClass;
				try
				{
					itemClass = ConfiguredLcmGenerator.GetCollectionItemClassAttribute(node);
				}
				catch (Exception)
				{
					itemClass = null;
				}
				lines.Add(Line(
					Path(node), node.FieldDescription, node.SubField, node.IsEnabled, node.IsCustomField, node.IsHeadWord, node.IsMainEntry,
					string.IsNullOrEmpty(node.CSSClassNameOverride) ? null : node.CSSClassNameOverride,
					Path(node.ReferencedNode),
					node.Children == null ? null : node.Children.Where(c => node.IsEnabled && ids.ContainsKey(c)).Select(c => c.DisplayLabel),
					CssGenerator.GetClassAttributeForConfig(node), ConfiguredLcmGenerator.GetClassNameAttributeForConfig(node), itemClass,
					ConfiguredLcmGenerator.IsBlockProperty(node), propertyType, Options(node.DictionaryNodeOptions)));
			}
			return lines;
		}

		/// <summary>
		/// The one line format both sides write. A node is named by its path of labels from its part (a shared item's
		/// path runs through the node that first refers to it), so a node missing on one side doesn't shift the others.
		/// </summary>
		public static string Line(string path, string field, string subField, bool enabled, bool custom, bool headword, bool mainEntry,
			string cssOverride, string referenced, IEnumerable<string> children, string classAttribute, string classNameAttribute,
			string itemClassAttribute, bool block, string propertyType, string options)
		{
			return $"«{path}» {field}{(subField == null ? "" : "." + subField)} enabled={enabled} custom={custom} headword={headword} " +
				$"main={mainEntry} override={cssOverride} referenced={referenced} " +
				$"children={{{(children == null ? "null" : string.Join("|", children))}}} class={classAttribute} classAttribute={classNameAttribute} " +
				$"item={itemClassAttribute} block={block} type={propertyType} options={options}";
		}

		public static string OptionsLine(string kind, string numberingStyle, string parentSenseNumberingStyle, bool numberEvenASingleSense,
			bool showSharedGrammarInfoFirst, bool paragraph, string listId, bool listAndPara, bool displayAbbreviations, IEnumerable<(string Id, bool Enabled)> options)
		{
			return $"{{{kind} numbering={numberingStyle} parentNumbering={parentSenseNumberingStyle} single={numberEvenASingleSense} " +
				$"sharedGrammar={showSharedGrammarInfoFirst} para={paragraph} list={listId} listAndPara={listAndPara} abbreviations={displayAbbreviations} " +
				$"[{string.Join(" ", options.Select(o => o.Id + (o.Enabled ? "+" : "-")))}]}}";
		}

		private static string Options(DictionaryNodeOptions options)
		{
			var none = Enumerable.Empty<(string, bool)>();
			switch (options)
			{
				case null:
					return null;
				case DictionaryNodeSenseOptions sense:
					return OptionsLine("sense", sense.NumberingStyle, sense.ParentSenseNumberingStyle, sense.NumberEvenASingleSense,
						sense.ShowSharedGrammarInfoFirst, sense.DisplayEachSenseInAParagraph, null, false, false, none);
				case DictionaryNodeListOptions list:
					return OptionsLine("list", null, null, false, false, (list as IParaOption)?.DisplayEachInAParagraph ?? false,
						list.ListId.ToString(), list is DictionaryNodeListAndParaOptions, false, List(list.Options));
				case DictionaryNodeWritingSystemOptions ws:
					return OptionsLine("writingSystem", null, null, false, false, (ws as IParaOption)?.DisplayEachInAParagraph ?? false,
						null, false, ws.DisplayWritingSystemAbbreviations, List(ws.Options));
				case DictionaryNodePictureOptions _:
					return OptionsLine("picture", null, null, false, false, false, null, false, false, none);
				case DictionaryNodeGroupingOptions grouping:
					return OptionsLine("grouping", null, null, false, false, grouping.DisplayEachInAParagraph, null, false, false, none);
				default:
					return OptionsLine(options.GetType().Name, null, null, false, false, false, null, false, false, none);
			}
		}

		private static IEnumerable<(string, bool)> List(List<DictionaryNodeListOptions.DictionaryNodeOption> options) =>
			(options ?? new List<DictionaryNodeListOptions.DictionaryNodeOption>()).Select(o => (o.Id, o.IsEnabled));

		private static bool KeptThoughDisabled(ConfigurableDictionaryNode node)
		{
			switch (node.FieldDescription)
			{
				case "VariantEntryTypesRS":
				case "ComplexEntryTypesRS":
				case "EntryTypes":
				case "OwningEntry":
					return true;
			}
			return node.CSSClassNameOverride == "headword-classified" || node.Label == "Copyright & License";
		}
	}
}
