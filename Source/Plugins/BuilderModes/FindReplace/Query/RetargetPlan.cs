#region ================== Namespaces

using System.Collections.Generic;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum RetargetTier
	{
		// Every holder of the old value is being changed, so the reference follows
		Exclusive = 0,

		// Some holder outside the change keeps the old value
		Shared = 1,

		// A changed holder keeps the old value as one of its other tags
		MultiTag = 2,
	}

	public sealed class RetargetEntry
	{
		public MapReference Reference;
		public RetargetTier Tier;
		public int OldValue;
		public string Reason;
	}

	// Which references to the old tags or TIDs of a set of elements follow them to a new value
	public sealed class RetargetPlan
	{
		#region ================== Variables

		private readonly List<RetargetEntry> entries = new List<RetargetEntry>();

		#endregion

		#region ================== Properties

		public IList<RetargetEntry> Entries { get { return entries; } }

		public int RetargetCount
		{
			get
			{
				int n = 0;
				foreach(RetargetEntry e in entries) if(e.Tier == RetargetTier.Exclusive) n++;
				return n;
			}
		}

		#endregion

		#region ================== Building

		// The changed elements get their first tag (Tag's own semantics) or TID replaced
		public static RetargetPlan Build(MapReferenceIndex index, ICollection<MapElement> changed)
		{
			RetargetPlan plan = new RetargetPlan();
			HashSet<MapElement> set = new HashSet<MapElement>(changed);
			HashSet<long> done = new HashSet<long>();

			foreach(MapElement e in changed)
			{
				MapReferenceTarget target;
				int old;
				if(!TagOf(e, out target, out old) || old == 0) continue;
				if(!done.Add(((long)target << 32) | (uint)old)) continue;

				// Sort the value into a tier by its holders
				RetargetTier tier = RetargetTier.Exclusive;
				string reason = null;
				foreach(MapElement h in index.Holders(target, old))
				{
					MapReferenceTarget ht;
					int hfirst;
					TagOf(h, out ht, out hfirst);
					if(!set.Contains(h))
					{
						tier = RetargetTier.Shared;
						reason = TitleOf(h) + " also has " + ValueTitle(target, old) + " and isn't being changed";
						break;
					}
					if(hfirst != old)
					{
						tier = RetargetTier.MultiTag;
						reason = TitleOf(h) + " keeps " + ValueTitle(target, old) + " as another of its tags";
					}
				}

				foreach(MapReference r in index.ReferencesToValue(target, old))
				{
					// A changed element's own tag slot is already written by the set itself
					if(r.ArgIndex < 0 && set.Contains(r.Referrer) && Holds(r.Referrer, target)) continue;
					plan.entries.Add(new RetargetEntry { Reference = r, Tier = tier, OldValue = old, Reason = reason });
				}
			}
			return plan;
		}

		private static bool TagOf(MapElement e, out MapReferenceTarget target, out int first)
		{
			if(e is Sector) { target = MapReferenceTarget.SectorTag; first = ((Sector)e).Tag; return true; }
			if(e is Linedef) { target = MapReferenceTarget.LinedefTag; first = ((Linedef)e).Tag; return true; }
			if(e is Thing) { target = MapReferenceTarget.ThingTag; first = ((Thing)e).Tag; return true; }
			target = MapReferenceTarget.SectorTag;
			first = 0;
			return false;
		}

		private static bool Holds(MapElement e, MapReferenceTarget target)
		{
			return (e is Linedef && target == MapReferenceTarget.LinedefTag) || (e is Thing && target == MapReferenceTarget.ThingTag);
		}

		// Kind and index only: a thing's type title needs the map's data, and this stays headless
		private static string TitleOf(MapElement e)
		{
			return MapQuerySubjects.KindTitle(FieldSetter.KindOf(e)).TrimEnd('s').Replace("Vertice", "Vertex") + " " + e.Index;
		}

		private static string ValueTitle(MapReferenceTarget target, int value)
		{
			return (target == MapReferenceTarget.ThingTag ? "TID " : "tag ") + value;
		}

		#endregion

		#region ================== Writing

		// Writes the exclusive references; arg slots through SetArg, a tag slot through the recording Tags setter
		public int Apply(int newvalue)
		{
			int n = 0;
			foreach(RetargetEntry e in entries)
			{
				if(e.Tier != RetargetTier.Exclusive) continue;
				MapReference r = e.Reference;
				if(r.ArgIndex >= 0)
				{
					if(r.Referrer is Linedef) ((Linedef)r.Referrer).SetArg(r.ArgIndex, newvalue);
					else ((Thing)r.Referrer).SetArg(r.ArgIndex, newvalue);
				}
				else if(r.Referrer is Linedef)
				{
					Linedef l = (Linedef)r.Referrer;
					List<int> tags = new List<int>(l.Tags);
					int i = tags.IndexOf(e.OldValue);
					if(i < 0) continue;
					tags[i] = newvalue;
					l.Tags = tags;
				}
				else
				{
					((Thing)r.Referrer).Tag = newvalue;
				}
				n++;
			}
			return n;
		}

		#endregion
	}
}
