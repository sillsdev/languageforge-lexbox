// Excerpt of Src/xWorks/DictionaryDetailsView/SpecialCharacterHandling.cs from FieldWorks (LGPL 2.1 or later), lines 16,60 90,122.
// Only the static helpers the generator calls; the FLEx UI code around them is left out.
using System;
using System.Collections.Generic;

namespace SIL.FieldWorks.XWorks.DictionaryDetailsView
{
	public static class SpecialCharacterHandling
	{
		private static Dictionary<char, string> s_visibleCharacterSubstitutions;
		private static Dictionary<char, string> s_cssCharacterSubstitutions;

		private static Dictionary<char, string> VisibleCharacterSubstitutions
		{
			get
			{
				if (s_visibleCharacterSubstitutions==null)
					PopulateCharacterSubstitutions();
				return s_visibleCharacterSubstitutions;
			}
		}

		private static void PopulateCharacterSubstitutions()
		{
			s_visibleCharacterSubstitutions = new Dictionary<char, string>
			{
				// Dot
				{' ', "\u2219"},
				// Right-arrow
				{'\t', "\u279D"},

				// http://en.wikipedia.org/wiki/Bi-directional_text
				{'\u200F', "[RLM]"},
				{'\u200E', "[LRM]"},
				{'\u061C', "[ALM]"},
				{'\u202A', "[LRE]"},
				{'\u202D', "[LRO]"},
				{'\u202B', "[RLE]"},
				{'\u202E', "[RLO]"},
				{'\u202C', "[PDF]"},
				{'\u2066', "[LRI]"},
				{'\u2067', "[RLI]"},
				{'\u2068', "[FSI]"},
				{'\u2069', "[PDI]"},

				{'\u200D', "[ZWJ]"},
				{'\uFEFF', "[ZWNBSP]"},
				{'\u200C', "[ZWNJ]"},
				{'\u200B', "[ZWSP]"},
				{'\u00A0', "[NBSP]"},
				{'\u202F', "[NNBSP]"}
			};
		}


		/// <summary>
		/// Substitute visible characters for some invisible ones.
		/// </summary>
		internal static string InvisibleToVisibleCharacters(string operand)
		{
			foreach (var replacement in VisibleCharacterSubstitutions)
				operand = operand.Replace(replacement.Key.ToString(), replacement.Value);
			return operand;
		}

		public static string VisibleToInvisibleCharacters(string operand)
		{
			foreach (var replacement in VisibleCharacterSubstitutions)
				operand = operand.Replace(replacement.Value, replacement.Key.ToString());
			return operand;
		}

		private static void PopulateCssCharacterSubstitutions()
		{
			s_cssCharacterSubstitutions = new Dictionary<char, string>
			{
				{'\'', "\\'"} // Apostrophe
			};
		}

		public static string MakeSafeCss(string operand)
		{
			if (s_cssCharacterSubstitutions == null)
				PopulateCssCharacterSubstitutions();
			foreach (var replacement in s_cssCharacterSubstitutions)
				operand = operand.Replace(replacement.Key.ToString(), replacement.Value);
			return operand;
		}

	}
}
