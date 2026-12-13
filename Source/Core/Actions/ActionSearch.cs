#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

#endregion

namespace CodeImp.DoomBuilder.Actions
{
	// Word-prefix action title search, shared by the command palette and the radial menu preferences
	public static class ActionSearch
	{
		/// <summary>
		/// Checks if a search string matches a text. It replicates the behavior of Visual Stuido Code.
		/// At first it tries to match the whole search string. If that didn't produce a result it'll try to match as much of the search
		/// string at the *beginning* of a word in the text. If that worked the matching characters are removed from the search text and
		/// all words in the text up to (including) the found word are removed. This is repeated until all characters in the search string
		/// are gone. This means:
		/// "le cl" matches "Toggle classic rendering"
		///                      ^^^^^
		/// "tore" matches  "Toggle classic rendering"
		///                  ^^             ^^
		/// "tcl" matches   "Toggle classic rendering"
		///                  ^      ^       ^
		/// "tof" matches   "Toggle Full Brightness"
		///                  ^^     ^
		///                 "Align Floor Textures to Front Side"
		///                                       ^^ ^
		///                 "Reset Texture Offsets"
		///                        ^       ^^
		///                 (and a couple other)
		/// </summary>
		/// <param name="text">The string to search in</param>
		/// <param name="search">The string to search for</param>
		/// <returns></returns>
		public static bool Match(string text, string search)
		{
			text = text.ToLowerInvariant().Trim();
			text = Regex.Replace(text, @"\s+", " ");

			search = search.ToLowerInvariant().Trim();
			search = Regex.Replace(search, @"\s+", " ");

			// Check if the search string is empty or the whole search string is in the text to search
			if (string.IsNullOrWhiteSpace(search) || text.Contains(search))
				return true;

			// No match yet, so let's check if all search tokens are at the beginning of a text token. This is the same(ish?) behavior as Visual Studio Code.
			// This means that searching for "op ma" will match "Open Map", but not "Open Command Palette", because the "ma" in "Command" is not in the beginning.
			List<string> textitems = text.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
			string[] searchitems = search.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

			for(int i=0; i < searchitems.Length; i++)
			{
				string si = searchitems[i];

				// If the search item is empty it means we processed all its characters, so go to the next search item
				if (string.IsNullOrEmpty(si))
					continue;

				string result = null;

				// Search token not found, so try to match parts of the search token
				while (si.Length > 0)
				{
					// Try to find the first text token that starts with the search token
					result = textitems.FirstOrDefault(ti => ti.StartsWith(si));

					// We found something, so remove the matching part of the search token and prepare processing this search token again
					if (result != null)
					{
						searchitems[i] = searchitems[i].Remove(0, si.Length);
						i--;
						break;
					}

					// Nothing found, so remove the last character and keep going
					si = si.Remove(si.Length - 1);
				}

				// Nothing found, so abort
				if (result == null)
					return false;

				// We found a search token (or part of it), so remove all text tokens up to including the found text token
				int index = textitems.IndexOf(result);
				textitems.RemoveRange(0, index + 1);
			}

			// We didn't return yet, so we must have found everything
			return true;
		}
	}
}
