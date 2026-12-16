// Stand-ins for the FLEx application types that the vendored generator code names.
// Each one does the least that the generator needs outside FLEx. FieldWorks draft PR 1259 plans to
// remove these dependencies upstream; when the generator ships in liblcm this whole folder goes.

using System;
using System.Collections.Generic;
using System.IO;
using Icu.Collation;
using SIL.LCModel;
using SIL.LCModel.DomainServices;

namespace XCore
{
	public interface IPropertyRetriever
	{
		T GetValue<T>(string name);
		T GetValue<T>(string name, T defaultValue);
		string GetStringProperty(string name, string defaultValue);
		bool GetBoolProperty(string name, bool defaultValue);
	}

	/// <summary>In FLEx, a bag of application state. Here, a dictionary holding the cache, the stylesheet and the chosen publication.</summary>
	public class PropertyTable : IPropertyRetriever
	{
		private readonly Dictionary<string, object> m_values = new Dictionary<string, object>();

		public void SetProperty(string name, object value, bool doBroadcastIfChanged = false)
		{
			lock (m_values) m_values[name] = value;
		}

		public void RemoveProperty(string name)
		{
			lock (m_values) m_values.Remove(name);
		}

		public T GetValue<T>(string name) => GetValue(name, default(T));

		public T GetValue<T>(string name, T defaultValue)
		{
			lock (m_values)
				return m_values.TryGetValue(name, out var value) && value is T typed ? typed : defaultValue;
		}

		public string GetStringProperty(string name, string defaultValue) => GetValue(name, defaultValue);
		public bool GetBoolProperty(string name, bool defaultValue) => GetValue(name, defaultValue);
	}

	public class ReadOnlyPropertyTable : IPropertyRetriever
	{
		private readonly PropertyTable m_propertyTable;
		public ReadOnlyPropertyTable(PropertyTable propertyTable) { m_propertyTable = propertyTable; }
		public T GetValue<T>(string name) => m_propertyTable.GetValue<T>(name);
		public T GetValue<T>(string name, T defaultValue) => m_propertyTable.GetValue(name, defaultValue);
		public string GetStringProperty(string name, string defaultValue) => m_propertyTable.GetStringProperty(name, defaultValue);
		public bool GetBoolProperty(string name, bool defaultValue) => m_propertyTable.GetBoolProperty(name, defaultValue);
	}

	public class Mediator { }
}

namespace System.Web.UI.WebControls
{
	public enum HorizontalAlign { NotSet = 0, Left = 1, Center = 2, Right = 3, Justify = 4 }
}

// Namespaces the vendored files import and no longer use anything from.
namespace System.Runtime.Remoting.Messaging { }
namespace System.Configuration { }
namespace SIL.FieldWorks.FwCoreDlgControls { }
namespace SIL.FieldWorks.XWorks.DictionaryDetailsView { }
namespace SIL.FieldWorks.Common.Framework { }

namespace SIL.FieldWorks.Common.Widgets
{
	public static class FontHeightAdjuster
	{
		public const string StyleSheetProperty = "FlexDictionaryGeneratorStyleSheet";

		/// <summary>FLEx digs the stylesheet out of its main window. We put it in the property table ourselves.</summary>
		public static LcmStyleSheet StyleSheetFromPropertyTable(XCore.IPropertyRetriever propertyTable)
		{
			return propertyTable.GetValue<LcmStyleSheet>(StyleSheetProperty);
		}
	}
}

namespace SIL.FieldWorks.Common.FwUtils
{
	public static class FwUtils
	{
		public static Collator GetCollatorForWs(string sWs)
		{
			try
			{
				return Collator.Create(new Icu.Locale(sWs).Name);
			}
			catch (Exception)
			{
				return null;
			}
		}
	}

	/// <summary>FLEx's interface-string localizer. The generator runs with the labels as written.</summary>
	public class StringTable
	{
		public string LocalizeAttributeValue(string sValue) => sValue;
	}

	public enum SaveFile { DoesNotExist, NotIdenticalExists, IdenticalExists }

	/// <summary>Never reached: the generator runs with file copying off.</summary>
	public static class WavConverter
	{
		public static SaveFile AlreadyExists(string source, string destination) => throw new NotSupportedException();
		public static void WavToMp3(string source, string destination) => throw new NotSupportedException();
	}

	public static class FwDirectoryFinder
	{
		/// <summary>Folder holding the shipped default configurations, copied beside this assembly at build.</summary>
		public static string DefaultConfigurations => Path.Combine(AppContext.BaseDirectory, "DefaultConfigurations");
		public static string FlexFolder => AppContext.BaseDirectory;
	}
}

namespace SIL.FieldWorks.Common.Controls
{
	public static class XmlViewsUtils
	{
		// Values from FieldWorks Src/Common/Controls/XMLViews/XmlViewsUtils.cs.
		public static Guid GetGuidForUnspecifiedComplexFormType() => new Guid("a0000000-dd15-4a03-9032-b40faaa9a754");
		public static Guid GetGuidForUnspecifiedVariantType() => new Guid("b0000000-c40e-433e-80b5-31da08771344");
		public static Guid GetGuidForUnspecifiedExtendedNoteType() => new Guid("c0000000-dd15-4a03-9032-b40faaa9a754");
	}
}

namespace SIL.FieldWorks.FdoUi
{
	public static class ReversalIndexEntryUi
	{
		public static Guid GetObjectGuidIfValid(XCore.PropertyTable propertyTable, string key)
		{
			var sGuid = propertyTable.GetStringProperty(key, "");
			return Guid.TryParse(sGuid, out var guid) ? guid : Guid.Empty;
		}
	}
}

namespace SIL.FieldWorks.XWorks
{
	/// <summary>
	/// In FLEx, the list controller behind the dictionary view: it knows the entries, their filter and sort.
	/// The generator only asks it whether the list is sorted by headword, which it always is here.
	/// </summary>
	public class RecordClerk
	{
		public string SortName { get; set; } = "Headword";
		public static bool IsClerkSortingByHeadword(RecordClerk clerk) => true;
		public SIL.LCModel.Application.ISilDataAccessManaged VirtualListPublisher { get; set; }
		public ICmObject OwningObject { get; set; }
		public int OwningFlid { get; set; }
		public int VirtualFlid { get; set; }
		public int CurrentObjectHvo { get; set; }
	}

	public static class DictionaryConfigurationListener
	{
		public const string ReversalType = "Reversal Index";
		public const string DictionaryType = "Dictionary";
		public const string ClassifiedType = "Classified Dictionary";
		internal const string RevIndexConfigDirName = "ReversalIndex";
		internal const string DictConfigDirName = "Dictionary";
		internal const string ClassifiedDictConfigDirName = "Classified Dictionary";
		public const string ConfigurationTypeProperty = "FlexDictionaryGeneratorConfigurationType";

		internal static string GetDictionaryConfigurationBaseType(XCore.IPropertyRetriever propertyTable)
		{
			return propertyTable.GetStringProperty(ConfigurationTypeProperty, DictionaryType);
		}

		internal static string GetProjectConfigurationDirectory(XCore.PropertyTable propertyTable, ICmObject obj = null)
		{
			return GetProjectConfigurationDirectory(propertyTable,
				obj is IReversalIndexEntry ? RevIndexConfigDirName : DictConfigDirName);
		}

		internal static string GetProjectConfigurationDirectory(XCore.PropertyTable propertyTable, string area)
		{
			var cache = propertyTable.GetValue<LcmCache>("cache");
			return Path.Combine(LcmFileHelper.GetConfigSettingsDir(cache.ProjectId.ProjectFolder), area);
		}

		internal static string GetDefaultConfigurationDirectory(XCore.PropertyTable propertyTable, ICmObject obj = null)
		{
			return GetDefaultConfigurationDirectory(obj is IReversalIndexEntry ? RevIndexConfigDirName : DictConfigDirName);
		}

		internal static string GetDefaultConfigurationDirectory(string area)
		{
			return Path.Combine(Common.FwUtils.FwDirectoryFinder.DefaultConfigurations, area);
		}
	}

	public static class DictionaryConfigurationMigrator
	{
		public const string NodePathSeparator = " > ";

		internal static void PerformActionOnNodes(IEnumerable<ConfigurableDictionaryNode> nodes, Action<ConfigurableDictionaryNode> action)
		{
			foreach (var node in nodes)
			{
				action(node);
				if (node.Children != null)
					PerformActionOnNodes(node.Children, action);
			}
		}

		// From FieldWorks Src/xWorks/DictionaryConfigurationMigrator.cs.
		internal static string BuildPathStringFromNode(ConfigurableDictionaryNode node, bool includeSharedItems = true)
		{
			if (node.Parent == null)
				return node.DisplayLabel;
			var path = string.Empty;
			while (node.Parent != null)
			{
				if (includeSharedItems || node.Parent.ReferencedNode == null)
					path = NodePathSeparator + node.DisplayLabel + path;
				node = node.Parent;
			}
			return node.DisplayLabel + path;
		}
	}
}

namespace SIL.FieldWorks.Filters
{
	/// <summary>Compares strings by a writing system's collation. Cut down from FieldWorks Src/Common/Filters/RecordSorter.cs.</summary>
	public class WritingSystemComparer : System.Collections.IComparer
	{
		private readonly SIL.LCModel.Core.WritingSystems.CoreWritingSystemDefinition m_ws;

		public WritingSystemComparer(SIL.LCModel.Core.WritingSystems.CoreWritingSystemDefinition ws)
		{
			m_ws = ws;
		}

		public int Compare(object x, object y)
		{
			var collation = m_ws.DefaultCollation;
			var rulesValid = !(collation is SIL.WritingSystems.RulesCollationDefinition rules)
				|| (!string.IsNullOrEmpty(rules.CollationRules) && collation.IsValid);
			if (!rulesValid || (!collation.IsValid && collation.Type.ToLower() == "system"))
				m_ws.DefaultCollation = new SIL.WritingSystems.SystemCollationDefinition();
			return m_ws.DefaultCollation.Collator.Compare(x, y);
		}
	}
}

namespace SIL.FieldWorks.XWorks
{
	public static class XhtmlDocView
	{
		internal const string CurrentSelectedEntryClass = "currentSelectedEntry";

		public static string MakeFilenameSafeForHtml(string name)
		{
			return name == null ? string.Empty : name.Replace('#', '-').Replace('?', '-').Replace(':', '-');
		}
	}

	/// <summary>FLEx shows a dialog. Nobody is there to see one here.</summary>
	internal static class MessageBoxUtils
	{
		public static void Show(string message) => System.Diagnostics.Trace.TraceWarning(message);
	}

	/// <summary>The Word writer is not vendored. The engine tests fragments against this type, so it must exist.</summary>
	public static class LcmWordGenerator
	{
		public abstract class DocFragment : IFragment
		{
			public abstract void NormalizeText(SIL.LCModel.Core.KernelInterfaces.FwNormalizationMode mode);
			public abstract void Append(IFragment frag);
			public abstract void AppendBreak();
			public abstract bool IsNullOrEmpty();
			public abstract void Clear();
			public abstract int Length();
		}
	}
}
