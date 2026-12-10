using System;
using System.Collections.Generic;

namespace CodeImp.DoomBuilder.BuilderModes
{
	internal struct VariantStep
	{
		public string Name;
		public int Index;
		public int Count;
		public bool Wrapped;
	}

	// Steps a texture name to the next or previous name that differs only in its last character
	internal static class TextureVariants
	{
		internal static VariantStep Step(string current, IEnumerable<string> names, int direction)
		{
			VariantStep none = new VariantStep();
			string key = Key(current);
			if(key == null) return none;

			List<string> set = new List<string>();
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach(string name in names)
			{
				string stemkey = Key(name);
				if(stemkey == null || !string.Equals(stemkey, key, StringComparison.OrdinalIgnoreCase)) continue;
				if(seen.Add(SetMember(name))) set.Add(name);
			}
			if(seen.Add(SetMember(current))) set.Add(current);
			if(set.Count < 2) return none;

			set.Sort((a, b) => string.Compare(LastChar(a), LastChar(b), StringComparison.OrdinalIgnoreCase));
			int at = set.FindIndex(n => string.Equals(SetMember(n), SetMember(current), StringComparison.OrdinalIgnoreCase));
			int next = at + (direction < 0 ? -1 : 1);
			bool wrapped = next < 0 || next >= set.Count;
			next = (next + set.Count) % set.Count;
			return new VariantStep { Name = set[next], Index = next + 1, Count = set.Count, Wrapped = wrapped };
		}

		// Short: length + name minus last char; long: directory + stem length + stem minus last char
		private static string Key(string name)
		{
			if(string.IsNullOrEmpty(name) || name == "-") return null;
			int slash = name.LastIndexOf('/');
			if(slash < 0) return "S|" + name.Length + "|" + name.Substring(0, name.Length - 1);
			string stem = Stem(name);
			if(stem.Length == 0) return null;
			return "L|" + name.Substring(0, slash) + "|" + stem.Length + "|" + stem.Substring(0, stem.Length - 1);
		}

		// A long name's identity in the set ignores its extension
		private static string SetMember(string name)
		{
			int slash = name.LastIndexOf('/');
			return slash < 0 ? name : name.Substring(0, slash + 1) + Stem(name);
		}

		private static string Stem(string name)
		{
			string file = name.Substring(name.LastIndexOf('/') + 1);
			int dot = file.LastIndexOf('.');
			return dot > 0 ? file.Substring(0, dot) : file;
		}

		private static string LastChar(string name)
		{
			string s = name.IndexOf('/') < 0 ? name : Stem(name);
			return s.Substring(s.Length - 1);
		}
	}
}
