#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Everything a query reads beyond the elements themselves, so tests can run it without an open map
	public sealed class MapQueryEnvironment
	{
		#region ================== Variables

		public Func<int, ThingTypeInfo> ThingInfo = delegate { return null; };
		public Func<int, LinedefActionInfo> ActionInfo = delegate { return null; };
		public Func<Thing, bool> IsThingVisible = delegate { return true; };
		public Func<Thing, Sector> ThingSector = delegate(Thing t) { return t.Sector; };

		// The selection when find mode engaged, before any search replaced it
		public ICollection<MapElement> Selection = new HashSet<MapElement>();

		// What "Matches filter" thing rules resolve against
		public IEnumerable<ThingsFilter> ThingsFilters = new ThingsFilter[0];

		public int MinTag = 0;
		public int MaxTag = int.MaxValue;
		public int MinThingType = 0;
		public int MaxThingType = int.MaxValue;

		// Doom format: a linedef's tag points at sectors (GameConfiguration.LineTagIndicatesSectors)
		public bool LineTagIndicatesSectors;
		public Func<int, bool> IsScriptSpecial = delegate(int action) { return Array.IndexOf(GZBuilder.GZGeneral.ACS_SPECIALS, action) >= 0; };
		public Func<int, bool> ScriptNumberExists = delegate { return false; };
		public Func<string, bool> ScriptNameExists = delegate { return false; };

		#endregion

		#region ================== Methods

		public static MapQueryEnvironment FromCurrentMap(ICollection<MapElement> selection)
		{
			MapQueryEnvironment env = new MapQueryEnvironment();
			env.ThingInfo = General.Map.Data.GetThingInfo;
			env.ActionInfo = delegate(int action)
			{
				LinedefActionInfo info;
				return General.Map.Config.LinedefActions.TryGetValue(action, out info) ? info : null;
			};
			env.IsThingVisible = General.Map.ThingsFilter.IsThingVisible;
			env.ThingSector = delegate(Thing t)
			{
				if(t.Sector == null) t.DetermineSector();
				return t.Sector;
			};
			env.Selection = selection ?? new HashSet<MapElement>();
			env.ThingsFilters = ThingsRuleSet.CurrentMapFilters ?? new ThingsFilter[0];
			env.MinTag = General.Map.FormatInterface.MinTag;
			env.MaxTag = General.Map.FormatInterface.MaxTag;
			env.MinThingType = General.Map.FormatInterface.MinThingType;
			env.MaxThingType = General.Map.FormatInterface.MaxThingType;
			env.LineTagIndicatesSectors = General.Map.Config.LineTagIndicatesSectors;
			env.ScriptNumberExists = General.Map.ScriptNumberExists;
			env.ScriptNameExists = General.Map.ScriptNameExists;
			return env;
		}

		#endregion
	}
}
