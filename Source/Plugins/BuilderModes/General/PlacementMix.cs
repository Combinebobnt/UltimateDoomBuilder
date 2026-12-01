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
