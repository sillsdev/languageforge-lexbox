using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SIL.FieldWorks.Common.Widgets;
using SIL.FieldWorks.XWorks;
using SIL.LCModel;
using SIL.LCModel.Application;
using SIL.LCModel.DomainImpl;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Core.WritingSystems;
using SIL.WritingSystems;
using XCore;

namespace FlexDictionaryGenerator
{
	public sealed record FlexEntryHtml(Guid EntryId, string Html);

	public sealed record FlexDictionaryOutput(string ConfigurationLabel, IReadOnlyList<FlexEntryHtml> Entries, string Css);

	/// <summary>
	/// Runs FLEx's own dictionary HTML generator (vendored under Vendored/) on an open project. It plays the part of
	/// FLEx's export: it picks the publication, loads the configuration, orders the entries and calls the generator once
	/// per entry. Entries come out one at a time on one thread, so the numbered class names (headword, headword-2) are
	/// the same on every run.
	/// </summary>
	public static class FlexDictionary
	{
		private const int SupportedConfigurationVersion = 26;

		/// <summary>The generator keeps process-wide state (the homograph settings), so one run at a time.</summary>
		private static readonly object s_oneRunAtATime = new object();

		/// <summary>
		/// The file FLEx would load for a configuration id as MiniLcm names it ("Dictionary/Root"): the project's own
		/// file, else FLEx's shipped default. Null when neither exists.
		/// </summary>
		public static string ConfigurationPath(LcmCache cache, string id)
		{
			var parts = id.Split('/');
			if (parts.Length != 2) return null;
			var fileName = parts[1] + DictionaryConfigurationModel.FileExtension;
			var project = Path.Combine(LcmFileHelper.GetConfigSettingsDir(cache.ProjectId.ProjectFolder), parts[0], fileName);
			if (File.Exists(project)) return project;
			var shipped = Path.Combine(DictionaryConfigurationListener.GetDefaultConfigurationDirectory(parts[0]), fileName);
			return File.Exists(shipped) ? shipped : null;
		}

		/// <summary>The dictionary, as FLEx exports it for <paramref name="publication"/> (by name; null means the first).</summary>
		public static FlexDictionaryOutput GenerateDictionary(LcmCache cache, string configurationPath, string publication = null)
		{
			lock (s_oneRunAtATime)
			{
				var propertyTable = NewPropertyTable(cache);
				propertyTable.SetProperty(DictionaryConfigurationListener.ConfigurationTypeProperty, DictionaryConfigurationListener.DictionaryType);
				var configuration = LoadConfiguration(cache, configurationPath);
				var entriesFlid = cache.ServiceLocator.GetInstance<Virtuals>().LexDbEntries;
				var decorator = new DictionaryPublicationDecorator(cache, (ISilDataAccessManaged)cache.DomainDataByFlid, entriesFlid,
					FindPublication(cache, publication));
				var settings = NewSettings(cache, propertyTable, configuration);

				// FLEx takes the order from its list controller: headword by the vernacular collation, then homograph number.
				var repo = cache.ServiceLocator.GetInstance<ILexEntryRepository>();
				var collator = CollatorFor(cache.ServiceLocator.WritingSystemManager.Get(cache.DefaultVernWs));
				var entries = decorator.GetEntriesToPublish(propertyTable, entriesFlid)
					.Select(hvo => repo.GetObject(hvo))
					.Select(entry => (entry, key: collator.GetSortKey(ConfiguredLcmGenerator.GetSortWordForLetterHead(entry, null) ?? string.Empty)))
					.OrderBy(x => x.key.KeyData, SortKeyComparer.Instance).ThenBy(x => x.entry.HomographNumber)
					.Select(x => x.entry)
					.ToList();

				return new FlexDictionaryOutput(configuration.Label,
					Generate(entries, entry => entry.Guid, entry => ConfiguredLcmGenerator.GenerateContentForEntry(entry, configuration, decorator, settings).ToString()),
					((CssGenerator)settings.StylesGenerator).GetStylesString());
			}
		}

		/// <summary>One reversal index, as FLEx exports it for <paramref name="publication"/> (by name; null means the first).</summary>
		public static FlexDictionaryOutput GenerateReversalIndex(LcmCache cache, string configurationPath, string writingSystem, string publication = null)
		{
			lock (s_oneRunAtATime)
			{
				var index = cache.ServiceLocator.GetInstance<IReversalIndexRepository>().AllInstances()
					.FirstOrDefault(ri => ri.WritingSystem == writingSystem)
					?? throw new ArgumentException($"The project has no reversal index for '{writingSystem}'", nameof(writingSystem));
				var propertyTable = NewPropertyTable(cache);
				propertyTable.SetProperty(DictionaryConfigurationListener.ConfigurationTypeProperty, DictionaryConfigurationListener.ReversalType);
				propertyTable.SetProperty("ReversalIndexGuid", index.Guid.ToString());
				var configuration = LoadConfiguration(cache, configurationPath);
				// FLEx points a configuration at the index being shown, as the shipped "all reversal indexes" one needs.
				configuration.WritingSystem = writingSystem;
				DictionaryConfigurationController.UpdateWritingSystemInModel(configuration, cache);

				var entriesFlid = cache.ServiceLocator.GetInstance<Virtuals>().LexDbEntries;
				var decorator = new DictionaryPublicationDecorator(cache, (ISilDataAccessManaged)cache.DomainDataByFlid, entriesFlid,
					FindPublication(cache, publication));
				var settings = NewSettings(cache, propertyTable, configuration);
				var ws = cache.ServiceLocator.WritingSystemManager.Get(writingSystem);
				var collator = CollatorFor(ws);
				var repo = cache.ServiceLocator.GetInstance<IReversalIndexEntryRepository>();
				var entries = decorator.GetSortedAndFilteredReversalEntries(index.Hvo, ReversalIndexTags.kflidEntries)
					.Select(hvo => repo.GetObject(hvo))
					.Select(entry => (entry, form: ReversalForm(entry, ws)))
					.Where(x => !string.IsNullOrWhiteSpace(x.form))
					.OrderBy(x => collator.GetSortKey(x.form).KeyData, SortKeyComparer.Instance)
					.Select(x => x.entry)
					.ToList();

				return new FlexDictionaryOutput(configuration.Label,
					Generate(entries, entry => entry.Guid, entry => ConfiguredLcmGenerator.GenerateContentForEntry(entry, configuration, decorator, settings).ToString()),
					((CssGenerator)settings.StylesGenerator).GetStylesString());
			}
		}

		private static List<FlexEntryHtml> Generate<T>(List<T> entries, Func<T, Guid> id, Func<T, string> generate)
		{
			var result = new List<FlexEntryHtml>(entries.Count);
			foreach (var entry in entries)
			{
				var html = generate(entry);
				// An empty fragment means the configuration does not show this entry (an unpublished minor entry, say).
				if (!string.IsNullOrEmpty(html))
					result.Add(new FlexEntryHtml(id(entry), html));
			}
			return result;
		}

		private static PropertyTable NewPropertyTable(LcmCache cache)
		{
			var styleSheet = new LcmStyleSheet();
			styleSheet.Init(cache, cache.LangProject.Hvo, LangProjectTags.kflidStyles);
			var propertyTable = new PropertyTable();
			propertyTable.SetProperty("cache", cache);
			propertyTable.SetProperty(FontHeightAdjuster.StyleSheetProperty, styleSheet);
			return propertyTable;
		}

		private static ICmPossibility FindPublication(LcmCache cache, string name)
		{
			var publications = cache.LangProject.LexDbOA.PublicationTypesOA.PossibilitiesOS;
			return (name == null
				? publications.FirstOrDefault()
				: publications.FirstOrDefault(p => p.Name.BestAnalysisAlternative.Text == name))
				?? throw new ArgumentException($"The project has no publication '{name}'", nameof(name));
		}

		private static DictionaryConfigurationModel LoadConfiguration(LcmCache cache, string path)
		{
			var configuration = new DictionaryConfigurationModel(path, cache);
			if (configuration.Version < SupportedConfigurationVersion)
				throw new NotSupportedException(
					$"Dictionary configuration '{configuration.Label}' is version {configuration.Version}; FLEx migrates it on open, this does not");
			return configuration;
		}

		private static ConfiguredLcmGenerator.GeneratorSettings NewSettings(LcmCache cache, PropertyTable propertyTable, DictionaryConfigurationModel configuration)
		{
			var readOnly = new ReadOnlyPropertyTable(propertyTable);
			// No relative paths and no copying: media come out as absolute paths.
			var settings = new ConfiguredLcmGenerator.GeneratorSettings(cache, readOnly, relativePaths: false, useUri: false,
				copyFiles: false, exportPath: Path.GetTempPath(),
				rightToLeft: ConfiguredLcmGenerator.IsEntryStyleRtl(readOnly, configuration), isWebExport: true);
			settings.StylesGenerator.AddGlobalStyles(configuration, readOnly);
			return settings;
		}

		private static ICollator CollatorFor(CoreWritingSystemDefinition ws)
		{
			// Same fallback FLEx applies: a rules collation with empty or invalid rules crashes ICU.
			var collation = ws.DefaultCollation;
			var rulesValid = !(collation is RulesCollationDefinition rules) || (!string.IsNullOrEmpty(rules.CollationRules) && collation.IsValid);
			if (collation == null || !rulesValid || (!collation.IsValid && collation.Type.ToLower() == "system"))
				ws.DefaultCollation = new SystemCollationDefinition();
			return ws.DefaultCollation.Collator;
		}

		private static string ReversalForm(IReversalIndexEntry entry, CoreWritingSystemDefinition ws)
		{
			var text = entry.ReversalForm.get_String(ws.Handle)?.Text;
			return string.IsNullOrEmpty(text) ? entry.ReversalForm.BestAnalysisAlternative?.Text : text;
		}

		private sealed class SortKeyComparer : IComparer<byte[]>
		{
			public static readonly SortKeyComparer Instance = new SortKeyComparer();

			public int Compare(byte[] x, byte[] y)
			{
				var length = Math.Min(x.Length, y.Length);
				for (var i = 0; i < length; i++)
				{
					if (x[i] != y[i])
						return x[i].CompareTo(y[i]);
				}
				return x.Length.CompareTo(y.Length);
			}
		}
	}
}
