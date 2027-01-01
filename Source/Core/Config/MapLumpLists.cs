#region ================== Namespaces

using System.Collections;
using System.Collections.Generic;
using System.Text;
using CodeImp.DoomBuilder.IO;

#endregion

namespace CodeImp.DoomBuilder.Config
{
	// The distinct map lump lists of all game configurations, as used to find a map's lumps in a WAD.
	// Only names and forbidden flags decide where a map's lumps are, so lists are deduped on those.
	internal sealed class MapLumpLists
	{
		internal struct Entry
		{
			public readonly string Name;
			public readonly bool Forbidden;

			public Entry(string name, bool forbidden)
			{
				Name = name;
				Forbidden = forbidden;
			}
		}

		private sealed class Snapshot
		{
			public object Source;
			public Configuration[] Refs;
			public MapLumpLists Lists;
		}

		private static Snapshot cache;

		private readonly List<Entry[]> lists;

		internal IReadOnlyList<Entry[]> Lists { get { return lists; } }
		internal int ConfigCount { get; private set; }

		private MapLumpLists(List<Entry[]> lists, int configcount)
		{
			this.lists = lists;
			this.ConfigCount = configcount;
		}

		// Builds the lists in configuration order, keeping the first of each distinct (names, forbidden) sequence
		internal static MapLumpLists Build(IList<Configuration> configs)
		{
			List<Entry[]> result = new List<Entry[]>();
			HashSet<string> seen = new HashSet<string>();
			StringBuilder key = new StringBuilder();
			foreach(Configuration cfg in configs)
			{
				IDictionary dic = cfg.ReadSetting("maplumpnames", new Hashtable());
				Entry[] entries = new Entry[dic.Count];
				int i = 0;
				key.Clear();
				foreach(string k in dic.Keys)
				{
					bool forbidden = cfg.ReadSetting("maplumpnames." + k + ".forbidden", false);
					entries[i++] = new Entry(k, forbidden);
					key.Append(k).Append(forbidden ? "\u0001" : "\u0000");
				}

				if(seen.Add(key.ToString())) result.Add(entries);
			}

			return new MapLumpLists(result, configs.Count);
		}

		// Reuses the last build while the source list and every configuration in it are the same objects
		internal static MapLumpLists For(object source, IList<Configuration> configs, out bool built)
		{
			Snapshot s = cache;
			if(s != null && ReferenceEquals(s.Source, source) && s.Refs.Length == configs.Count)
			{
				bool same = true;
				for(int i = 0; i < configs.Count; i++)
				{
					if(!ReferenceEquals(s.Refs[i], configs[i])) { same = false; break; }
				}

				if(same)
				{
					built = false;
					return s.Lists;
				}
			}

			Configuration[] refs = new Configuration[configs.Count];
			configs.CopyTo(refs, 0);
			MapLumpLists lists = Build(refs);
			cache = new Snapshot { Source = source, Refs = refs, Lists = lists };
			built = true;
			return lists;
		}

		internal static MapLumpLists For(List<ConfigurationInfo> configs)
		{
			List<Configuration> cfgs = new List<Configuration>(configs.Count);
			foreach(ConfigurationInfo cinfo in configs) cfgs.Add(cinfo.Configuration);
			bool built;
			MapLumpLists lists = For(configs, cfgs, out built);
			if(built) General.WriteLogLine(string.Format("Found {0} different map lump lists in the {1} registered game configurations", lists.Lists.Count, lists.ConfigCount));
			return lists;
		}
	}
}
