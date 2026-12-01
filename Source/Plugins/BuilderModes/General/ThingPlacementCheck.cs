#region ================== Namespaces

using System;
using System.Collections.Generic;
using System.Drawing;
using CodeImp.DoomBuilder.Config;
using CodeImp.DoomBuilder.Geometry;
using CodeImp.DoomBuilder.Map;

#endregion

namespace CodeImp.DoomBuilder.BuilderModes
{
	public enum PlacementRefusal
	{
		None,
		OutsideBoundary,
		Void,
		Line,
		Thing,
		Batch,
	}

	// One reason a thing is stuck: a blocking line or an overlapping blocking thing
	public struct StuckHit
	{
		public readonly Linedef Line;
		public readonly Thing Other;

		public StuckHit(Linedef line, Thing other)
		{
			Line = line;
			Other = other;
		}
	}

	// What the stuck test reads from the game configuration, passed in so it can be stubbed
	public sealed class StuckRules
	{
		public Func<int, ThingTypeInfo> GetInfo;
		public string ImpassableFlag;
		public ICollection<ThingFlagsCompareGroup> FlagGroups;
		public float MaxRadius;

		public static StuckRules FromMap()
		{
			float maxradius = 0;
			foreach(ThingTypeInfo tti in General.Map.Data.ThingTypes)
				if(tti.Radius > maxradius) maxradius = tti.Radius;

			return new StuckRules
			{
				GetInfo = General.Map.Data.GetThingInfo,
				ImpassableFlag = General.Map.Config.ImpassableFlag,
				FlagGroups = General.Map.Config.ThingFlagsCompare.Values,
				MaxRadius = maxradius,
			};
		}
	}

	// The stuck-thing rule shared by the Check stuck things error check and the thing placement tools
	public static class ThingPlacementCheck
	{
		#region ================== Constants

		public const float ALLOWED_STUCK_DISTANCE = 6.0f;

		#endregion

		#region ================== Geometry

		// Whether a line touches the square of the given half size around center.
		// The error check passes contained = false: it only ever caught lines crossing the square's edges.
		public static bool LineHitsSquare(Vector2D center, double halfsize, Vector2D a, Vector2D b, bool contained)
		{
			Vector2D lt = new Vector2D(center.x - halfsize, center.y - halfsize);
			Vector2D rb = new Vector2D(center.x + halfsize, center.y + halfsize);

			if(contained ? (PointInBox(lt, rb, a) || PointInBox(lt, rb, b)) : (ErrorCheckPointInRect(lt, rb, a) || ErrorCheckPointInRect(lt, rb, b)))
				return true;

			return Line2D.GetIntersection(a, b, lt.x, lt.y, rb.x, lt.y) ||
				   Line2D.GetIntersection(a, b, rb.x, lt.y, rb.x, rb.y) ||
				   Line2D.GetIntersection(a, b, rb.x, rb.y, lt.x, rb.y) ||
				   Line2D.GetIntersection(a, b, lt.x, rb.y, lt.x, lt.y);
		}

		private static bool PointInBox(Vector2D lt, Vector2D rb, Vector2D p)
		{
			return (p.x >= lt.x) && (p.x <= rb.x) && (p.y >= lt.y) && (p.y <= rb.y);
		}

		// The error check's own endpoint test, kept as it was (its y bounds are swapped)
		private static bool ErrorCheckPointInRect(Vector2D lt, Vector2D rb, Vector2D p)
		{
			return (p.x >= lt.x) && (p.x <= rb.x) && (p.y <= lt.y) && (p.y >= rb.y);
		}

		// Whether two things' blocking boxes overlap, each shrunk by ALLOWED_STUCK_DISTANCE
		public static bool BoxesOverlap(Vector2D p1, double size1, Vector2D p2, double size2)
		{
			return !(p1.x + size1 - ALLOWED_STUCK_DISTANCE < p2.x - size2 + ALLOWED_STUCK_DISTANCE ||
					 p1.x - size1 + ALLOWED_STUCK_DISTANCE > p2.x + size2 - ALLOWED_STUCK_DISTANCE ||
					 p1.y - size1 + ALLOWED_STUCK_DISTANCE > p2.y + size2 - ALLOWED_STUCK_DISTANCE ||
					 p1.y + size1 - ALLOWED_STUCK_DISTANCE < p2.y - size2 + ALLOWED_STUCK_DISTANCE);
		}

		// Whether two things' heights overlap; a full-height blocker always does
		public static bool HeightsOverlap(double z1, double height1, bool full1, double z2, double height2, bool full2)
		{
			if(full1 || full2) return true;
			return !(z1 > z2 + height2 || z1 + height1 < z2);
		}

		#endregion

		#region ================== Flags

		// Combines per-group flag comparisons: whether the two things show up at the same time.
		// Applies required and ignored groups in place.
		public static bool CombineFlagResults(IDictionary<string, ThingFlagsCompareResult> results)
		{
			foreach(ThingFlagsCompareResult result in results.Values)
			{
				// Group matters only when it contains overlapping flags
				if(result.Result != 1) continue;

				// Ignore this group when RequiredGroup flags don't overlap
				foreach(string requiredgroup in result.RequiredGroups)
				{
					if(results[requiredgroup].Result != 1)
					{
						result.Result = 0;
						break;
					}
				}

				// Ignore other groups when this one's flags overlap
				if(result.Result == 1)
				{
					foreach(string ignoredgroup in result.IgnoredGroups)
						results[ignoredgroup].Result = 0;
				}
			}

			int overlappinggroupscount = 0;
			int totalgroupscount = results.Count;
			foreach(ThingFlagsCompareResult result in results.Values)
			{
				switch(result.Result)
				{
					case 1: overlappinggroupscount++; break;
					case 0: totalgroupscount--; break;
					case -1: return false;
					default: throw new NotImplementedException("Unknown thing flags comparison result");
				}
			}

			// All groups have to overlap for the things to show up at the same time
			return (totalgroupscount > 0 && overlappinggroupscount == totalgroupscount);
		}

		public static bool FlagsOverlap(Thing t1, Thing t2, ICollection<ThingFlagsCompareGroup> groups)
		{
			// With no groups every pair overlaps, or no things would ever be stuck
			if(groups.Count < 1) return true;

			Dictionary<string, ThingFlagsCompareResult> results = new Dictionary<string, ThingFlagsCompareResult>(groups.Count);
			foreach(ThingFlagsCompareGroup group in groups)
				results[group.Name] = group.Compare(t1, t2);

			return CombineFlagResults(results);
		}

		#endregion

		#region ================== Stuck test

		// Whether things of this type are tested for being stuck at all
		public static bool IsTested(ThingTypeInfo info)
		{
			return (info.ErrorCheck == ThingTypeInfo.THING_ERROR_INSIDE_STUCK) && (info.Blocking > ThingTypeInfo.THING_BLOCKING_NONE);
		}

		public static bool ThingsOverlap(Thing t1, Thing t2, StuckRules rules)
		{
			if(!BoxesOverlap(t1.Position, t1.Size, t2.Position, t2.Size)) return false;

			ThingTypeInfo i1 = rules.GetInfo(t1.Type);
			ThingTypeInfo i2 = rules.GetInfo(t2.Type);
			return HeightsOverlap(t1.Position.z, i1.Height, i1.Blocking == ThingTypeInfo.THING_BLOCKING_FULL,
								  t2.Position.z, i2.Height, i2.Blocking == ThingTypeInfo.THING_BLOCKING_FULL);
		}

		// Every blocking line (once each) and every overlapping blocking thing t is stuck in, in blockmap order.
		// Others are compared by reference, so t may be a thing outside the map. placement = true also
		// catches lines inside t's box and searches at least t's own radius around it.
		// skipother and visitedother let the error check skip pairs it already compared.
		public static IEnumerable<StuckHit> FindStuck(Thing t, BlockMap<BlockEntry> blockmap, StuckRules rules, bool placement,
													  Func<Thing, bool> skipother = null, Action<Thing> visitedother = null)
		{
			if(!IsTested(rules.GetInfo(t.Type))) yield break;

			float blockingsize = t.Size - ALLOWED_STUCK_DISTANCE;
			double range = placement ? Math.Max(rules.MaxRadius, t.Size) + t.Size : rules.MaxRadius;
			Vector2D bmlt = new Vector2D(t.Position.x - range, t.Position.y - range);
			Vector2D bmrb = new Vector2D(t.Position.x + range, t.Position.y + range);
			List<BlockEntry> blocks = blockmap.GetSquareRange(new RectangleF((float)bmlt.x, (float)bmlt.y, (float)(bmrb.x - bmlt.x), (float)(bmrb.y - bmlt.y)));
			HashSet<Linedef> donelines = new HashSet<Linedef>();

			foreach(BlockEntry b in blocks)
			{
				foreach(Linedef l in b.Lines)
				{
					// Only single-sided or impassable lines, each once
					if(((l.Back == null) || l.IsFlagSet(rules.ImpassableFlag)) && donelines.Add(l))
					{
						if(LineHitsSquare(t.Position, blockingsize, l.Start.Position, l.End.Position, placement))
							yield return new StuckHit(l, null);
					}
				}

				foreach(Thing ot in b.Things)
				{
					if(ReferenceEquals(ot, t)) continue;
					if(skipother != null && skipother(ot)) continue;
					if(rules.GetInfo(ot.Type).Blocking == ThingTypeInfo.THING_BLOCKING_NONE) continue;

					bool stuck = FlagsOverlap(t, ot, rules.FlagGroups) && ThingsOverlap(t, ot, rules);
					if(visitedother != null) visitedother(ot);
					if(stuck) yield return new StuckHit(null, ot);
				}
			}
		}

		// Whether a position is outside the game configuration's map boundary (Insert refuses these too)
		public static bool IsOutsideBoundary(Vector2D p)
		{
			return p.x < General.Map.Config.LeftBoundary || p.x > General.Map.Config.RightBoundary ||
				   p.y > General.Map.Config.TopBoundary || p.y < General.Map.Config.BottomBoundary;
		}

		// Whether a position lies inside any sector
		public static bool IsInsideSector(BlockMap<BlockEntry> blockmap, Vector2D p)
		{
			BlockEntry be = blockmap.GetBlockAt(p);
			if(be == null) return false;
			foreach(Sector s in be.Sectors)
				if(s.Intersect(p)) return true;
			return false;
		}

		// Why t can't be placed where it stands, or None. hit names the first line or thing it's stuck in.
		public static PlacementRefusal CheckPlacement(Thing t, BlockMap<BlockEntry> blockmap, StuckRules rules, out StuckHit hit)
		{
			hit = new StuckHit();
			Vector2D p = t.Position;
			if(IsOutsideBoundary(p)) return PlacementRefusal.OutsideBoundary;
			if(!IsInsideSector(blockmap, p)) return PlacementRefusal.Void;

			foreach(StuckHit h in FindStuck(t, blockmap, rules, true))
			{
				hit = h;
				return (h.Line != null) ? PlacementRefusal.Line : PlacementRefusal.Thing;
			}

			return PlacementRefusal.None;
		}

		#endregion
	}

	// The things a Line or Shape drag would place so far, which aren't in the map yet: a later one must not
	// be stuck in an earlier one. Kept by cell of the largest diameter, so a test reads only neighbours.
	public sealed class PlacementBatch
	{
		private readonly double cellsize;
		private readonly Dictionary<long, List<Thing>> cells = new Dictionary<long, List<Thing>>();

		public PlacementBatch(double maxradius)
		{
			cellsize = Math.Max(1.0, maxradius * 2);
		}

		private long Key(long i, long j)
		{
			return (i << 32) ^ (j & 0xFFFFFFFFL);
		}

		public void Add(Thing t)
		{
			long key = Key((long)Math.Floor(t.Position.x / cellsize), (long)Math.Floor(t.Position.y / cellsize));
			List<Thing> list;
			if(!cells.TryGetValue(key, out list)) cells[key] = list = new List<Thing>();
			list.Add(t);
		}

		// The first earlier thing t is stuck in, under the same rule as things in the map
		public Thing FindOverlap(Thing t, StuckRules rules)
		{
			if(!ThingPlacementCheck.IsTested(rules.GetInfo(t.Type))) return null;

			long ci = (long)Math.Floor(t.Position.x / cellsize), cj = (long)Math.Floor(t.Position.y / cellsize);
			for(long i = ci - 1; i <= ci + 1; i++)
				for(long j = cj - 1; j <= cj + 1; j++)
				{
					List<Thing> list;
					if(!cells.TryGetValue(Key(i, j), out list)) continue;
					foreach(Thing ot in list)
					{
						if(rules.GetInfo(ot.Type).Blocking == ThingTypeInfo.THING_BLOCKING_NONE) continue;
						if(ThingPlacementCheck.FlagsOverlap(t, ot, rules.FlagGroups) && ThingPlacementCheck.ThingsOverlap(t, ot, rules)) return ot;
					}
				}
			return null;
		}
	}
}
