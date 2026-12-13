using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace CodeImp.DoomBuilder.Editing
{
	// The thing types last used in a map, most recent first. Saved in the map's .dbs as thingtypehistory = "3001,9,3004";
	public sealed class ThingTypeHistory
	{
		public const int CAPACITY = 9;
		public const string SETTING = "thingtypehistory";

		private readonly List<int> entries = new List<int>();
		private readonly ReadOnlyCollection<int> view;

		public IList<int> Entries { get { return view; } }

		public ThingTypeHistory()
		{
			view = entries.AsReadOnly();
		}

		public void Record(int type)
		{
			if(type <= 0) return;
			entries.Remove(type);
			entries.Insert(0, type);
			if(entries.Count > CAPACITY) entries.RemoveRange(CAPACITY, entries.Count - CAPACITY);
		}

		// Replaces the contents: a map switch inside one wad keeps this object
		public void Load(IEnumerable<int> types)
		{
			entries.Clear();
			if(types == null) return;
			foreach(int type in types)
			{
				if(type <= 0 || entries.Contains(type)) continue;
				if(entries.Count == CAPACITY) break;
				entries.Add(type);
			}
		}

		// Entries that aren't positive integers are dropped, duplicates keep the first, more than CAPACITY are cut
		public static List<int> Parse(string text)
		{
			List<int> result = new List<int>();
			if(string.IsNullOrEmpty(text)) return result;
			int dropped = 0;
			foreach(string part in text.Split(','))
			{
				int type;
				if(!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out type) || type <= 0) dropped++;
				else if(!result.Contains(type) && result.Count < CAPACITY) result.Add(type);
			}
			if(dropped > 0) General.WriteLogLine("Ignoring " + dropped + " entries of \"" + SETTING + "\": expected thing type numbers");
			return result;
		}

		public string Format()
		{
			return string.Join(",", entries.ConvertAll(type => type.ToString(CultureInfo.InvariantCulture)).ToArray());
		}

		// The history, then the map's types by use count (ties by type number) that it doesn't list yet, up to max
		public static List<int> WithMostUsed(IList<int> history, IEnumerable<int> maptypes, int max)
		{
			List<int> result = new List<int>();
			foreach(int type in history)
				if(result.Count < max && !result.Contains(type)) result.Add(type);

			Dictionary<int, int> counts = new Dictionary<int, int>();
			foreach(int type in maptypes)
			{
				if(type <= 0) continue;
				int count;
				counts.TryGetValue(type, out count);
				counts[type] = count + 1;
			}
			List<int> used = new List<int>(counts.Keys);
			used.Sort((a, b) => counts[a] != counts[b] ? counts[b].CompareTo(counts[a]) : a.CompareTo(b));
			foreach(int type in used)
				if(result.Count < max && !result.Contains(type)) result.Add(type);
			return result;
		}

		// A type's title, else "Type N"; titles that repeat get their type number
		public static List<string> Labels(IList<int> types, Func<int, string> titleof)
		{
			List<string> titles = new List<string>();
			foreach(int type in types)
			{
				string title = titleof != null ? titleof(type) : null;
				titles.Add(string.IsNullOrEmpty(title) ? "Type " + type.ToString(CultureInfo.InvariantCulture) : title);
			}
			List<string> result = new List<string>();
			for(int i = 0; i < titles.Count; i++)
			{
				bool repeats = titles.FindAll(t => t == titles[i]).Count > 1;
				result.Add(repeats ? titles[i] + " (" + types[i].ToString(CultureInfo.InvariantCulture) + ")" : titles[i]);
			}
			return result;
		}
	}
}
