#region ================== Namespaces

using System;
using System.Collections.Generic;
using CodeImp.DoomBuilder.Editing;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	// Several rules on one kind of element, combined All or Any, within a scope
	public sealed class MapQuery
	{
		#region ================== Variables

		public MapQueryKind Kind = MapQueryKind.Things;
		public ThingsFilterMatchMode MatchMode = ThingsFilterMatchMode.All;
		public MapQueryScope Scope = MapQueryScope.WholeMap;

		// Thing queries read ThingRules plus reference Rules, every other kind reads Rules
		public readonly List<ThingsFilterRule> ThingRules = new List<ThingsFilterRule>();
		public readonly List<MapQueryRule> Rules = new List<MapQueryRule>();

		#endregion

		#region ================== Copying

		// A detached copy, so a result list can rerun the query that made it after the editor moves on
		public MapQuery Clone()
		{
			MapQuery q = new MapQuery { Kind = Kind, MatchMode = MatchMode, Scope = Scope };
			foreach(ThingsFilterRule r in ThingRules) q.ThingRules.Add(new ThingsFilterRule(r));
			foreach(MapQueryRule r in Rules) q.Rules.Add(new MapQueryRule(r.Subject, r.Operator, r.Key, r.Value));
			return q;
		}

		#endregion

		#region ================== Validation

		// Null when the query can run; otherwise the first problem, for the UI to show
		public string Error(MapQueryEnvironment env)
		{
			if(Array.IndexOf(MapQuerySubjects.ScopesFor(Kind), Scope) < 0)
				return "Scope \"" + MapQuerySubjects.ScopeTitle(Scope) + "\" doesn't apply to " + MapQuerySubjects.KindTitle(Kind).ToLowerInvariant();

			if(Kind == MapQueryKind.Things)
			{
				ThingsRuleSet set = new ThingsRuleSet(ThingRules, MatchMode, env.ThingsFilters);
				foreach(ThingsFilterRule r in ThingRules)
				{
					string e = set.RuleError(r);
					if(e != null) return e;
				}
			}

			foreach(MapQueryRule r in Rules)
			{
				string e = r.ErrorFor(Kind);
				if(e != null) return e;
			}
			return null;
		}

		#endregion

		#region ================== Running

		// Matches in index order; an invalid rule never matches, a query with no rules matches every element in scope
		public IList<MapElement> Run(MapSet map, MapQueryEnvironment env)
		{
			List<MapElement> result = new List<MapElement>();
			if(Array.IndexOf(MapQuerySubjects.ScopesFor(Kind), Scope) < 0) return result;

			HashSet<Sector> sectors = (Scope == MapQueryScope.InSelectedSectors ? SelectedSectors(env) : null);
			MapReferenceIndex refs = (NeedsReferences ? MapReferenceIndex.Build(map, env) : null);

			switch(Kind)
			{
				case MapQueryKind.Things:
					ThingsRuleSet set = new ThingsRuleSet(ThingRules, MatchMode, env.ThingsFilters);
					foreach(Thing t in map.Things)
					{
						if(!ThingInScope(t, env, sectors)) continue;
						if(ThingPasses(t, set, env, refs)) result.Add(t);
					}
					break;

				case MapQueryKind.Linedefs:
					foreach(Linedef l in map.Linedefs)
						if(LinedefInScope(l, env, sectors) && RulesPass(l, refs)) result.Add(l);
					break;

				case MapQueryKind.Sidedefs:
					foreach(Sidedef sd in map.Sidedefs)
						if(SidedefInScope(sd, env, sectors) && RulesPass(sd, refs)) result.Add(sd);
					break;

				case MapQueryKind.Sectors:
					foreach(Sector s in map.Sectors)
						if((Scope == MapQueryScope.WholeMap || env.Selection.Contains(s)) && RulesPass(s, refs)) result.Add(s);
					break;

				case MapQueryKind.Vertices:
					foreach(Vertex v in map.Vertices)
						if(VertexInScope(v, env, sectors) && RulesPass(v, refs)) result.Add(v);
					break;
			}
			return result;
		}

		public bool NeedsReferences
		{
			get
			{
				foreach(MapQueryRule r in Rules) if(MapQuerySubjects.NeedsReferences(r.Subject)) return true;
				return false;
			}
		}

		public bool CallsScripts
		{
			get
			{
				foreach(MapQueryRule r in Rules)
					if(r.Subject == MapQuerySubject.CallsScriptNumber || r.Subject == MapQuerySubject.CallsScriptName) return true;
				return false;
			}
		}

		// Thing rules and reference rules combine under the one match mode
		private bool ThingPasses(Thing t, ThingsRuleSet set, MapQueryEnvironment env, MapReferenceIndex refs)
		{
			bool hasthing = (ThingRules.Count > 0), hasother = (Rules.Count > 0);
			if(!hasthing && !hasother) return true;
			if(MatchMode == ThingsFilterMatchMode.All)
				return (!hasthing || set.Matches(t, env.ThingInfo(t.Type))) && (!hasother || RulesPass(t, refs));
			return (hasthing && set.Matches(t, env.ThingInfo(t.Type))) || (hasother && RulesPass(t, refs));
		}

		// Same combining as ThingsFilter.RulesPass, minus the skips: no rules passes
		private bool RulesPass(MapElement e, MapReferenceIndex refs)
		{
			if(Rules.Count == 0) return true;
			foreach(MapQueryRule r in Rules)
			{
				bool pass = r.Matches(e, refs);
				if(MatchMode == ThingsFilterMatchMode.Any && pass) return true;
				if(MatchMode == ThingsFilterMatchMode.All && !pass) return false;
			}
			return (MatchMode == ThingsFilterMatchMode.All);
		}

		private HashSet<Sector> SelectedSectors(MapQueryEnvironment env)
		{
			HashSet<Sector> sectors = new HashSet<Sector>();
			foreach(MapElement e in env.Selection)
				if(e is Sector) sectors.Add((Sector)e);
			return sectors;
		}

		private bool ThingInScope(Thing t, MapQueryEnvironment env, HashSet<Sector> sectors)
		{
			switch(Scope)
			{
				case MapQueryScope.Selection: return env.Selection.Contains(t);
				case MapQueryScope.InSelectedSectors:
					Sector s = env.ThingSector(t);
					return (s != null && sectors.Contains(s));
				case MapQueryScope.VisibleThingsOnly: return env.IsThingVisible(t);
				default: return true;
			}
		}

		private bool LinedefInScope(Linedef l, MapQueryEnvironment env, HashSet<Sector> sectors)
		{
			switch(Scope)
			{
				case MapQueryScope.Selection: return env.Selection.Contains(l);
				case MapQueryScope.InSelectedSectors: return SideInSectors(l.Front, sectors) || SideInSectors(l.Back, sectors);
				default: return true;
			}
		}

		// Sidedefs aren't selectable, so Selection means the sides of selected linedefs
		private bool SidedefInScope(Sidedef sd, MapQueryEnvironment env, HashSet<Sector> sectors)
		{
			switch(Scope)
			{
				case MapQueryScope.Selection: return (sd.Line != null && env.Selection.Contains(sd.Line));
				case MapQueryScope.InSelectedSectors: return SideInSectors(sd, sectors);
				default: return true;
			}
		}

		private bool VertexInScope(Vertex v, MapQueryEnvironment env, HashSet<Sector> sectors)
		{
			switch(Scope)
			{
				case MapQueryScope.Selection: return env.Selection.Contains(v);
				case MapQueryScope.InSelectedSectors:
					foreach(Linedef l in v.Linedefs)
						if(SideInSectors(l.Front, sectors) || SideInSectors(l.Back, sectors)) return true;
					return false;
				default: return true;
			}
		}

		private static bool SideInSectors(Sidedef sd, HashSet<Sector> sectors)
		{
			return (sd != null && sd.Sector != null && sectors.Contains(sd.Sector));
		}

		#endregion
	}
}
