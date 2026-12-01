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

		// What a field set may write in this map format
		public bool HasThingTag = true;
		public bool HasLinedefTag = true;
		public bool HasActionArgs = true;
		public bool IsUdmf = true;
		public int MinArgument = int.MinValue;
		public int MaxArgument = int.MaxValue;
		public int MinAction = 0;
		public int MaxAction = int.MaxValue;
		public int MinEffect = 0;
		public int MaxEffect = int.MaxValue;
		public int MinThingAngle = int.MinValue;
		public int MaxThingAngle = int.MaxValue;
		public Func<MapQueryKind, string, bool> FlagExists = delegate { return true; };

		// The configured UniversalType of a UDMF field on this kind, or -1 when the config doesn't list it
		public Func<MapQueryKind, string, int> FieldType = delegate { return -1; };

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
			env.HasThingTag = General.Map.FormatInterface.HasThingTag;
			env.HasLinedefTag = General.Map.FormatInterface.HasLinedefTag;
			env.HasActionArgs = General.Map.FormatInterface.HasActionArgs;
			env.IsUdmf = General.Map.UDMF;
			env.MinArgument = General.Map.FormatInterface.MinArgument;
			env.MaxArgument = General.Map.FormatInterface.MaxArgument;
			env.MinAction = General.Map.FormatInterface.MinAction;
			env.MaxAction = General.Map.FormatInterface.MaxAction;
			env.MinEffect = General.Map.FormatInterface.MinEffect;
			env.MaxEffect = General.Map.FormatInterface.MaxEffect;
			env.MinThingAngle = General.Map.FormatInterface.MinThingAngle;
			env.MaxThingAngle = General.Map.FormatInterface.MaxThingAngle;
			env.FlagExists = delegate(MapQueryKind kind, string flag)
			{
				switch(kind)
				{
					case MapQueryKind.Things: return General.Map.Config.ThingFlags.ContainsKey(flag);
					case MapQueryKind.Linedefs: return General.Map.Config.LinedefFlags.ContainsKey(flag);
					case MapQueryKind.Sectors: return General.Map.Config.SectorFlags.ContainsKey(flag);
					default: return false;
				}
			};
			env.FieldType = delegate(MapQueryKind kind, string name)
			{
				List<UniversalFieldInfo> fields;
				switch(kind)
				{
					case MapQueryKind.Things: fields = General.Map.Config.ThingFields; break;
					case MapQueryKind.Linedefs: fields = General.Map.Config.LinedefFields; break;
					case MapQueryKind.Sidedefs: fields = General.Map.Config.SidedefFields; break;
					case MapQueryKind.Sectors: fields = General.Map.Config.SectorFields; break;
					default: fields = General.Map.Config.VertexFields; break;
				}
				foreach(UniversalFieldInfo f in fields)
					if(string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f.Type;
				return -1;
			};
			return env;
		}

		#endregion
	}
}
