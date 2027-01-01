#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Text;
using CodeImp.DoomBuilder.GZBuilder.Data;

#endregion

namespace CodeImp.DoomBuilder.ZDoom.Scripting
{
	// Finds the compiled ACS libraries a map loads (its LOAD chunk, then every LOADACS lump), the way the engines do,
	// and merges their scripts into the map's script lists. No editor state, so tests drive it directly.
	internal static class AcsLibraries
	{
		// LOADACS text: whitespace-separated names, with //, /* */ and ; comments and quoted names, as the engines' scanner
		internal static List<string> ParseLoadAcs(string text)
		{
			List<string> names = new List<string>();
			if(string.IsNullOrEmpty(text)) return names;

			int pos = 0;
			while(pos < text.Length)
			{
				char c = text[pos];
				if(char.IsWhiteSpace(c))
				{
					pos++;
				}
				else if(c == ';' || (c == '/' && pos + 1 < text.Length && text[pos + 1] == '/'))
				{
					while(pos < text.Length && text[pos] != '\n') pos++;
				}
				else if(c == '/' && pos + 1 < text.Length && text[pos + 1] == '*')
				{
					int end = text.IndexOf("*/", pos + 2, StringComparison.Ordinal);
					pos = (end == -1 ? text.Length : end + 2);
				}
				else if(c == '"')
				{
					int end = text.IndexOf('"', pos + 1);
					if(end == -1) end = text.Length;
					if(end > pos + 1) names.Add(text.Substring(pos + 1, end - pos - 1));
					pos = end + 1;
				}
				else
				{
					StringBuilder name = new StringBuilder();
					while(pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] != '"' && text[pos] != ';'
						&& !(text[pos] == '/' && pos + 1 < text.Length && (text[pos + 1] == '/' || text[pos + 1] == '*')))
					{
						name.Append(text[pos]);
						pos++;
					}
					names.Add(name.ToString());
				}
			}
			return names;
		}

		// As the engines' lump lookup: uppercased and cut to 8 characters.
		// Null for a name over 8 characters with '/' or '.', which that lookup never matches.
		internal static string LumpName(string name)
		{
			if(string.IsNullOrEmpty(name)) return null;
			if(name.Length > 8 && (name.IndexOf('/') != -1 || name.IndexOf('.') != -1)) return null;
			string upper = name.ToUpperInvariant();
			return (upper.Length > 8 ? upper.Substring(0, 8) : upper);
		}

		// Engine order: imports, then loadacs, each module once and followed depth-first by its LOAD names.
		// resolve takes a lump name and may return null or throw; both land in missing, each read module in loaded.
		internal static AcsObjectScripts Collect(IEnumerable<string> imports, IEnumerable<string> loadacs,
			Func<string, byte[]> resolve, List<string> missing, List<string> loaded)
		{
			return CollectParsed(imports, loadacs, lump => AcsLibraryLookup.FromData(resolve(lump)), missing, loaded);
		}

		// As above, with the lookup already parsed (AcsLibraryCache); a not-found lookup lands in missing
		internal static AcsObjectScripts CollectParsed(IEnumerable<string> imports, IEnumerable<string> loadacs,
			Func<string, AcsLibraryLookup> resolve, List<string> missing, List<string> loaded)
		{
			AcsObjectScripts result = new AcsObjectScripts { Format = "libraries" };
			HashSet<string> visited = new HashSet<string>();
			foreach(string name in imports) Visit(name, resolve, visited, result, missing, loaded);
			foreach(string name in loadacs) Visit(name, resolve, visited, result, missing, loaded);
			return result;
		}

		private static void Visit(string name, Func<string, AcsLibraryLookup> resolve, HashSet<string> visited,
			AcsObjectScripts result, List<string> missing, List<string> loaded)
		{
			string lump = LumpName(name);
			if(!visited.Add(lump ?? "\0" + name)) return;
			if(lump == null) { missing.Add(name); return; }

			AcsLibraryLookup lookup;
			try
			{
				lookup = resolve(lump);
			}
			catch(Exception e)
			{
				// A broken resource must never abort a map open or reload
				missing.Add(name + " (error: " + e.Message + ")");
				return;
			}
			if(lookup == null || !lookup.Found) { missing.Add(name); return; }

			// An object the reader can't read counts as loaded with no scripts
			AcsObjectScripts module = lookup.Module;
			int named = (module == null ? 0 : module.Named.Count);
			int numbered = (module == null ? 0 : module.Numbered.Count);
			loaded.Add(name + " (" + named + " named, " + numbered + " numbered)");
			if(module == null) return;

			result.Named.AddRange(module.Named);
			result.Numbered.AddRange(module.Numbered);
			if(!module.Complete) result.Complete = false;
			foreach(string import in module.Libraries) Visit(import, resolve, visited, result, missing, loaded);
		}

		// An archive file's short name in the engines' library namespace: file name without extension, uppercased, cut to 8
		internal static string FileShortName(string path)
		{
			string upper = System.IO.Path.GetFileNameWithoutExtension(path).ToUpperInvariant();
			return (upper.Length > 8 ? upper.Substring(0, 8) : upper);
		}

		// Appends library items after the map's own, skipping any whose name (case-insensitive) or number is taken.
		// Every own item reserves its key, //$Skip ones too: the engine runs the map's own script of that name.
		internal static void Merge(List<ScriptItem> named, List<ScriptItem> numbered, AcsObjectScripts libraries)
		{
			if(libraries == null) return;

			HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach(ScriptItem item in named) names.Add(item.Name);
			foreach(ScriptItem item in libraries.Named)
				if(names.Add(item.Name)) named.Add(item);

			HashSet<int> numbers = new HashSet<int>();
			foreach(ScriptItem item in numbered) numbers.Add(item.Index);
			foreach(ScriptItem item in libraries.Numbered)
				if(numbers.Add(item.Index)) numbered.Add(item);
		}
	}
}
