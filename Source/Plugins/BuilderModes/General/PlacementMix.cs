#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Globalization;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// The extra thing types the placement tools mix in with the template's type
	public static class PlacementMix
	{
		public const int MAX_TYPES = 16;

		// Reads a saved mix ("3001 3002"): skips anything that isn't a type number, repeats, and types past the cap
		public static List<int> Parse(string text)
		{
			List<int> types = new List<int>();
			if(string.IsNullOrEmpty(text)) return types;

			foreach(string part in text.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
			{
				int type;
				if(!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out type) || type < 0) continue;
				if(types.Contains(type)) continue;
				if(types.Count >= MAX_TYPES) break;
				types.Add(type);
			}
			return types;
		}

		public static string Format(IEnumerable<int> types)
		{
			List<string> parts = new List<string>();
			foreach(int type in types) parts.Add(type.ToString(CultureInfo.InvariantCulture));
			return string.Join(" ", parts.ToArray());
		}

		// Shortens a "Title (number)" label to at most max characters, cutting the title and keeping the number
		public static string ShortLabel(string label, int max)
		{
			if(label.Length <= max) return label;
			int open = label.LastIndexOf(" (", StringComparison.Ordinal);
			string suffix = (open > 0 && label.EndsWith(")", StringComparison.Ordinal)) ? label.Substring(open) : "";
			int keep = Math.Max(1, max - suffix.Length - 3);
			return label.Substring(0, Math.Min(keep, label.Length - suffix.Length)).TrimEnd() + "..." + suffix;
		}

		// Removes the types known rejects from types and returns them
		public static List<int> DropUnknown(List<int> types, Func<int, bool> known)
		{
			List<int> dropped = new List<int>();
			for(int i = types.Count - 1; i >= 0; i--)
			{
				if(known(types[i])) continue;
				dropped.Insert(0, types[i]);
				types.RemoveAt(i);
			}
			return dropped;
		}
	}
}
