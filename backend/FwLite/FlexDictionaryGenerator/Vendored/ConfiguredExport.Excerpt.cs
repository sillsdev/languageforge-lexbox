// Excerpt of Src/Common/Controls/XMLViews/ConfiguredExport.cs from FieldWorks (LGPL 2.1 or later), lines 53,68 636,771 780,1017.
// Only the static helpers the generator calls; the FLEx UI code around them is left out.
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Linq;
using Icu.Collation;
using SIL.LCModel.Core.Text;
using SIL.LCModel.Core.WritingSystems;
using SIL.LCModel.Utils;
using SIL.LCModel;
using SIL.LCModel.DomainServices;
using SIL.LCModel.Core.KernelInterfaces;
using SIL.WritingSystems;

namespace SIL.FieldWorks.Common.Controls
{
	public class ConfiguredExport
	{
		/// <summary>
		/// The level of the ICU rule that defined a digraph.
		/// </summary>
		public enum CollationLevel
		{
			/// <summary>
			/// Either secondary or tertiary level. It would be extra work to determine
			/// if it is secondary or tertiary and it's currently not needed.
			/// </summary>
			notPrimary = 0,

			/// <summary>
			/// First level
			/// </summary>
			primary = 1
		}

		/// <summary>
		/// Get the lead character, either a single character or a composite matching something
		/// in the sort rules.  (We need to support multi-graph letters.  See LT-9244.)
		/// </summary>
		/// <param name="headwordNFD">The headword to be written next</param>
		/// <param name="sWs">Name of the writing system</param>
		/// <param name="wsDigraphMap">Map of writing system to digraphs already discovered for that ws</param>
		/// <param name="wsCharEquivalentMap">Map of writing system to already discovered character equivalences for that ws</param>
		/// <param name="wsIgnorableCharMap">Map of writing system to ignorable characters for that ws </param>
		/// <param name="sortKeyCollator">A collator for the writing system to use to find sort keys</param>
		/// <param name="cache"></param>
		/// <returns>The character headwordNFD is being sorted under in the dictionary.</returns>
		public static string GetLeadChar(string headwordNFD, string sWs,
													Dictionary<string, Dictionary<string, CollationLevel>> wsDigraphMap,
													Dictionary<string, Dictionary<string, string>> wsCharEquivalentMap,
													Dictionary<string, ISet<string>> wsIgnorableCharMap,
													Collator sortKeyCollator,
													LcmCache cache)
		{
			if (string.IsNullOrEmpty(headwordNFD))
				return "";
			var ws = cache.ServiceLocator.WritingSystemManager.Get(sWs);
			var cf = new CaseFunctions(ws);
			var headwordLC = cf.ToLower(headwordNFD);
			Dictionary<string, string> mapChars;
			// List of characters to ignore in creating letter heads.
			ISet<string> chIgnoreList;
			ISet<string> sortChars = GetDigraphs(ws, wsDigraphMap, wsCharEquivalentMap, wsIgnorableCharMap, out mapChars, out chIgnoreList);
			if (chIgnoreList != null && chIgnoreList.Any()) // this list was built in GetDigraphs()
			{
				// sort the ignorable set with the longest first to avoid edge case where one ignorable
				// string starts with a shorter ignorable string.
				// eg. 'a' and 'aa'
				var ignorablesLongToShort = from s in chIgnoreList.ToList()
					orderby s.Length descending
					select s;
				foreach (var ignorableString in ignorablesLongToShort)
				{
					// if the headword starts with the ignorable chop it off.
					// Ordinal comparison: a culture-sensitive match could chop a prefix that is only
					// linguistically (not code-point) equal to an ignorable string.
					if (headwordLC.StartsWith(ignorableString, StringComparison.Ordinal))
					{
						headwordLC = headwordLC.Substring(ignorableString.Length);
						break;
					}
				}
			}
			if (string.IsNullOrEmpty(headwordLC))
				return ""; // check again

			// If the headword begins with a primary digraph then use that as the first character without doing any replacement.
			// The comparison must be ordinal: the default (culture-sensitive) StartsWith performs a linguistic match,
			// which on .NET Framework (Windows NLS) treats distinct letters such as ғ (U+0493) and the digraph
			// г̊ (U+0433 U+030A) as equivalent. That wrongly folded ғ headwords into the г̊ letter group, so they
			// never received their own letter header. See ConfiguredExportTests.GetLeadChar tests.
			string firstChar = null;
			foreach (var primaryDigraph in wsDigraphMap[ws.Id].Where(digraph => digraph.Value == CollationLevel.primary))
			{
				if (headwordLC.StartsWith(cf.ToLower(primaryDigraph.Key), StringComparison.Ordinal))
					firstChar = cf.ToLower(primaryDigraph.Key);
			}

			// Replace equivalent characters.
			if (firstChar == null)
			{
				var headwordBeforeEquivalence = headwordLC;
				bool changed;
				var map = mapChars;
				do // This loop replaces each occurrence of equivalent characters in headwordLC
					// with the representative of its equivalence class
				{   // replace subsorting chars by their main sort char. a << 'a << ^a, etc. are replaced by a.
					foreach (string key in map.Keys)
						headwordLC = headwordLC.Replace(key, map[key]);
					changed = headwordBeforeEquivalence != headwordLC;
					if (headwordLC.Length > headwordBeforeEquivalence.Length && map == mapChars)
					{   // Rules like a -> a' repeat infinitely! To truncate this eliminate any rule whose output contains an input.
						map = new Dictionary<string, string>(mapChars);
						foreach (var kvp in mapChars)
						{
							foreach (var key1 in mapChars.Keys)
							{
								if (kvp.Value.Contains(key1))
								{
									map.Remove(kvp.Key);
									break;
								}
							}
						}
					}

					headwordBeforeEquivalence = headwordLC;
				} while (changed);

				var cnt = GetLetterLengthAt(headwordLC, 0);
				firstChar = headwordLC.Substring(0, cnt);
				foreach (var sortChar in sortChars)
				{
					// Ordinal comparison: see the note on the primary-digraph check above. A culture-sensitive
					// match here would re-introduce the same digraph-folding bug (e.g. ғ folded into г̊).
					if (headwordLC.StartsWith(sortChar, StringComparison.Ordinal))
					{
						if (firstChar.Length < sortChar.Length)
							firstChar = sortChar;
					}
				}
			}

			// We don't want firstChar for an ignored first character or digraph.
			if (sortKeyCollator != null)
			{
				byte[] ka = sortKeyCollator.GetSortKey(firstChar).KeyData;
				if (ka.Length > 0 && ka[0] == 1)
				{
					return GetLeadChar(headwordLC.Substring(firstChar.Length), sWs, wsDigraphMap, wsCharEquivalentMap, wsIgnorableCharMap, sortKeyCollator, cache);
				}
			}
			return firstChar;
		}

		/// <returns>
		/// 2 if the letter at the index in the string is composed of a Surrogate Pair; 1 otherwise
		/// </returns>
		public static int GetLetterLengthAt(string sEntry, int ich)
		{
			return char.IsSurrogatePair(sEntry, ich) ? 2 : 1;
		}

		/// <summary>
		/// Get the set of significant digraphs (multigraphs) for the writing system. At the
		/// moment, these are derived from ICU sorting rules associated with the writing system.
		/// </summary>
		/// <param name="ws"/>
		/// <param name="mapChars">Set of character equivalences</param>
		/// <param name="chIgnoreSet">Set of characters to ignore</param>
		/// <returns></returns>

		/// Get the set of significant digraphs (multigraphs) for the writing system. At the
		/// moment, these are derived from ICU sorting rules associated with the writing system.
		/// </summary>
		/// <param name="ws"/>
		/// <param name="wsDigraphMap">Map of writing system to digraphs already discovered for that ws</param>
		/// <param name="wsCharEquivalentMap">Map of writing system to already discovered character equivalences for that ws</param>
		/// <param name="wsIgnorableCharMap">Map of writing system to ignorable characters for that ws </param>
		/// <param name="mapChars">Set of character equivalences</param>
		/// <param name="chIgnoreSet">Set of characters to ignore</param>
		/// <returns></returns>
		internal static ISet<string> GetDigraphs(CoreWritingSystemDefinition ws,
			Dictionary<string, Dictionary<string, CollationLevel>> wsDigraphMap,
			Dictionary<string, Dictionary<string, string>> wsCharEquivalentMap,
			Dictionary<string, ISet<string>> wsIgnorableCharMap,
			out Dictionary<string, string> mapChars,
			out ISet<string> chIgnoreSet)
		{
			var sWs = ws.Id;
			// Collect the digraph and character equivalence maps and the ignorable character set
			// the first time through. There after, these maps and lists are just retrieved.
			chIgnoreSet = new HashSet<string>(); // if ignorable chars get through they can become letter heads! LT-11172
			Dictionary<string, CollationLevel> digraphs;
			// Are the maps and ignorables already setup for the taking?
			if (wsDigraphMap.TryGetValue(sWs, out digraphs))
			{   // knows about ws, so already knows character equivalence classes
				mapChars = wsCharEquivalentMap[sWs];
				chIgnoreSet = wsIgnorableCharMap[sWs];
				return new HashSet<string>(digraphs.Keys);
			}
			digraphs = new Dictionary<string, CollationLevel>();
			mapChars = new Dictionary<string, string>();

			wsDigraphMap[sWs] = digraphs;

			switch (ws.DefaultCollation)
			{
				case SimpleRulesCollationDefinition simpleCollation:
				{
					if (!string.IsNullOrEmpty(simpleCollation.SimpleRules))
					{
						string rules = simpleCollation.SimpleRules.Replace(" ", "=");
						string[] primaryParts = rules.Split(new[] {Environment.NewLine}, StringSplitOptions.RemoveEmptyEntries);
						foreach (var part in primaryParts)
						{
							BuildDigraphSet(part, ws, wsDigraphMap);
							MapRuleCharsToPrimary(part, sWs, wsCharEquivalentMap);
						}
					}
					break;
				}
				// is this a custom ICU collation?
				case IcuRulesCollationDefinition icuCollation when !string.IsNullOrEmpty(icuCollation.IcuRules):
				{
					// prime with empty ws in case all the rules affect only the ignore set
					wsCharEquivalentMap[sWs] = mapChars;
					string[] individualRules = icuCollation.IcuRules.Split(new[] { '&' }, StringSplitOptions.RemoveEmptyEntries);
					for (int i = 0; i < individualRules.Length; ++i)
					{
						var rule = individualRules[i];
						// prepare rule for parsing by dropping certain whitespace and handling ICU Escape chars
						NormalizeRule(ref rule);
						// This is a valid rule that specifies that the digraph aa should be ignored
						// [last tertiary ignorable] = \u02bc = aa
						// This may never happen, but some single characters should be ignored or they will
						// will be confused for digraphs with following characters.)))
						if (rule.Contains("["))
						{
							rule = ProcessAdvancedSyntacticalElements(chIgnoreSet, rule);
						}
						if (string.IsNullOrEmpty(rule.Trim()))
							continue;
						rule = rule.Replace("<<<", "=");
						rule = rule.Replace("<<", "=");

						// If the rule contains one or more expansions ('/') remove the expansion portions
						if (rule.Contains("/"))
						{
							bool isExpansion = false;
							var newRule = new StringBuilder();
							for (var ruleIndex = 0; ruleIndex <= rule.Length - 1; ruleIndex++)
							{
								if (rule.Substring(ruleIndex, 1) == "/")
									isExpansion = true;
								else if (rule.Substring(ruleIndex, 1) == "=" || rule.Substring(ruleIndex, 1)== "<")
									isExpansion = false;

								if (!isExpansion)
									newRule.Append(rule.Substring(ruleIndex, 1));
							}
							rule = newRule.ToString();
						}

						// "&N<ng<<<Ng<ny<<<Ny" => "&N<ng=Ng<ny=Ny"
						// "&N<�<<<�" => "&N<�=�"
						// There are other issues we are not handling properly such as the next line
						// &N<\u006e\u0067
						var primaryParts = rule.Split('<');
						foreach (var part in primaryParts)
						{
							if (rule.Contains("<"))
								BuildDigraphSet(part, ws, wsDigraphMap);
							MapRuleCharsToPrimary(part, sWs, wsCharEquivalentMap);
						}
					}
					break;
				}
			}

			// This at least prevents null reference and key not found exceptions.
			// Possibly we should at least map the ASCII LC letters to UC.
			if (!wsCharEquivalentMap.TryGetValue(sWs, out mapChars))
				wsCharEquivalentMap[sWs] = mapChars = new Dictionary<string, string>();

			wsIgnorableCharMap.Add(sWs, chIgnoreSet);
			return new HashSet<string>(digraphs.Keys);
		}

		private static string ProcessAdvancedSyntacticalElements(ISet<string> chIgnoreSet, string rule)
		{
			const string ignorableEndMarker = "ignorable]";
			const string beforeBegin = "[before ";
			// parse out the ignorables and add them to the ignore list
			int ignorableBracketEnd = rule.IndexOf(ignorableEndMarker);
			if(ignorableBracketEnd > -1)
			{
				ignorableBracketEnd += ignorableEndMarker.Length; // skip over the search target
				var charsToIgnore = rule.Substring(ignorableBracketEnd).Split(new[] { "=" },
					StringSplitOptions.RemoveEmptyEntries);
				if(charsToIgnore.Length > 0)
				{
					foreach(var ch in charsToIgnore)
						chIgnoreSet.Add(ch);
				}
				// the ignorable section could be at the end of other parts of a rule so strip it off the end
				rule = rule.Substring(0, rule.IndexOf("["));
			}
			// check for before rules
			var beforeBeginLoc = rule.IndexOf(beforeBegin);
			if(beforeBeginLoc != -1)
			{
				const string primaryBeforeEnd = "1]";
				// [before 1] is for handling of primary characters which this code is concerned with
				// so we just strip it off and let the rest of the rule get processed.
				var beforeEndLoc = rule.IndexOf(primaryBeforeEnd, beforeBeginLoc);
				if(beforeEndLoc == -1)
				{
					// Either [before 2|3] which don't affect primary charactors or it's an invalid rule.
					// In each case we should ignore this rule
					return string.Empty;
				}
				rule = rule.Substring(0, beforeBeginLoc) + rule.Substring(beforeEndLoc + primaryBeforeEnd.Length);
			}
			return rule;
		}

		private static void MapRuleCharsToPrimary(string part, string ws, Dictionary<string, Dictionary<string, string>> wsToCharMap)
		{
			string primaryPart = null;
			foreach (var character in part.Split('='))
			{
				var sGraph = character.Trim();
				if (String.IsNullOrEmpty(sGraph))
					continue;
				sGraph = CustomIcu.GetIcuNormalizer(FwNormalizationMode.knmNFD).Normalize(sGraph);
				if (primaryPart == null)
				{
					primaryPart = sGraph;
					continue;
				}
				if (!wsToCharMap.ContainsKey(ws))
				{
					wsToCharMap.Add(ws, new Dictionary<string, string>());
				}
				var mapToPrimary = wsToCharMap[ws];
				if (!mapToPrimary.ContainsKey(sGraph)) //This should never be, but don't crash
				{
					mapToPrimary.Add(sGraph, primaryPart);
				}
			}
		}

		private static void BuildDigraphSet(string part, CoreWritingSystemDefinition ws, Dictionary<string, Dictionary<string, CollationLevel>> wsDigraphsMap)
		{
			var sWs = ws.Id;
			var cf = new CaseFunctions(ws);
			var collationLevel = CollationLevel.primary;
			foreach (var character in part.Split('='))
			{
				var sGraph = character.Trim();
				if (string.IsNullOrEmpty(sGraph))
					continue;
				sGraph = CustomIcu.GetIcuNormalizer(FwNormalizationMode.knmNFD).Normalize(sGraph);
				if (sGraph.Length > 1)
				{
					sGraph = cf.ToLower(sGraph);
					if (!wsDigraphsMap.ContainsKey(sWs))
					{
						wsDigraphsMap.Add(sWs, new Dictionary<string, CollationLevel> { {sGraph, collationLevel } });
					}
					else
					{
						if (!wsDigraphsMap[sWs].Keys.Contains(sGraph))
						{
							wsDigraphsMap[sWs].Add(sGraph, collationLevel);
						}
					}
				}

				collationLevel = CollationLevel.notPrimary;
			}
		}

		private static void NormalizeRule(ref string rule)
		{
			// drop carriage returns and spaces around '='
			rule = rule.TrimEnd('\r', '\n');
			rule = rule.Replace(" =", "=").Replace("= ", "=");
			RemoveICUEscapeChars(ref rule);
		}

		private static void RemoveICUEscapeChars(ref string sRule)
		{
			const string quoteEscape = @"!@#quote#@!";
			const string slashEscape = @"!@#slash#@!";
			sRule = sRule.Replace(@"''", quoteEscape);
			sRule = sRule.Replace(@"'", String.Empty);
			sRule = sRule.Replace(quoteEscape, @"'");
			sRule = sRule.Replace(@"\\\\", slashEscape);
			sRule = sRule.Replace(@"\\", String.Empty);
			sRule = sRule.Replace(slashEscape, @"\\");
			ReplaceICUUnicodeEscapeChars(ref sRule);
		}

		private static void ReplaceICUUnicodeEscapeChars(ref string sRule)
		{
			sRule = Regex.Replace(sRule,@"\\u(?<Value>[a-zA-Z0-9]{4})",
										 m => ((char)int.Parse(m.Groups["Value"].Value, NumberStyles.HexNumber)).ToString(CultureInfo.InvariantCulture));
		}

	}
}
