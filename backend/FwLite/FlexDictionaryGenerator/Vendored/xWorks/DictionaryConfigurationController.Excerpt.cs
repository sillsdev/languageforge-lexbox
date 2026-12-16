// Excerpt of Src/xWorks/DictionaryConfigurationController.cs from FieldWorks (LGPL 2.1 or later), lines 156,206 860,1151 1213,1637 1721,1741.
// Only the static helpers the generator calls; the FLEx UI code around them is left out.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SIL.LCModel.Core.Cellar;
using SIL.LCModel.Core.WritingSystems;
using SIL.FieldWorks.Common.Controls;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.FieldWorks.Common.FwUtils;
using SIL.LCModel;
using SIL.LCModel.Application;
using SIL.LCModel.DomainImpl;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Infrastructure;
using XCore;

namespace SIL.FieldWorks.XWorks
{
	internal class DictionaryConfigurationController
	{
		/// <summary>
		/// Loads a List of configuration choices from default and projcet folders.
		/// Project-specific configurations override default configurations of the same (file)name.
		/// </summary>
		/// <param name="defaultPath"></param>
		/// <param name="projectPath"></param>
		/// <seealso cref="XhtmlDocView.GatherBuiltInAndUserConfigurations()"/>
		/// <returns>List of paths to configurations</returns>
		internal static List<string> ListDictionaryConfigurationChoices(string defaultPath, string projectPath)
		{
			var choices = new Dictionary<string, string>();
			foreach(var file in Directory.EnumerateFiles(defaultPath, "*" + DictionaryConfigurationModel.FileExtension))
			{
				choices[Path.GetFileNameWithoutExtension(file)] = file;
			}
			if(!Directory.Exists(projectPath))
			{
				Directory.CreateDirectory(projectPath);
			}
			else
			{
				foreach(var choice in Directory.EnumerateFiles(projectPath, "*" + DictionaryConfigurationModel.FileExtension))
				{
					choices[Path.GetFileNameWithoutExtension(choice)] = choice;
				}
			}
			return choices.Values.ToList();
		}

		/// <summary>
		/// Return dictionary configurations from default and project-specific paths, skipping default/shipped configurations that are
		/// superceded by project-specific configurations. Keys are labels, values are the models.
		/// </summary>
		public static Dictionary<string, DictionaryConfigurationModel> GetDictionaryConfigurationLabels(LcmCache cache, string defaultPath, string projectPath)
		{
			var configurationModels = GetDictionaryConfigurationModels(cache, defaultPath, projectPath);
			var labelToFileDictionary = new Dictionary<string, DictionaryConfigurationModel>();
			foreach(var model in configurationModels)
			{
				labelToFileDictionary[model.Label] = model;
			}
			return labelToFileDictionary;
		}

		public static List<DictionaryConfigurationModel> GetDictionaryConfigurationModels(LcmCache cache, string defaultPath, string projectPath)
		{
			var configurationPaths = ListDictionaryConfigurationChoices(defaultPath, projectPath);
			var configurationModels = configurationPaths.Select(path => new DictionaryConfigurationModel(path, cache)).ToList();
			configurationModels.Sort((lhs, rhs) => string.Compare(lhs.Label, rhs.Label, StringComparison.InvariantCulture));
			return configurationModels;
		}

		/// <summary>
		/// Link this node to a SharedItem to use its children. Returns true if this node is the first (Master) parent; false otherwise
		/// </summary>
		public static bool LinkReferencedNode(List<ConfigurableDictionaryNode> sharedItems, ConfigurableDictionaryNode node, string referenceItem)
		{
			node.ReferencedNode = sharedItems.FirstOrDefault(
				si => si.Label == referenceItem && si.FieldDescription == node.FieldDescription && si.SubField == node.SubField);
			if (node.ReferencedNode == null)
				throw new KeyNotFoundException(String.Format("Could not find Referenced Node named {0} for field {1}.{2}",
					referenceItem, node.FieldDescription, node.SubField));
			node.ReferenceItem = referenceItem;
			node.ReferencedNode.IsEnabled = true;
			if (node.ReferencedNode.Parent != null)
				return false;
			node.ReferencedNode.Parent = node;
			return true;
		}

		/// <summary>
		/// Allow other nodes to reference this node's children
		/// </summary>
		public static void ShareNodeAsReference(List<ConfigurableDictionaryNode> sharedItems, ConfigurableDictionaryNode node, string cssClass = null)
		{
			if (node.ReferencedNode != null)
				throw new InvalidOperationException(String.Format("Node {0} is already shared as {1}",
					DictionaryConfigurationMigrator.BuildPathStringFromNode(node), node.ReferenceItem ?? node.ReferencedNode.Label));
			if (node.Children == null || !node.Children.Any())
				return; // no point sharing Children there aren't any
			var dupItem = sharedItems.FirstOrDefault(item => item.FieldDescription == node.FieldDescription && item.SubField == node.SubField);
			if (dupItem != null)
			{
				var fullField = String.IsNullOrEmpty(node.SubField)
					? node.FieldDescription
					: String.Format("{0}.{1}", node.FieldDescription, node.SubField);
				MessageBoxUtils.Show(String.Format(xWorksStrings.InadvisableToShare,
					node.DisplayLabel, fullField, DictionaryConfigurationMigrator.BuildPathStringFromNode(dupItem.Parent)));
				return;
			}

			// ENHANCE (Hasso) 2016.03: enforce that the specified node is part of *this* model (incl shared items)
			var key = String.IsNullOrEmpty(node.ReferenceItem) ? String.Format("Shared{0}", node.Label) : node.ReferenceItem;
			cssClass = String.IsNullOrEmpty(cssClass) ? String.Format("shared{0}", CssGenerator.GetClassAttributeForConfig(node)) : cssClass.ToLowerInvariant();
			// Ensure the shared node's Label and CSSClassNameOverride are both unique within this Configuration
			if (sharedItems.Any(item => item.Label == key || item.CSSClassNameOverride == cssClass))
			{
				throw new ArgumentException(String.Format("A SharedItem already exists with the Label '{0}' or the class '{1}'", key, cssClass));
			}
			var sharedItem = new ConfigurableDictionaryNode
			{
				Label = key,
				CSSClassNameOverride = cssClass,
				FieldDescription = node.FieldDescription,
				SubField = node.SubField,
				Parent = node,
				Children = node.Children, // ENHANCE (Hasso) 2016.03: deep-clone so that unshared changes are not lost? Or only on share-with?
				IsEnabled = true // shared items are always enabled (for configurability)
			};
			foreach (var child in sharedItem.Children)
				child.Parent = sharedItem;
			sharedItems.Add(sharedItem);
			node.ReferenceItem = key;
			node.ReferencedNode = sharedItem;
			node.Children = null; // For now, we expect that nodes have ReferencedChildren NAND direct Children.
			// ENHANCE pH 2016.04: if we ever allow nodes to have both Referenced and direct Children, all DC-model-sync code will need to change.
		}

		#region ModelSynchronization
		public static void MergeTypesIntoDictionaryModel(DictionaryConfigurationModel model, LcmCache cache)
		{
			var complexTypes = new HashSet<Guid>();
			foreach (var pos in cache.LangProject.LexDbOA.ComplexEntryTypesOA.ReallyReallyAllPossibilities)
				complexTypes.Add(pos.Guid);
			complexTypes.Add(XmlViewsUtils.GetGuidForUnspecifiedComplexFormType());
			var variantTypes = new HashSet<Guid>();
			foreach (var pos in cache.LangProject.LexDbOA.VariantEntryTypesOA.ReallyReallyAllPossibilities)
				variantTypes.Add(pos.Guid);
			variantTypes.Add(XmlViewsUtils.GetGuidForUnspecifiedVariantType());
			var referenceTypes = new HashSet<Guid>();
			if (cache.LangProject.LexDbOA.ReferencesOA != null)
			{
				foreach (var pos in cache.LangProject.LexDbOA.ReferencesOA.PossibilitiesOS)
				{
					referenceTypes.Add(pos.Guid);
				}
			}
			var noteTypes = new HashSet<Guid>();
			if (cache.LangProject.LexDbOA.ExtendedNoteTypesOA != null)
			{
				noteTypes = new HashSet<Guid>(cache.LangProject.LexDbOA.ExtendedNoteTypesOA.ReallyReallyAllPossibilities.Select(pos => pos.Guid))
				{
					XmlViewsUtils.GetGuidForUnspecifiedExtendedNoteType()
				};
			}
			foreach (var part in model.PartsAndSharedItems)
			{
				FixTypeListOnNode(part, complexTypes, variantTypes, referenceTypes, noteTypes, model.IsHybrid, cache);
			}
		}

		private static void FixTypeListOnNode(ConfigurableDictionaryNode node,
			HashSet<Guid> complexTypes, HashSet<Guid> variantTypes, HashSet<Guid> referenceTypes, HashSet<Guid> noteTypes,
			bool isHybrid, LcmCache cache)
		{
			var listOptions = node.DictionaryNodeOptions as DictionaryNodeListOptions;
			if (listOptions != null)
			{
				switch (listOptions.ListId)
				{
					case DictionaryNodeListOptions.ListIds.None:
						break;
					case DictionaryNodeListOptions.ListIds.Complex:
						FixOptionsAccordingToCurrentTypes(listOptions.Options, complexTypes, node, false, cache);
						break;
					case DictionaryNodeListOptions.ListIds.Variant:
						FixOptionsAccordingToCurrentTypes(listOptions.Options, variantTypes, node,
							IsFilteringInflectionalVariantTypes(node, isHybrid), cache);
						break;
					case DictionaryNodeListOptions.ListIds.Entry:
						FixOptionsAccordingToCurrentTypes(listOptions.Options, referenceTypes, node, false, cache);
						break;
					case DictionaryNodeListOptions.ListIds.Sense:
						FixOptionsAccordingToCurrentTypes(listOptions.Options, referenceTypes, node, false, cache);
						break;
					case DictionaryNodeListOptions.ListIds.Minor:
						Guid[] complexAndVariant = complexTypes.Union(variantTypes).ToArray();
						FixOptionsAccordingToCurrentTypes(listOptions.Options, complexAndVariant, node, false, cache);
						break;
					case DictionaryNodeListOptions.ListIds.Note:
						FixOptionsAccordingToCurrentTypes(listOptions.Options, noteTypes, node, false, cache);
						break;
					default:
						System.Diagnostics.Debug.Fail("Unhandled List Type: " + listOptions.ListId);
						break;
				}
			}

			//Recurse into child nodes and fix the type lists on them
			if (node.Children != null)
			{
				foreach (var child in node.Children)
					FixTypeListOnNode(child, complexTypes, variantTypes, referenceTypes, noteTypes, isHybrid, cache);
			}
		}

		/// <summary>Called on nodes with Variant options to determine whether they are sharing Variants with a sibling</summary>
		private static bool IsFilteringInflectionalVariantTypes(ConfigurableDictionaryNode node, bool isHybrid)
		{
			if (!isHybrid)
				return false;
			if (node.IsDuplicate)
				return true;
			var siblings = node.ReallyReallyAllSiblings;
			// check whether this node has a duplicate, most likely "Variants (Inflectional Variants)"
			return siblings != null && siblings.Any(sib => sib.FieldDescription == node.FieldDescription);
		}

		private static void FixOptionsAccordingToCurrentTypes(List<DictionaryNodeListOptions.DictionaryNodeOption> options,
			ICollection<Guid> possibilities, ConfigurableDictionaryNode node, bool filterInflectionalVariantTypes, LcmCache cache)
		{
			var isDuplicate = node.IsDuplicate;
			var currentGuids = new HashSet<Guid>();
			foreach (var opt in options)
			{
				Guid guid;
				if (Guid.TryParse(opt.Id, out guid))	// can be empty string
					currentGuids.Add(guid);
			}

			if (filterInflectionalVariantTypes)
			{
				foreach (var custVariantType in possibilities.Where(type => !currentGuids.Contains(type)))
				{
					//Variants without any type are not Inflectional
					var showCustomVariant = (custVariantType != XmlViewsUtils.GetGuidForUnspecifiedVariantType()
							&& cache.ServiceLocator.GetObject(custVariantType) is ILexEntryInflType)
						^ !isDuplicate;

					// add new custom variant types disabled for the original and enabled for the inflectional variants copy
					options.Add(new DictionaryNodeListOptions.DictionaryNodeOption
					{
						Id = custVariantType.ToString(),
						IsEnabled = showCustomVariant
					});
				}
			}
			else
			{
				// add types that do not exist already
				foreach (var pos in possibilities)
				{
					if (options.Any(x => x.Id == pos.ToString() + ":f" || x.Id == pos.ToString() + ":r"))
						continue;
					var lexRelType =
						(ILexRefType) cache.LangProject.LexDbOA.ReferencesOA?.ReallyReallyAllPossibilities.FirstOrDefault(x =>
							x.Guid == pos);
					if (lexRelType != null)
					{
						if (LexRefTypeTags.IsAsymmetric((LexRefTypeTags.MappingTypes)lexRelType.MappingType))
						{
							options.Add(new DictionaryNodeListOptions.DictionaryNodeOption
							{
								Id = pos.ToString() + ":f",
								IsEnabled = !isDuplicate
							});

							options.Add(new DictionaryNodeListOptions.DictionaryNodeOption
							{
								Id = pos.ToString() + ":r",
								IsEnabled = !isDuplicate
							});
						}
						else if (!currentGuids.Contains(pos))
							options.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = pos.ToString(), IsEnabled = !isDuplicate });
					}
					else if (!currentGuids.Contains(pos))
						options.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = pos.ToString(), IsEnabled = !isDuplicate });
				}
			}

			// remove options that no longer exist
			for (var i = options.Count - 1; i >= 0; --i)
			{
				Guid guid;
				// Truncate any :r or :f from the end of the guid
				var isValidGuid = Guid.TryParse(options[i].Id.Substring(0, Math.Min(options[i].Id.Length, 36)), out guid);
				if (!isValidGuid || !possibilities.Contains(guid))
					options.RemoveAt(i); //Guid was invalid, or not present in the current possibilities
			}
		}

		public static void EnsureValidStylesInModel(DictionaryConfigurationModel model, LcmCache cache)
		{
			var styles = cache.LangProject.StylesOC.ToDictionary(style => style.Name);
			foreach (var part in model.PartsAndSharedItems)
			{
				if (part.IsMainEntry && String.IsNullOrEmpty(part.Style))
					part.Style = "Dictionary-Normal";
				EnsureValidStylesInConfigNodes(part, styles);
			}
		}

		public static void EnsureValidNumberingStylesInModel(IEnumerable<ConfigurableDictionaryNode> nodes)
		{
			DictionaryConfigurationMigrator.PerformActionOnNodes(nodes, n =>
			{
				var options = n.DictionaryNodeOptions as DictionaryNodeSenseOptions;
				if (options != null && options.NumberingStyle == "%O")
				{
					options.NumberingStyle = "%d";
				}
			});
		}

		public static void UpdateWritingSystemInModel(DictionaryConfigurationModel model, LcmCache cache)
		{
			foreach (var part in model.PartsAndSharedItems)
			{
				UpdateWritingSystemInConfigNodes(part, cache);
			}
		}

		private static void UpdateWritingSystemInConfigNodes(ConfigurableDictionaryNode node, LcmCache cache)
		{
			if (node.DictionaryNodeOptions is DictionaryNodeWritingSystemOptions)
				UpdateWsOptions((DictionaryNodeWritingSystemOptions)node.DictionaryNodeOptions, cache);

			if (node.Children == null)
				return;

			foreach (var child in node.Children)
				UpdateWritingSystemInConfigNodes(child, cache);
		}

		public static string GetWsDefaultName(string wsType)
		{
			switch (wsType)
			{
				case "analysis":
					return xWorksStrings.ksDefaultAnalysis;
				case "vernacular":
					return xWorksStrings.ksDefaultVernacular;
				case "pronunciation":
					return xWorksStrings.ksDefaultPronunciation;
				case "reversal":
					return xWorksStrings.ksCurrentReversal;
				case "analysis vernacular":
					return xWorksStrings.ksBestAnalOrVern;
				default:	// "vernacular analysis"
					return xWorksStrings.ksBestVernOrAnal;
			}
		}


		/// <summary>Check for added or removed Writing Systems. Doesn't touch Magic WS's, which never change.</summary>
		public static List<DictionaryNodeListOptions.DictionaryNodeOption> UpdateWsOptions(DictionaryNodeWritingSystemOptions wsOptions, LcmCache cache)
		{
			var availableWSs = GetCurrentWritingSystems(wsOptions.WsType, cache);
			int magicId;
			// Add any new WS's to the end of the list
			wsOptions.Options.AddRange(availableWSs.Where(availWs => !int.TryParse(availWs.Id, out magicId) && wsOptions.Options.All(opt => opt.Id != availWs.Id)));
			// Remove any WS's that are no longer available in the project
			for (var i = wsOptions.Options.Count - 1; i >= 0; --i)
			{
				if (availableWSs.All(opt => opt.Id != wsOptions.Options[i].Id) &&
					WritingSystemServices.GetMagicWsIdFromName(wsOptions.Options[i].Id) == 0)
				{
					// If Enabled, then add it to availableWSs.
					if (wsOptions.Options[i].IsEnabled)
					{
						availableWSs.Add(wsOptions.Options[i]);
					}
					// If not Enabled, then remove it from wsOptions.Options.
					else
					{
						wsOptions.Options.RemoveAt(i);
					}
				}
			}
			// ensure at least one is enabled (default to the first, which is always Magic)
			if (wsOptions.Options.All(o => !o.IsEnabled))
				wsOptions.Options[0].IsEnabled = true;
			return availableWSs;
		}

		/// <summary>
		/// Return the current writing systems for a given writing system type as a list of DictionaryNodeOption objects
		/// </summary>
		public static List<DictionaryNodeListOptions.DictionaryNodeOption> GetCurrentWritingSystems(DictionaryNodeWritingSystemOptions.WritingSystemType wsType, LcmCache cache)
		{
			var wsList = new List<DictionaryNodeListOptions.DictionaryNodeOption>();
			switch (wsType)
			{
				case DictionaryNodeWritingSystemOptions.WritingSystemType.Vernacular:
					wsList.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = WritingSystemServices.kwsVern.ToString() });
					wsList.AddRange(cache.ServiceLocator.WritingSystems.VernacularWritingSystems.Select(
							ws => new DictionaryNodeListOptions.DictionaryNodeOption { Id = ws.Id }));
					break;
				case DictionaryNodeWritingSystemOptions.WritingSystemType.Analysis:
					wsList.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = WritingSystemServices.kwsAnal.ToString() });
					wsList.AddRange(cache.ServiceLocator.WritingSystems.AnalysisWritingSystems.Select(
							ws => new DictionaryNodeListOptions.DictionaryNodeOption { Id = ws.Id }));
					break;
				case DictionaryNodeWritingSystemOptions.WritingSystemType.Both:
					wsList.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = WritingSystemServices.kwsVern.ToString() });
					wsList.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = WritingSystemServices.kwsAnal.ToString() });
					wsList.AddRange(cache.ServiceLocator.WritingSystems.VernacularWritingSystems.Select(
							ws => new DictionaryNodeListOptions.DictionaryNodeOption { Id = ws.Id }));
					wsList.AddRange(cache.ServiceLocator.WritingSystems.AnalysisWritingSystems.Select(
							ws => new DictionaryNodeListOptions.DictionaryNodeOption { Id = ws.Id }));
					break;
				case DictionaryNodeWritingSystemOptions.WritingSystemType.Pronunciation:
					wsList.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = WritingSystemServices.kwsPronunciation.ToString() });
					wsList.AddRange(cache.ServiceLocator.WritingSystems.CurrentPronunciationWritingSystems.Select(
							ws => new DictionaryNodeListOptions.DictionaryNodeOption { Id = ws.Id }));
					break;
				case DictionaryNodeWritingSystemOptions.WritingSystemType.Reversal:
					wsList.Add(new DictionaryNodeListOptions.DictionaryNodeOption { Id = WritingSystemServices.kwsReversalIndex.ToString() });
					wsList.AddRange(cache.ServiceLocator.WritingSystems.AnalysisWritingSystems.Select(
							ws => new DictionaryNodeListOptions.DictionaryNodeOption { Id = ws.Id }));
					break;
			}
			return wsList;
		}

		private static void EnsureValidStylesInConfigNodes(ConfigurableDictionaryNode node, Dictionary<string, IStStyle> styles)
		{
			if (!String.IsNullOrEmpty(node.Style) && !styles.ContainsKey(node.Style))
				node.Style = null;
			if (node.DictionaryNodeOptions != null)
				EnsureValidStylesInNodeOptions(node, styles);
			if (node.Children == null)
				return;
			foreach (var child in node.Children)
				EnsureValidStylesInConfigNodes(child, styles);
		}

		private static void EnsureValidStylesInNodeOptions(ConfigurableDictionaryNode node, Dictionary<string, IStStyle> styles)
		{
			var options = node.DictionaryNodeOptions;
			var senseOptions = options as DictionaryNodeSenseOptions;
			if (senseOptions != null)
			{
				if (!String.IsNullOrEmpty(senseOptions.NumberStyle) && !styles.ContainsKey(senseOptions.NumberStyle))
					senseOptions.NumberStyle = null;
				return;
			}
			var paraOptions = options as IParaOption;
			var nodeStyle = node.Style;
			if (paraOptions != null && !String.IsNullOrEmpty(nodeStyle))
			{
				// Everywhere else we're deleting styles from nodes if the styles dictionary doesn't contain it.
				// Do the same here.
				if (!styles.ContainsKey(nodeStyle))
				{
					node.Style = null;
					return;
				}
				if (paraOptions.DisplayEachInAParagraph)
				{
					node.StyleType = ConfigurableDictionaryNode.StyleTypes.Paragraph;
					if (!IsParagraphStyle(nodeStyle, styles))
						node.Style = null;
				}
				else
				{
					node.StyleType = ConfigurableDictionaryNode.StyleTypes.Character;
					if (IsParagraphStyle(nodeStyle, styles))
						node.Style = null;
				}
			}
		}

		private static bool IsParagraphStyle(string styleName, Dictionary<string, IStStyle> styles)
		{
			var style = styles[styleName];
			return style.Type == StyleType.kstParagraph;
		}

		public static List<string> GetAllPublications(LcmCache cache)
		{
			return cache.LangProject.LexDbOA.PublicationTypesOA.PossibilitiesOS.Select(p => p.Name.BestAnalysisAlternative.Text).ToList();
		}

		public static void FilterInvalidPublicationsFromModel(DictionaryConfigurationModel model, LcmCache cache)
		{
			if (model.Publications == null || !model.Publications.Any())
				return;
			var allPossibilities = cache.LangProject.LexDbOA.PublicationTypesOA.PossibilitiesOS.ToList();
			var allPossiblePublicationsInAllWs = new HashSet<string>();
			foreach (var possibility in allPossibilities)
				foreach (var ws in cache.ServiceLocator.WritingSystems.CurrentAnalysisWritingSystems.Handles())
					allPossiblePublicationsInAllWs.Add(possibility.Name.get_String(ws).Text);
			model.Publications = model.Publications.Where(allPossiblePublicationsInAllWs.Contains).ToList();
		}

		public static void MergeCustomFieldsIntoDictionaryModel(DictionaryConfigurationModel model, LcmCache cache)
		{
			// Detect a bad configuration file and report it in an intelligable way. We generated bad configs before the migration code was cleaned up
			// This is only expected to happen to our testers, we don't need to recover, just inform the testers.
			var badPart = model.Parts.FirstOrDefault(part => part.FieldDescription == null);
			if (badPart != null)
			{
				throw new ApplicationException(String.Format(
					"{0} is corrupt. {1} has no FieldDescription. Deleting this configuration file may fix the problem.",
					model.FilePath, badPart.Label));
			}
			MergeCustomFieldsIntoDictionaryModel(cache, model.PartsAndSharedItems);
		}

		/// <summary>
		/// This helper method is used to recurse into all of the configuration nodes in a DictionaryModel and merge the custom fields
		/// in each ConfigurableDictionaryNode with those defined in the FieldWorks model according to the metadata cache.
		/// </summary>
		private static void MergeCustomFieldsIntoDictionaryModel(LcmCache cache, IEnumerable<ConfigurableDictionaryNode> configurationList)
		{
			if(configurationList == null)
				return;
			// Gather up the custom fields and map them by type name
			var classToCustomFields = BuildCustomFieldMap(cache);
			// Custom fields don't need to have their children merged; skip those
			foreach(var configNode in configurationList.Where(node => !node.IsCustomField))
			{
				var lookupClass = GetLookupClassForCustomFieldParent(configNode, cache);
				if(lookupClass != null)
				{
					var fieldsForType = GetCustomFieldsForType(cache, lookupClass, classToCustomFields);
					MergeCustomFieldLists(configNode, fieldsForType);
				}
				// recurse into the rest of the dictionary model
				MergeCustomFieldsIntoDictionaryModel(cache, configNode.Children);
			}
		}

		public static string GetLookupClassForCustomFieldParent(ConfigurableDictionaryNode parent, LcmCache cache)
		{
			Type unneeded;
			// The class that contains the type information for the field we are inspecting
			var lookupClass = ConfiguredLcmGenerator.GetTypeForConfigurationNode(parent, cache, out unneeded);
			// If the node describes a collection we may want to add the custom field node if the collection is of
			// the type that the field is added to. (e.g. Senses, ExampleSentences)
			if(ConfiguredLcmGenerator.GetPropertyTypeForConfigurationNode(parent, cache) ==
				ConfiguredLcmGenerator.PropertyType.CollectionType)
			{
				if(lookupClass.IsGenericType)
				{
					lookupClass = lookupClass.GetGenericArguments()[0];
				}
			}
			return lookupClass == null ? null : lookupClass.Name;
		}

		/// <summary>
		/// This method will generate a mapping between the class name (and interface name)
		/// and each custom field in the model associated with that class.
		/// </summary>
		public static Dictionary<string, List<int>> BuildCustomFieldMap(LcmCache cache)
		{
			var metaDataCache = (IFwMetaDataCacheManaged)cache.MetaDataCacheAccessor;
			var classToCustomFields = new Dictionary<string, List<int>>();
			var fieldIds = metaDataCache.GetFieldIds();
			var customFieldIds = fieldIds.Where(metaDataCache.IsCustom);
			foreach(var customFieldId in customFieldIds)
			{
				var cfOwnerClassName = metaDataCache.GetOwnClsName(customFieldId);
				// Also generate a mapping for the corresponding FDO interface (metadata does not contain this)
				var cfOwnerInterfaceName = cfOwnerClassName.Insert(0, "I");
				// Map the class name and then the interface name to the custom field id list
				if (classToCustomFields.ContainsKey(cfOwnerClassName))
					classToCustomFields[cfOwnerClassName].Add(customFieldId);
				else
				{
					classToCustomFields[cfOwnerInterfaceName] = classToCustomFields[cfOwnerClassName] = new List<int> { customFieldId };
					if (cfOwnerClassName == "LexEntry")
						classToCustomFields["ILexEntryRef"] = classToCustomFields["LexEntryRef"] = classToCustomFields["LexEntry"];
				}
			}
			var senseOrEntryFields = new List<int>();
			if (classToCustomFields.ContainsKey("LexSense"))
				senseOrEntryFields.AddRange(classToCustomFields["LexSense"]);
			if (classToCustomFields.ContainsKey("LexEntry"))
				senseOrEntryFields.AddRange(classToCustomFields["LexEntry"]);
			if (senseOrEntryFields.Any())
				classToCustomFields["SenseOrEntry"] = classToCustomFields["ISenseOrEntry"] = senseOrEntryFields;
			return classToCustomFields;
		}

		private static void MergeCustomFieldLists(ConfigurableDictionaryNode parent, List<ConfigurableDictionaryNode> customFieldNodes)
		{
			// If parent has Referenced Children, return; fields will be merged under the Shared Item.
			// If the node is set to hide the custom fields then we will not merge the nodes (but we continue to recurse to its children)
			if (parent.ReferenceItem != null || parent.HideCustomFields)
				return;

			// Set the parent on the customFieldNodes (needed for Contains and to make any new fields valid when added)
			foreach(var customField in customFieldNodes)
			{
				customField.Parent = parent;
			}

			// customFieldNodes has one node representing each customField. These fields might be duplicated
			// in the parent or in its group (each with different LabelSuffix). So, make a copy of customFieldNodes,
			// that we will remove custom fields from, to determine if there are any custom fields that need to be
			// added to parent. (LT-21310).
			List<ConfigurableDictionaryNode> customFieldNodesToAddToParent = new List<ConfigurableDictionaryNode>(customFieldNodes);

			if (parent.Children == null)
				parent.Children = new List<ConfigurableDictionaryNode>();
			else
			{
				MergeCustomFieldLists(parent.Children, customFieldNodes, customFieldNodesToAddToParent);
				// If we have children, through the children and grouped children, removing any custom fields that no longer exist.
				foreach (var group in parent.Children.Where(child => child.DictionaryNodeOptions is DictionaryNodeGroupingOptions && child.Children != null))
				{
					// Set the parent on the customFieldNodes (for Contains)
					foreach(var customField in customFieldNodes)
						customField.Parent = group;
					MergeCustomFieldLists(group.Children, customFieldNodes, customFieldNodesToAddToParent);
				}
				// Set the parent back on the customFieldNodes (for when new fields are added)
				foreach(var customField in customFieldNodes)
					customField.Parent = parent;
			}

			// Add any custom fields that didn't already exist in the children (at the end).
			parent.Children.AddRange(customFieldNodesToAddToParent);
		}

		private static void MergeCustomFieldLists(List<ConfigurableDictionaryNode> existingNodes, List<ConfigurableDictionaryNode> customFieldNodes, List<ConfigurableDictionaryNode> customFieldNodesToAddToParent)
		{
			// Traverse through the existing nodes from end to beginning, removing any custom fields that no longer exist.
			for (var i = existingNodes.Count - 1; i >= 0; --i)
			{
				var configNode = existingNodes[i];
				if (!configNode.IsCustomField)
					continue;
				if (!customFieldNodes.Any(k => k.Label == configNode.Label))
				{
					existingNodes.Remove(configNode); // field no longer exists
				}
				else
				{
					// We don't want to add a custom field to the parent if the custom field is used in
					// a child (even if that child uses a custom field with a LabelSuffix).
					// Since the Equals() method on ConfigurableDictionaryNode compares the LabelSuffix
					// (along with Label and FieldDescription), calling Remove() will not remove a custom
					// field if configNode contains a LabelSuffix. So use our own remove code.
					customFieldNodesToAddToParent.RemoveAll(x =>
						((x.Label == configNode.Label) && (x.FieldDescription == configNode.FieldDescription)));
				}
			}
		}

		/// <summary>
		/// Generate a list of ConfigurableDictionaryNode objects to represent each custom field of the given type.
		/// </summary>
		/// <param name="cache"></param>
		/// <param name="className"></param>
		/// <param name="customFieldMap">existing custom field map for performance, method will build one if none given</param>
		public static List<ConfigurableDictionaryNode> GetCustomFieldsForType(LcmCache cache, string className,
			Dictionary<string, List<int>> customFieldMap = null)
		{
			customFieldMap = customFieldMap ?? BuildCustomFieldMap(cache);
			if (!customFieldMap.ContainsKey(className))
				return new List<ConfigurableDictionaryNode>();

			var customFieldList = new List<ConfigurableDictionaryNode>();
			var metaDataCache = (IFwMetaDataCacheManaged)cache.MetaDataCacheAccessor;
			var isEntryRefType = className.EndsWith("EntryRef");
			foreach(var field in customFieldMap[className])
			{
				var configNode = new ConfigurableDictionaryNode
				{
					Label = metaDataCache.GetFieldLabel(field),
					IsCustomField = true,
					Before = " ",
					IsEnabled = false,
					// Custom fields in the Map under LexEntryRef are actually LexEntry CustomFields; look for them under OwningEntry
					FieldDescription = isEntryRefType ? "OwningEntry" : metaDataCache.GetFieldName(field),
					SubField = isEntryRefType ? metaDataCache.GetFieldName(field) : null,
					DictionaryNodeOptions = BuildOptionsForType(metaDataCache, field)
				};
				var listId = metaDataCache.GetFieldListRoot(field);
				if(listId != Guid.Empty)
				{
					AddFieldsForPossibilityList(configNode);
				}
				customFieldList.Add(configNode);
			}
			return customFieldList;
		}

		/// <summary>
		/// Add configuration nodes for all properties that we want to enable a user to display for a custom
		/// PossibilityList field. (Currently Name and Abbreviation)
		/// </summary>
		/// <remarks>
		/// We need this for migrating configurations of custom fields as well as for creating a configuration
		/// from scratch for a new custom field.
		/// </remarks>
		internal static void AddFieldsForPossibilityList(ConfigurableDictionaryNode configNode)
		{
			configNode.Children = new List<ConfigurableDictionaryNode>
			{
				new ConfigurableDictionaryNode
				{
					Label = "Name",
					FieldDescription = "Name",
					DictionaryNodeOptions = BuildWsOptionsForWsType("analysis"),
					Parent = configNode,
					IsCustomField = false // the parent node may be for a custom field, but this node is for a standard CmPossibility field
				},
				new ConfigurableDictionaryNode
				{
					Label = "Abbreviation",
					FieldDescription = "Abbreviation",
					DictionaryNodeOptions = BuildWsOptionsForWsType("analysis"),
					Parent = configNode,
					IsCustomField = false // the parent node may be for a custom field, but this node is for a standard CmPossibility field
				}
			};
		}

		private static DictionaryNodeOptions BuildOptionsForType(IFwMetaDataCacheManaged metaDataCache, int fieldId)
		{
			var fieldType = metaDataCache.GetFieldType(fieldId);
			switch(fieldType)
			{
				case (int)CellarPropertyType.MultiString:
				case (int)CellarPropertyType.MultiUnicode:
				{
					var wsTypeId = WritingSystemServices.GetMagicWsNameFromId(metaDataCache.GetFieldWs(fieldId));
					return BuildWsOptionsForWsType(wsTypeId);
				}
				case (int)CellarPropertyType.OwningCollection:
				case (int)CellarPropertyType.OwningSequence:
				case (int)CellarPropertyType.ReferenceCollection:
				case (int)CellarPropertyType.ReferenceSequence:
					return new DictionaryNodeListOptions();
			}
			return null;
		}

		private static DictionaryNodeOptions BuildWsOptionsForWsType(string wsTypeId)
		{
			var wsOptions = new DictionaryNodeWritingSystemOptions
			{
				WsType = GetWsTypeFromMagicWsName(wsTypeId),
				Options = { new DictionaryNodeListOptions.DictionaryNodeOption { Id = wsTypeId, IsEnabled = true } },
			};
			return wsOptions;
		}

		#endregion ModelSynchronization

		public static void EnableNodeAndDescendants(ConfigurableDictionaryNode node)
		{
			SetIsEnabledForSubTree(node, true);
		}

		public static void DisableNodeAndDescendants(ConfigurableDictionaryNode node)
		{
			SetIsEnabledForSubTree(node, false);
		}

		private static void SetIsEnabledForSubTree(ConfigurableDictionaryNode node, bool isEnabled)
		{
			if(node == null)
				return;
			node.IsEnabled = isEnabled;
			if(node.Children != null)
			{
				foreach(var child in node.Children)
				{
					SetIsEnabledForSubTree(child, isEnabled);
				}
			}
		}


		public static DictionaryNodeWritingSystemOptions.WritingSystemType GetWsTypeFromMagicWsName(string wsType)
		{
			switch (wsType)
			{
				case "best analysis":
				case "all analysis":
				case "analysis":
				case "analysisform": return DictionaryNodeWritingSystemOptions.WritingSystemType.Analysis;
				case "best vernacular":
				case "all vernacular":
				case "vernacular": return DictionaryNodeWritingSystemOptions.WritingSystemType.Vernacular;
				case "vernacular analysis":
				case "analysis vernacular":
				case "best vernoranal":
				case "best analorvern":
				case "vernoranal": return DictionaryNodeWritingSystemOptions.WritingSystemType.Both;
				case "pronunciation": return DictionaryNodeWritingSystemOptions.WritingSystemType.Pronunciation;
				case "reversal": return DictionaryNodeWritingSystemOptions.WritingSystemType.Reversal;
				default: throw new ArgumentException(String.Format("Unknown writing system type {0}", wsType), wsType);
			}
		}

	}
}
