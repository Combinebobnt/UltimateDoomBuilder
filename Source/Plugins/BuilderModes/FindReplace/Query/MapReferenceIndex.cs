#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Map;
using CodeImp.DoomBuilder.Types;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum MapReferenceTarget
	{
		SectorTag = 0,
		LinedefTag = 1,
		ThingTag = 2,
		ScriptNumber = 3,
		ScriptName = 4,
	}

	// One slot on a linedef or thing that points at a tag, a TID or a script
	public sealed class MapReference
	{
		public MapElement Referrer;
		public MapReferenceTarget Target;
		public int Value;
		public string Name;

		// Arg slot written by a retarget; -1 when the referrer's own tag is the slot
		public int ArgIndex = -1;

		// Only things of this type are targets (ThingLink); 0 means any
		public int TargetThingType;

		// Only lines with this action are targets (LineToLineSameAction); 0 means any
		public int TargetAction;

		public string Slot { get { return (ArgIndex >= 0 ? "arg" + ArgIndex : (Target == MapReferenceTarget.ScriptName ? "arg0str" : (Referrer is Thing ? "tid" : "tag"))); } }

		public string Describe()
		{
			string target;
			switch(Target)
			{
				case MapReferenceTarget.SectorTag: target = "sector tag " + Value; break;
				case MapReferenceTarget.LinedefTag: target = "line tag " + Value; break;
				case MapReferenceTarget.ThingTag: target = "thing TID " + Value; break;
				case MapReferenceTarget.ScriptNumber: target = "script " + Value; break;
				default: target = "script \"" + Name + "\""; break;
			}
			return Slot + " \u2192 " + target;
		}
	}

	// What points at what, built headless from the rules General/Association.cs draws event lines for
	public sealed class MapReferenceIndex
	{
		#region ================== Variables

		private readonly List<MapReference> references = new List<MapReference>();
		private readonly Dictionary<long, List<MapReference>> bytarget = new Dictionary<long, List<MapReference>>();
		private readonly Dictionary<long, List<MapElement>> holders = new Dictionary<long, List<MapElement>>();
		private readonly Dictionary<MapElement, List<MapReference>> byreferrer = new Dictionary<MapElement, List<MapReference>>();

		#endregion

		#region ================== Properties

		public IList<MapReference> References { get { return references; } }

		#endregion

		#region ================== Building

		public static MapReferenceIndex Build(MapSet map, MapQueryEnvironment env)
		{
			MapReferenceIndex index = new MapReferenceIndex();

			foreach(Sector s in map.Sectors)
				foreach(int tag in s.Tags) index.AddHolder(MapReferenceTarget.SectorTag, tag, s);
			foreach(Linedef l in map.Linedefs)
			{
				foreach(int tag in l.Tags) index.AddHolder(MapReferenceTarget.LinedefTag, tag, l);
				index.AddLinedefReferences(l, env);
			}
			foreach(Thing t in map.Things)
			{
				index.AddHolder(MapReferenceTarget.ThingTag, t.Tag, t);
				index.AddThingReferences(t, env);
			}
			return index;
		}

		private void AddLinedefReferences(Linedef l, MapQueryEnvironment env)
		{
			LinedefActionInfo action = (l.Action > 0 ? env.ActionInfo(l.Action) : null);

			// Linedef.IsAssociatedWith: a line-to-line action's own tags point at other lines
			if(action != null && action.LineToLineTag)
				foreach(int tag in l.Tags)
					Add(new MapReference { Referrer = l, Target = MapReferenceTarget.LinedefTag, Value = tag, TargetAction = (action.LineToLineSameAction ? l.Action : 0) });

			// Association.GetAssociations: in Doom format a line's tag points at sectors, and nothing else is read
			if(env.LineTagIndicatesSectors)
			{
				foreach(int tag in l.Tags)
					Add(new MapReference { Referrer = l, Target = MapReferenceTarget.SectorTag, Value = tag });
				return;
			}
			if(l.Action <= 0) return;

			AddScriptReference(l, l.Action, l.Args, env);
			if(action != null) AddArgReferences(l, action.Args, l.Args);
		}

		private void AddThingReferences(Thing t, MapQueryEnvironment env)
		{
			ThingTypeInfo ti = env.ThingInfo(t.Type);
			int link = (ti != null ? ti.ThingLink : 0);

			if(t.Action > 0)
			{
				LinedefActionInfo action = env.ActionInfo(t.Action);
				AddScriptReference(t, t.Action, t.Args, env);
				if(action != null) AddArgReferences(t, action.Args, t.Args);

				// Association.IsAssociatedToThing: a child link (an interpolation special) shares its TID with its points
				if(link < 0 && t.Tag != 0)
					Add(new MapReference { Referrer = t, Target = MapReferenceTarget.ThingTag, Value = t.Tag, TargetThingType = -link });
			}
			else if(ti != null && link >= 0 && Math.Abs(link) != t.Type)
			{
				// Association.GetTagsByType: an action-0 thing's own typed args, unless it is a child link
				AddArgReferences(t, ti.Args, t.Args);
			}
		}

		private void AddArgReferences(MapElement referrer, ArgumentInfo[] infos, int[] args)
		{
			for(int i = 0; i < Linedef.NUM_ARGS && i < infos.Length && i < args.Length; i++)
			{
				if(infos[i] == null) continue;
				MapReferenceTarget target;
				switch((UniversalType)infos[i].Type)
				{
					case UniversalType.SectorTag: target = MapReferenceTarget.SectorTag; break;
					case UniversalType.LinedefTag: target = MapReferenceTarget.LinedefTag; break;
					case UniversalType.ThingTag: target = MapReferenceTarget.ThingTag; break;
					default: continue;
				}
				Add(new MapReference { Referrer = referrer, Target = target, Value = args[i], ArgIndex = i });
			}
		}

		// ACS specials take the script in arg0, or by name in the UDMF arg0str field
		private void AddScriptReference(MapElement referrer, int action, int[] args, MapQueryEnvironment env)
		{
			if(!env.IsScriptSpecial(action)) return;
			string name = referrer.Fields.GetValue("arg0str", string.Empty);
			if(!string.IsNullOrEmpty(name))
				Add(new MapReference { Referrer = referrer, Target = MapReferenceTarget.ScriptName, Name = name });
			else
				Add(new MapReference { Referrer = referrer, Target = MapReferenceTarget.ScriptNumber, Value = args[0], ArgIndex = 0 });
		}

		// Tag 0 is never a reference; script 0 is a real script number
		private void Add(MapReference r)
		{
			bool isscript = (r.Target == MapReferenceTarget.ScriptNumber || r.Target == MapReferenceTarget.ScriptName);
			if(!isscript && r.Value == 0) return;
			references.Add(r);
			if(!isscript)
			{
				long key = Key(r.Target, r.Value);
				if(!bytarget.ContainsKey(key)) bytarget[key] = new List<MapReference>();
				bytarget[key].Add(r);
			}
			if(!byreferrer.ContainsKey(r.Referrer)) byreferrer[r.Referrer] = new List<MapReference>();
			byreferrer[r.Referrer].Add(r);
		}

		private void AddHolder(MapReferenceTarget target, int value, MapElement e)
		{
			if(value == 0) return;
			long key = Key(target, value);
			if(!holders.ContainsKey(key)) holders[key] = new List<MapElement>();
			if(!holders[key].Contains(e)) holders[key].Add(e);
		}

		private static long Key(MapReferenceTarget target, int value)
		{
			return ((long)target << 32) | (uint)value;
		}

		#endregion

		#region ================== Queries

		// The sectors, linedefs or things carrying this tag or TID, multi-tags included
		public IList<MapElement> Holders(MapReferenceTarget target, int value)
		{
			List<MapElement> list;
			return (holders.TryGetValue(Key(target, value), out list) ? list : new List<MapElement>());
		}

		// Every reference to a tag or TID value, whatever extra conditions it puts on its target
		public IList<MapReference> ReferencesToValue(MapReferenceTarget target, int value)
		{
			List<MapReference> list;
			return (bytarget.TryGetValue(Key(target, value), out list) ? list : new List<MapReference>());
		}

		// The references a linedef or thing makes
		public IList<MapReference> ReferencesFrom(MapElement e)
		{
			List<MapReference> list;
			return (byreferrer.TryGetValue(e, out list) ? list : new List<MapReference>());
		}

		// What points at an element's tags or TID
		public IList<MapReference> ReferencesTo(MapElement e)
		{
			List<MapReference> result = new List<MapReference>();
			if(e is Sector)
			{
				foreach(int tag in ((Sector)e).Tags) AddTo(result, MapReferenceTarget.SectorTag, tag, e);
			}
			else if(e is Linedef)
			{
				foreach(int tag in ((Linedef)e).Tags) AddTo(result, MapReferenceTarget.LinedefTag, tag, e);
			}
			else if(e is Thing)
			{
				AddTo(result, MapReferenceTarget.ThingTag, ((Thing)e).Tag, e);
			}
			return result;
		}

		public bool IsReferenced(MapElement e)
		{
			return ReferencesTo(e).Count > 0;
		}

		private void AddTo(List<MapReference> result, MapReferenceTarget target, int value, MapElement e)
		{
			List<MapReference> list;
			if(value == 0 || !bytarget.TryGetValue(Key(target, value), out list)) return;
			foreach(MapReference r in list)
				if(Reaches(r, e) && !result.Contains(r)) result.Add(r);
		}

		// The extra conditions a reference puts on its target, and no element references itself
		public static bool Reaches(MapReference r, MapElement e)
		{
			if(r.Referrer == e) return false;
			if(r.TargetThingType != 0 && (!(e is Thing) || ((Thing)e).Type != r.TargetThingType)) return false;
			if(r.TargetAction != 0 && (!(e is Linedef) || ((Linedef)e).Action != r.TargetAction)) return false;
			return true;
		}

		#endregion
	}
}
